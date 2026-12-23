// =========================================================================
// SlotBindingViewModel：库位绑定管理窗编排（V0.0.125，程序①私有，管理员+）
//
// 干什么：现场扫码误绑 / 测试 / 异常时的"解绑"出口，分两类（不做一个万能删绑）：
//   ① 库位绑定（页签一）：
//      · 逐件【移除】= SlotBindingSession.RemoveProduct——任何状态（含在制）都允许，
//        只清运行期绑定与续接前段字典，不改状态机相位/计时/计划；
//      ·【清空本库位】= SlotBindingSession.ClearSlot——**在制库位禁止**（托盘在架且
//        已进入固化流程），空闲库位才可清；防整盘清空绕过"同库位固化时间统一"红线。
//   ② 待放回产品（页签二）：
//      ·【解除】= SlotProductTraceStore.DismissTakeOut——解除"中途取出"待放回履历，
//        之后该 SN 按全新件处理（可放回原库位、不再弹续接口径）；不删追溯历史行，
//        重启后 LoadTakeOutIndex 也不会再把它装回台账。
//   所有操作先 Confirm 二次确认；结果写 StatusText；解除待放回的 DB 写走 Task.Run
//   后台线程（铁律 2），完成后 UiInvoke 回 UI 刷新（台账缓存纯内存读）。
//   会话的 RemoveProduct / ClearSlot 自带日志（宿主注入 LocalLogService），这里只
//   为 DismissTakeOut 记一行人工操作日志。
//
// 怎么改：新增解绑类型 = Core 加方法（带红线兜底）+ 这里加命令 + XAML 加按钮；
//   在制禁整盘清的口径真源是 SlotBindingSession.ClearSlot（IsOccupied/CanClear 只是
//   置灰提示），别把规则只写在 UI。
// 线程：UI 线程构造/命令/集合刷新；仅 DismissTakeOut 的 DB 写放后台。
// =========================================================================

using System.Collections.ObjectModel;
using CureLine.Core.Curing;
using CureLine.Core.Data;
using CureLine.ViewModels;

namespace CureStation.ViewModels;

/// <summary>绑定管理窗"库位卡片"里的一件产品。</summary>
public sealed class SlotBindingProductItem
{
    public int Rack { get; init; }
    public int Level { get; init; }
    public string LocationCode { get; init; } = "";
    public string Sn { get; init; } = "";

    /// <summary>口径说明："全新件" 或 "续接 · 前段 N 分"。</summary>
    public string BasisText { get; init; } = "";
}

/// <summary>绑定管理窗的一个库位卡片（本轮全部绑定产品 + 在制状态）。</summary>
public sealed class SlotBindingCardItem
{
    public int Rack { get; init; }
    public int Level { get; init; }
    public string LocationCode { get; init; } = "";
    public bool IsOccupied { get; init; }

    /// <summary>状态文本：在制·禁止整盘清空 / 空闲。</summary>
    public string StateText => IsOccupied ? "在制 · 禁止整盘清空" : "空闲";

    /// <summary>上料确认状态："上料已确认" / "上料未确认"。</summary>
    public string LoadText { get; init; } = "";

    /// <summary>已绑件数文本（"N 件"）。</summary>
    public string CountText { get; init; } = "";

    /// <summary>该库位已绑产品（逐件可移除）。</summary>
    public IReadOnlyList<SlotBindingProductItem> Products { get; init; } = [];

    /// <summary>整盘清空按钮可用性：在制库位禁用（只能逐件移除误扫产品）。</summary>
    public bool CanClear => !IsOccupied;

    /// <summary>整盘清空按钮悬停提示（在制时说明为什么置灰）。</summary>
    public string ClearTip => IsOccupied
        ? "该库位正在固化流程中，不能整盘清空；可逐件移除误扫产品（不改固化计时）"
        : "清空该库位本轮全部产品绑定（只解除扫码绑定，不改固化计时，历史追溯保留）";
}

/// <summary>绑定管理窗"待放回产品"页签的一行（SlotTakeOutInfo 的展示投影）。</summary>
public sealed class SlotTakeOutRow
{
    public string ProductSn { get; init; } = "";
    public string LocationCode { get; init; } = "";
    public string CuredText { get; init; } = "";
    public string AtText { get; init; } = "";
}

/// <summary>库位绑定管理窗 VM（无 WPF 依赖，可测）。</summary>
public sealed class SlotBindingViewModel : ViewModelBase
{
    private readonly SlotBindingSession _session;
    private readonly SlotProductTraceStore _trace;
    private readonly Func<string, string, bool> _confirm;
    private readonly Action<string>? _log;

