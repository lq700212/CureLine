// =========================================================================
// SlotBindingManageTests：库位绑定管理窗 + 原库位放回弹窗文案 + 主窗门禁
//   V0.0.125（解绑功能 + 消原库位禁回死锁）：
//   ① SlotBindingViewModel 装载/两页签/逐件移除（确认/取消）/空闲清空/
//      在制禁整盘清空/解除待放回（后台写库后刷新台账）；
//   ② SlotReloadViewModel 文案区分"放回原库位（上一轮已结束）"与"放入新库位"；
//   ③ MainViewModel.OpenSlotBindingCommand 管理员+ 门禁并传 owner 会话/追溯库。
// =========================================================================

using System.Diagnostics;
using CureLine.Core.Curing;
using CureLine.Core.Data;
using CureLine.Core.Infrastructure;
using CureLine.Core.Security;
using CureLine.Tests.Mocks;
using CureStation.ViewModels;

namespace CureLine.Tests;

public class SlotBindingManageTests : IDisposable
{
    private readonly string _tmp;
    private readonly DateTimeOffset _now = new(2026, 12, 23, 8, 0, 0, TimeSpan.FromHours(8));

    public SlotBindingManageTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "CureBind_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { }
    }

    /// <summary>等后台 Task（DismissTakeOut 写库）回填完成（同 TraceReport 测试手法）。</summary>
    private static void WaitUntil(Func<bool> condition, string what = "等待超时")
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < 5000)
            Thread.Sleep(10);
        Assert.True(condition(), what);
    }

    /// <summary>建临时追溯库 + 会话（内存持久化桩，收集日志）。</summary>
    private (SlotBindingSession Session, SlotProductTraceStore Trace, List<string> Logs)
        MakeSessionAndTrace(
            Func<int, int, bool>? slotOccupied = null,
            Func<int, int, bool>? originBusy = null,
            Func<string, SlotTakeOutInfo?>? takeOutLookup = null,
            Func<SlotReloadPrompt, SlotReloadChoice>? resumeDecider = null)
    {
        var db = new SqliteHelper(Path.Combine(_tmp, "trace.db3"));
        db.EnsureDatabase();
        var trace = new SlotProductTraceStore(db);
        trace.EnsureSchema();

        var logs = new List<string>();
        var session = new SlotBindingSession(new SlotBindingBook(),
            clock: () => _now,
            persist: _ => { },
            log: logs.Add,
            takeOutLookup: takeOutLookup,
            resumeDecider: resumeDecider,
            slotOccupiedProvider: slotOccupied,
            originSlotBusyProvider: originBusy);
        return (session, trace, logs);
    }

    private static DateTimeOffset At(int hour, int minute) =>
        new(DateTime.Today.AddHours(hour).AddMinutes(minute));

    // ---------------- 绑定管理窗 VM ----------------

    [Fact(DisplayName = "绑定管理_装载库位卡片与待放回台账")]
    public void BindingVm_LoadsCardsAndTakeOutLedger()
    {
        var (session, trace, logs) = MakeSessionAndTrace(
            takeOutLookup: sn => sn == "SN-R1" ? new SlotTakeOutInfo
            {
                ProductSn = "SN-R1", Rack = 2, Level = 1, CuredMinutes = 480,
            } : null,
            resumeDecider: _ => SlotReloadChoice.Resume);

        // A01：全新件两件 + 上料确认
        session.Handle("A01");
        session.Handle("SN-1");
        session.Handle("SN-2");
        session.Handle("A01");
        // C03：续接件（前段 480 分）
        session.Handle("C03");
        session.Handle("SN-R1");

        // 待放回台账：一件报警确认取出的产品
        trace.AddBound(2, 1, "SN-R", At(8, 0));
        trace.MarkCuringStarted(2, 1, At(8, 1), 1440);
        trace.MarkTakenOut(2, 1, "SN-R", At(8, 30), 480 * 60);
        Assert.Equal("SN-R", trace.GetTakeOutLedger().Single().ProductSn);

        var confirms = new List<string>();
        var vm = new SlotBindingViewModel(session, trace,
            (msg, title) => { confirms.Add(title); return true; }, logs.Add);

        Assert.Equal(2, vm.Bindings.Count);
        var a01 = vm.Bindings[0];
        Assert.Equal("A01", a01.LocationCode);
        Assert.Equal("空闲", a01.StateText);
        Assert.True(a01.CanClear);
        Assert.Equal("上料已确认", a01.LoadText);
        Assert.Equal("2 件", a01.CountText);
        Assert.Equal(new[] { "SN-1", "SN-2" }, a01.Products.Select(p => p.Sn).ToArray());
        Assert.All(a01.Products, p => Assert.Equal("全新件", p.BasisText));

        var c03 = vm.Bindings[1];
        Assert.Equal("C03", c03.LocationCode);
        Assert.Equal("上料未确认", c03.LoadText);
        Assert.Equal("1 件", c03.CountText);
        Assert.Contains("续接", c03.Products[0].BasisText);
        Assert.Contains("480", c03.Products[0].BasisText);

        var row = Assert.Single(vm.TakeOutItems);
        Assert.Equal("SN-R", row.ProductSn);
        Assert.Equal("B02", row.LocationCode);
        Assert.Equal("480 分钟", row.CuredText);
        Assert.NotEqual("—", row.AtText);

        Assert.True(vm.HasBindings);
        Assert.True(vm.HasTakeOut);
        Assert.Contains("2 个库位", vm.BindingSummaryText);
        Assert.Contains("3 件产品", vm.BindingSummaryText);
        Assert.Contains("待放回 1 件", vm.TakeOutSummaryText);
        Assert.True(vm.ShowBindings);
        Assert.False(vm.ShowTakeOut);
        Assert.Empty(confirms);
        // 构造只读，不产生任何解绑日志
        Assert.DoesNotContain(logs, m => m.StartsWith("解绑："));
    }

    [Fact(DisplayName = "绑定管理_页签切换（库位绑定 ↔ 待放回产品）")]
    public void BindingVm_TabSwitch()
    {
        var (session, trace, logs) = MakeSessionAndTrace();
        var vm = new SlotBindingViewModel(session, trace, (_, _) => true, logs.Add);

        vm.ShowTakeOutCommand.Execute(null);
        Assert.False(vm.ShowBindings);
        Assert.True(vm.ShowTakeOut);

        vm.ShowBindingsCommand.Execute(null);
        Assert.True(vm.ShowBindings);
        Assert.False(vm.ShowTakeOut);
        Assert.Empty(vm.Bindings);
        Assert.Equal("当前没有库位绑定", vm.BindingSummaryText);
        Assert.Equal("当前没有待放回产品", vm.TakeOutSummaryText);
    }

    [Fact(DisplayName = "绑定管理_逐件移除：取消确认不改、确认后移除并刷新")]
    public void BindingVm_RemoveProduct_ConfirmCancelAndOk()
    {
        var (session, trace, logs) = MakeSessionAndTrace();
        session.Handle("A01");
        session.Handle("SN-1");
        session.Handle("SN-2");
        session.Handle("A01");

        bool allow = false;
        var confirms = new List<string>();
        var vm = new SlotBindingViewModel(session, trace,
            (_, title) => { confirms.Add(title); return allow; }, logs.Add);
        var target = vm.Bindings[0].Products[1];

        // 取消二次确认 → 不动（也不落日志）
        vm.RemoveProductCommand.Execute(target);
        Assert.Single(confirms);
        Assert.Equal("2 件", vm.Bindings[0].CountText);
        Assert.Equal(2, session.ProductCount(1, 1));
        Assert.DoesNotContain(logs, m => m.StartsWith("解绑："));

        // 确认 → 只移除 SN-2，剩余 SN-1 保留
        allow = true;
        vm.RemoveProductCommand.Execute(target);
        Assert.Equal(2, confirms.Count);
        Assert.Equal("1 件", vm.Bindings[0].CountText);
        Assert.Equal(new[] { "SN-1" }, vm.Bindings[0].Products.Select(p => p.Sn).ToArray());
        Assert.Contains("已解除", vm.StatusText);
        Assert.Contains("SN-2", vm.StatusText);
        Assert.Contains(logs, m => m.Contains("移除产品 SN-2"));
        Assert.Equal(new[] { "SN-1" }, session.Get(1, 1)!.ProductCodes.ToArray());
    }

    [Fact(DisplayName = "绑定管理_在制库位清空置灰并被拦；空闲后清空成功")]
    public void BindingVm_ClearSlot_BlockedWhileOccupied_ThenAllowedWhenIdle()
    {
        bool occupied = false;
        var (session, trace, logs) = MakeSessionAndTrace(slotOccupied: (_, _) => occupied);
        session.Handle("A01");
        session.Handle("SN-1");
        session.Handle("SN-2");
        session.Handle("A01");
        occupied = true;   // 状态机：托盘在架已进入固化流程（WaitingGate/Curing/Done/Terminated）

        var confirms = new List<string>();
        var vm = new SlotBindingViewModel(session, trace,
            (_, title) => { confirms.Add(title); return true; }, logs.Add);
        var card = vm.Bindings[0];
        Assert.True(card.IsOccupied);
        Assert.False(card.CanClear);                       // 按钮置灰
        Assert.Contains("在制", card.StateText);
        Assert.Contains("不能整盘清空", card.ClearTip);

        // 即使绕过按钮执行命令：不弹确认、直接提示并保持绑定不动（VM 第一道闸）
        vm.ClearSlotCommand.Execute(card);
        Assert.Empty(confirms);
        Assert.Contains("不能整盘清空", vm.StatusText);
        Assert.Equal(2, session.ProductCount(1, 1));

        // 即便有旧卡片参数直接调 Core 也拦（第二道闸——红线真源）
        Assert.Equal(SlotUnbindResult.BlockedOccupied, session.ClearSlot(1, 1));
        Assert.Equal(2, session.ProductCount(1, 1));

        // 空闲后刷新 → 可清空；确认后整条记录移除并刷新卡片
        occupied = false;
        vm.RefreshCommand.Execute(null);
        Assert.False(vm.Bindings[0].IsOccupied);
        Assert.True(vm.Bindings[0].CanClear);
        vm.ClearSlotCommand.Execute(vm.Bindings[0]);
        Assert.Single(confirms);
        Assert.Equal("清空库位绑定", confirms[0]);
        Assert.Null(session.Get(1, 1));
        Assert.Empty(vm.Bindings);
        Assert.False(vm.HasBindings);
        Assert.Contains("已清空", vm.StatusText);
        Assert.Contains(logs, m => m.Contains("整盘绑定已清空"));
    }

    [Fact(DisplayName = "绑定管理_解除待放回：后台写库→台账移除→写操作日志")]
    public void BindingVm_DismissTakeOut_AsyncRemovesLedgerAndLogs()
    {
        var (session, trace, logs) = MakeSessionAndTrace();
        trace.AddBound(2, 1, "SN-R", At(8, 0));
        trace.MarkCuringStarted(2, 1, At(8, 1), 1440);
        trace.MarkTakenOut(2, 1, "SN-R", At(8, 30), 480 * 60);

        var confirms = new List<string>();
        var vm = new SlotBindingViewModel(session, trace,
            (_, title) => { confirms.Add(title); return true; }, logs.Add);
        Assert.Single(vm.TakeOutItems);

        vm.DismissTakeOutCommand.Execute(vm.TakeOutItems[0]);
        WaitUntil(() => vm.TakeOutItems.Count == 0, "解除待放回后台账应清空");

        Assert.Single(confirms);
        Assert.Equal("解除待放回", confirms[0]);
        Assert.Null(trace.TryGetTakeOut("SN-R"));
        Assert.Empty(trace.GetTakeOutLedger());
        Assert.False(vm.HasTakeOut);
        Assert.Contains("已解除产品 SN-R", vm.StatusText);
        Assert.Contains(logs, m => m.Contains("人工解除待放回：产品 SN-R"));

        // 历史追溯行保留（质量事实不删）
        var row = Assert.Single(trace.Query(new SlotTraceFilter(), 0, 10));
        Assert.Equal(SlotTraceEndReason.TakenOut, row.EndReason);
        Assert.Equal(480, row.CuredMinutes);
    }

    // ---------------- 放回口径弹窗文案（原库位 vs 新库位） ----------------

    [Fact(DisplayName = "放回口径窗_原库位已结束改口为仍放回原库位，新库位照旧")]
    public void SlotReloadVm_Wording_DistinguishesOriginLocation()
    {
        var origin = new SlotReloadPrompt
        {
            ProductSn = "SN-R", LocationCode = "B02", PreviousLocationCode = "B02",
            PriorMinutes = 480, PlanMinutes = 1440,
        };
        Assert.True(origin.IsOriginLocation);
        var vmOrigin = new SlotReloadViewModel(origin, () => { });
        Assert.Contains("原库位上一轮已结束", vmOrigin.Message);
        Assert.Contains("仍放回库位 B02", vmOrigin.Message);
        Assert.Contains("累计固化 480 分钟", vmOrigin.Message);
        vmOrigin.FreshCommand.Execute(null);
        Assert.Equal(SlotReloadChoice.Fresh, vmOrigin.Choice);

        var other = new SlotReloadPrompt
        {
            ProductSn = "SN-R", LocationCode = "C03", PreviousLocationCode = "B02",
            PriorMinutes = 480, PlanMinutes = 1440,
        };
        Assert.False(other.IsOriginLocation);
        var vmOther = new SlotReloadViewModel(other, () => { });
        Assert.Contains("本次放入库位 C03", vmOther.Message);
        Assert.DoesNotContain("原库位上一轮已结束", vmOther.Message);
        vmOther.ResumeCommand.Execute(null);
        Assert.Equal(SlotReloadChoice.Resume, vmOther.Choice);
    }

    // ---------------- 主窗门禁与传参 ----------------

    [Fact(DisplayName = "主窗_库位绑定管理：仅管理员+可开并传入会话与追溯库")]
    public void MainVm_OpenSlotBinding_AdminGate()
    {
        using var scope = new TestScope();
        Directory.CreateDirectory(AppPaths.ConfigDir);
        IniFile.Write(AppPaths.ConfigIni, "setting", "Simulate", "1");
        var fake = new FakeCureDialogService();
        using var vm = new MainViewModel(fake);

        // 未登录：拦
        vm.OpenSlotBindingCommand.Execute(null);
        Assert.Contains(fake.Calls, c => c.Contains("未登录"));
        Assert.DoesNotContain("ShowSlotBinding", fake.Calls);

        // 操作员：权限不足
        fake.LoginResult = ("operator", OperatorRole.Operator);
        vm.LoginCommand.Execute(null);
        vm.OpenSlotBindingCommand.Execute(null);
        Assert.Contains(fake.Calls, c => c.Contains("权限不足"));
        Assert.DoesNotContain("ShowSlotBinding", fake.Calls);

        // 管理员：放行并传入主窗同一份会话/追溯库
        fake.LoginResult = ("admin", OperatorRole.Admin);
        vm.LoginCommand.Execute(null);
        vm.OpenSlotBindingCommand.Execute(null);
        Assert.Contains("ShowSlotBinding", fake.Calls);
        Assert.NotNull(fake.SlotBindingSession);
        Assert.NotNull(fake.SlotBindingTraceStore);
    }
}