    /// <summary>当前绑定簿里的全部库位卡片（按架层升序）。</summary>
    public ObservableCollection<SlotBindingCardItem> Bindings { get; } = new();

    /// <summary>待放回产品台账（按取出时刻升序）。</summary>
    public ObservableCollection<SlotTakeOutRow> TakeOutItems { get; } = new();

    private string _statusText = "";
    /// <summary>底栏操作结果提示（最近一次解绑结果；空=暂无提示）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    private string _bindingSummaryText = "当前没有库位绑定";
    public string BindingSummaryText
    {
        get => _bindingSummaryText;
        private set => Set(ref _bindingSummaryText, value);
    }

    private string _takeOutSummaryText = "当前没有待放回产品";
    public string TakeOutSummaryText
    {
        get => _takeOutSummaryText;
        private set => Set(ref _takeOutSummaryText, value);
    }

    public bool HasBindings => Bindings.Count > 0;
    public bool HasTakeOut => TakeOutItems.Count > 0;

    private bool _showBindings = true;
    /// <summary>当前显示"库位绑定"页签（true）/ "待放回产品"页签（false）。</summary>
    public bool ShowBindings
    {
        get => _showBindings;
        private set
        {
            if (Set(ref _showBindings, value))
                Raise(nameof(ShowTakeOut));
        }
    }

    /// <summary>当前显示"待放回产品"页签（ShowBindings 取反）。</summary>
    public bool ShowTakeOut => !ShowBindings;

    public RelayCommand ShowBindingsCommand { get; }
    public RelayCommand ShowTakeOutCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RemoveProductCommand { get; }
    public RelayCommand ClearSlotCommand { get; }
    public RelayCommand DismissTakeOutCommand { get; }

    /// <summary>
    /// 构造并装载首屏数据（纯内存读：会话快照 + 待放回台账索引，无 DB IO）。
    /// </summary>
    /// <param name="session">主窗扫码会话（解绑直接改它：落盘 + Changed 刷主窗）。</param>
    /// <param name="trace">追溯库（待放回台账查询/解除）。</param>
    /// <param name="confirm">二次确认弹窗（宿主注入 DialogService.Confirm；返回 true=确认）。</param>
    /// <param name="log">操作日志出口（宿主注入 LocalLogService.Write；测试可空）。</param>
    public SlotBindingViewModel(SlotBindingSession session, SlotProductTraceStore trace,
        Func<string, string, bool> confirm, Action<string>? log = null)
    {
        _session = session;
        _trace = trace;
        _confirm = confirm;
        _log = log;

        ShowBindingsCommand = new RelayCommand(() => ShowBindings = true);
        ShowTakeOutCommand = new RelayCommand(() => ShowBindings = false);
        RefreshCommand = new RelayCommand(Load);
        RemoveProductCommand = new RelayCommand(p => RemoveProduct(p as SlotBindingProductItem));
        ClearSlotCommand = new RelayCommand(p => ClearSlot(p as SlotBindingCardItem));
        DismissTakeOutCommand = new RelayCommand(p => DismissTakeOut(p as SlotTakeOutRow));

        Load();
    }

    /// <summary>重建两个页签的数据（纯内存读，UI 线程调用）。</summary>
    public void Load()
    {
        Bindings.Clear();
        foreach (var rec in _session.Snapshot().Bindings
                     .OrderBy(b => b.Rack).ThenBy(b => b.Level))
        {
            bool occupied = _session.IsSlotOccupiedByMachine(rec.Rack, rec.Level);
            var products = new List<SlotBindingProductItem>(rec.ProductCodes.Count);
            foreach (var sn in rec.ProductCodes)
            {
                int prior = 0;
                bool isResume = rec.ResumePriorMinutes != null &&
                                rec.ResumePriorMinutes.TryGetValue(sn, out prior);
                products.Add(new SlotBindingProductItem
                {
                    Rack = rec.Rack,
                    Level = rec.Level,
                    LocationCode = rec.LocationCode,
                    Sn = sn,
                    BasisText = isResume ? $"续接 · 前段 {prior} 分" : "全新件",
                });
            }
            Bindings.Add(new SlotBindingCardItem
            {
                Rack = rec.Rack,
                Level = rec.Level,
                LocationCode = rec.LocationCode,
                IsOccupied = occupied,
                LoadText = rec.LoadConfirmed ? "上料已确认" : "上料未确认",
                CountText = $"{rec.ProductCodes.Count} 件",
                Products = products,
            });
        }
        int totalProducts = Bindings.Sum(b => b.Products.Count);
        BindingSummaryText = Bindings.Count == 0
            ? "当前没有库位绑定"
            : $"已绑定 {Bindings.Count} 个库位 · {totalProducts} 件产品";

        TakeOutItems.Clear();
        foreach (var info in _trace.GetTakeOutLedger().OrderBy(i => i.At))
        {
            TakeOutItems.Add(new SlotTakeOutRow
            {
                ProductSn = info.ProductSn,
                LocationCode = info.LocationCode,
                CuredText = info.CuredMinutes >= 0 ? $"{info.CuredMinutes} 分钟" : "—",
                AtText = info.At == DateTimeOffset.MinValue
                    ? "—"
                    : info.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
            });
        }
        TakeOutSummaryText = TakeOutItems.Count == 0
            ? "当前没有待放回产品"
            : $"待放回 {TakeOutItems.Count} 件（解除后按全新件重新上料，历史追溯保留）";

        Raise(nameof(HasBindings));
        Raise(nameof(HasTakeOut));
    }

    // ---------------- 操作 ----------------

    /// <summary>逐件移除误扫产品（任何状态都允许；只清扫码绑定）。</summary>
    private void RemoveProduct(SlotBindingProductItem? item)
    {
        if (item == null)
            return;
        if (!_confirm(
                $"确认解除库位 {item.LocationCode} 的产品绑定？\n产品：{item.Sn}\n" +
                "只解除扫码绑定，不改固化计时与计划，历史追溯记录保留。",
                "解除产品绑定"))
            return;

        var result = _session.RemoveProduct(item.Rack, item.Level, item.Sn);
        StatusText = result switch
        {
            SlotUnbindResult.Removed =>
                $"已解除库位 {item.LocationCode} 的产品 {item.Sn}（只清扫码绑定，不改计时）",
            SlotUnbindResult.NotFound =>
                $"未找到库位 {item.LocationCode} 的产品 {item.Sn}（可能已被清除）",
            SlotUnbindResult.BlockedOccupied =>
                $"库位 {item.LocationCode} 正在固化流程中，不能整盘清空；可逐件移除误扫产品",
            _ => "",
        };
        Load();
    }

    /// <summary>清空空闲库位本轮全部绑定（在制库位置灰并由 Core 再拦一道）。</summary>
    private void ClearSlot(SlotBindingCardItem? card)
    {
        if (card == null)
            return;
        if (card.IsOccupied)
        {
            StatusText = $"库位 {card.LocationCode} 正在固化流程中，不能整盘清空；可逐件移除误扫产品";
            return;
        }
        if (!_confirm(
                $"确认清空库位 {card.LocationCode} 的全部产品绑定（共 {card.Products.Count} 件）？\n" +
                "只解除扫码绑定，不改固化计时与计划，历史追溯记录保留。",
                "清空库位绑定"))
            return;

        var result = _session.ClearSlot(card.Rack, card.Level);
        StatusText = result switch
        {
            SlotUnbindResult.Removed => $"已清空库位 {card.LocationCode} 的产品绑定",
            SlotUnbindResult.NotFound => $"库位 {card.LocationCode} 已无绑定",
            SlotUnbindResult.BlockedOccupied =>
                $"库位 {card.LocationCode} 正在固化流程中，不能整盘清空；可逐件移除误扫产品",
            _ => "",
        };
        Load();
    }

    /// <summary>
    /// 解除某产品的待放回履历（DB 写走后台线程——铁律 2；完成后回 UI 刷新台账）。
    /// </summary>
    private void DismissTakeOut(SlotTakeOutRow? row)
    {
        if (row == null)
            return;
        if (!_confirm(
                $"确认解除产品 {row.ProductSn} 的待放回履历？\n" +
                "解除后按全新件重新上料（可放回原库位、不再弹续接口径），历史追溯记录保留。",
                "解除待放回"))
            return;

        string sn = row.ProductSn;
        string location = row.LocationCode;
        Task.Run(() =>
        {
            try
            {
                return _trace.DismissTakeOut(sn);
            }
            catch (Exception ex)
            {
                UiInvoke(() =>
                {
                    StatusText = "解除待放回失败：" + ex.Message;
                    Load();
                });
                return false;
            }
        }).ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                UiInvoke(() =>
                {
                    StatusText = "解除待放回失败：" +
                                 (t.Exception?.GetBaseException().Message ?? "未知错误");
                    Load();
                });
                return;
            }
            bool ok = t.Result;
            UiInvoke(() =>
            {
                if (ok)
                {
                    _log?.Invoke(
                        $"人工解除待放回：产品 {sn}（原库位 {location}；只解除待放回履历，历史追溯保留）");
                    StatusText = $"已解除产品 {sn} 的待放回履历，此后按全新件处理";
                }
                else
                {
                    StatusText = $"产品 {sn} 已不在待放回台账";
                }
                Load();
            });
        });
    }
}
