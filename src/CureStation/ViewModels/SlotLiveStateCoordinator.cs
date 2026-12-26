// =========================================================================
// SlotLiveStateCoordinator：库位在架实时态的读写总口（程序①宿主层）
//
// 干什么：把"扫码会话（绑定组）+ 状态机（计时组）"合成一行写进 SQLite 的
//   slot_live_state，并在启动时把库里的在架态读回来恢复主界面。
//   它是**唯一**的实时态写者——绑定与计时两组在同一行里合成一次写完，
//   不会出现"绑定写了、计时是旧的"两套账。
//
// 为什么单独一个类（不塞进 MainViewModel）：
//   ① MainViewModel 已经很大（顶栏/扫码/告警/过账…），再塞读写编排会淹没
//      它的职责；② 本类要**独立可测**（不拉起整个 WPF 主窗就能测"绑定+计时
//      合成一行""启动恢复"两条主线）；③ 读写边界清晰——本类只碰 Core 的
//      会话/状态机/Store 三个接口，不碰 UI。
//
// 线程纪律（铁律 2）：
//   · 写库：全部在后台线程（宿主事件 → 本类内部 Task.Run）。UI 线程只投递。
//   · 读库（启动恢复）：后台线程读 → 回 UI 线程应用（灌绑定会话 + 刷卡片）。
//   · 状态机回读（GetRuntimeState）：本类在**后台线程**调状态机（锁内取快照）
//     ——状态机的事件在它自己的锁内触发，宿主处理器若同步回读会重入死锁，
//     所以这里一律 Task.Run 后再读。
//
// 恢复口径（V0.0.129，用户现场反馈"关软件后固化时间丢失"）：
//   启动时读 slot_live_state 全表：
//     · 绑定组 → 灌 SlotBindingSession（主界面卡片显示"已绑 N 件"、
//       扫码防呆/放回件原库位禁回等判定继续有效）；
//     · 计时组 → 灌状态机的 restoreProvider（AlignFromSnapshot 时按记录
//       续算——断电期间流逝的时间自然计入固化时长，19 小时不会变 24 小时）。
//   老库迁移：现场 V0.0.128 及更早的版本没有 slot_live_state（库里只有
//   slot_product_trace 的产品行），首次启动时从追溯流水的"未结束行"聚合出
//   在架态写进新表（见 SlotLiveStateStore.BuildFromTrace）——现场已有的
//   31 条在架记录（end_reason=0）因此**能直接恢复**，不用手工造配置文件。
//
// 怎么改：新增库位级字段 → 本类合成逻辑 + SlotLiveStateStore 读写两处一致；
//   新增相位 → SlotRuntimeState 覆盖（与状态机枚举同源）。
// =========================================================================

using System.Text.Json;
using System.Text.Json.Serialization;
using CureLine.Core.Curing;
using CureLine.Core.Data;

namespace CureStation.ViewModels;

/// <summary>
/// 库位在架实时态协调器（程序①宿主层；读写 SQLite slot_live_state）。
/// </summary>
public sealed class SlotLiveStateCoordinator
{
    private readonly SlotLiveStateStore _store;
    private readonly SlotBindingSession _bindings;
    private readonly Func<int, int, SlotRuntimeState?> _runtimeOf;
    private readonly Action<string>? _log;

    /// <summary>
    /// 写库串行锁：绑定事件与计时事件可能同时到达，各自 Task.Run 后并发合成
    /// 行——不串行会出现"旧的合成结果后写、覆盖新的"丢更新（后写的行内容更
    /// 旧）。合成时读的是**当前**内存态，所以串行后最后一次写必然是最新的。
    /// </summary>
    private readonly object _writeGate = new();

    /// <summary>
    /// 当前计时态镜像的锁（恢复源读 + 写入更新并发；状态机恢复源在它的大锁内
    /// 被调，这里必须快且不阻塞——纯内存操作，微秒级）。
    /// </summary>
    private readonly object _currentGate = new();

    /// <summary>
    /// 恢复出的计时态缓存（架,层 → 运行态）。状态机的 restoreProvider 从这里取
    /// ——**纯内存读**（provider 在状态机锁内调，绝不能在 provider 里做 DB IO）。
    /// </summary>
    private readonly Dictionary<(int Rack, int Level), SlotRuntimeState> _restoreCache = new();

    /// <summary>恢复缓存是否已就绪（后台读库完成后置 true）。</summary>
    private volatile bool _restoreReady;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 构造。
    /// </summary>
    /// <param name="store">实时态存储（SQLite）。</param>
    /// <param name="bindings">扫码绑定会话（绑定组来源）。</param>
    /// <param name="runtimeOf">
    /// 取某库位当前计时态（架,层 → 运行态；无则 null）。由宿主传
    /// "读状态机 GetRuntimeState"的委托——**只在后台线程调**。
    /// </param>
    /// <param name="log">日志出口（可选）。</param>
    public SlotLiveStateCoordinator(
        SlotLiveStateStore store,
        SlotBindingSession bindings,
        Func<int, int, SlotRuntimeState?> runtimeOf,
        Action<string>? log = null)
    {
        _store = store;
        _bindings = bindings;
        _runtimeOf = runtimeOf;
        _log = log;
    }

    /// <summary>
    /// 当前已知的各库位计时态（架,层 → 运行态）。
    ///
    /// 为什么不是"只存启动时的快照"：断连重连时状态机会再对齐一次——
    /// 若恢复源是**启动快照**，托盘在软件关闭期间已被取走的库位（其行仍
    /// 在库里，因为离架事件要靠机器边沿触发）会被"复活"成幽灵计时器。
    /// 故本表随写随删（托盘取走 → 移除），始终反映**当前**真实在架态。
    /// </summary>
    private readonly Dictionary<(int Rack, int Level), SlotRuntimeState> _current = new();

    /// <summary>
    /// 恢复源（注入 SlotCuringMachine 的 restoreProvider）：
    /// 返回当前已知的各库位计时态。
    ///
    /// **纯内存读**（DB 已在启动时后台读完并缓存）——状态机在它的大锁内调
    /// 本方法，绝不能在这里做 DB IO（会卡住状态机）。
    ///
    /// 返回 null = **恢复数据尚未就绪**（宿主还在后台读库）→ 状态机据此
    /// **整体延后**本次快照对齐（不会"重新计时"把已固化时长清零）；宿主读完
    /// 库后会再调一次 AlignFromSnapshot 续算。
    /// </summary>
    public IReadOnlyDictionary<(int, int), SlotRuntimeState>? RestoreSource
    {
        get
        {
            if (!_restoreReady)
                return null;   // 未就绪 → 状态机延后本次对齐（等数据库读取完成）
            lock (_currentGate)
                return new Dictionary<(int, int), SlotRuntimeState>(_current);
        }
    }

    /// <summary>
    /// 启动恢复（**后台线程**调用）：读库 → 必要时做老库迁移 → 灌绑定会话 +
    /// 灌计时态缓存 → 回 UI 线程刷主界面。
    ///
    /// onUiApply：回 UI 线程应用（灌绑定会话 + 刷卡片）——绑定会话的内存态
    /// 由 UI 线程读写，必须封送。参数=从库里读回的绑定簿。
    /// </summary>
    public void RestoreOnStartup(Func<int, int, int> resolveMinutes, Action<SlotBindingBook> onUiApply)
    {
        try
        {
            _store.EnsureSchema();

            // 老库迁移：现场 V0.0.128 及更早的库没有 slot_live_state——
            // 从追溯流水的"未结束行"（end_reason=0 = 仍在架）聚合出在架态。
            // 只做一次（app_meta 标记）：人工解绑不改追溯历史行，若每次启动都
            // 迁移会把解绑掉的产品"复活"成绑定。
            if (!_store.IsMigrated())
            {
                var migrated = _store.BuildFromTrace(resolveMinutes);
                if (migrated.Count > 0)
                {
                    foreach (var row in migrated)
                        _store.SaveSlot(row);
                    _log?.Invoke(
                        $"库位在架态迁移：自追溯流水恢复 {migrated.Count} 个库位在架记录" +
                        $"（{string.Join("、", migrated.Select(m => m.LocationCode))}）");
                }
                _store.MarkMigrated();
                // 迁移刚按追溯建好（起点 = 追溯开计时时刻，缺失则最早绑定时刻兜底），
                // 无需再做 V0.0.130 的起点自愈。
                _store.MarkStartFixed();
            }
            else if (!_store.IsStartFixed())
            {
                // 【V0.0.130】已迁移库的一次性起点/绑定自愈：V0.0.129 首启时恢复数据
                // 尚未就绪期间，首轮总线托盘边沿被当成"新到位"重计 24 小时（写库把
                // curing_started_at 覆盖成启动时刻，甚至把绑定组写空）。这里对追溯
                // 流水里仍在架（end_reason=0）的库位再对齐一次，把起点修回按最早
                // 绑定/开计时倒推，绑定组被清空的补齐。只做一次（打标记）。
                RepairMigratedStartsFromTrace(resolveMinutes);
                _store.MarkStartFixed();
            }

            var rows = _store.LoadAll();
            var book = new SlotBindingBook();
            int timingCount = 0;
            lock (_currentGate)
            {
                _current.Clear();
                foreach (var row in rows)
                {
                    // 绑定组 → 会话（只恢复有产品的库位）
                    var codes = row.Codes;
                    if (codes.Count > 0)
                    {
                        var boundAt = SlotLiveStateStore.ParseTime(row.BoundAt);
                        book.Bindings.Add(new SlotBindingRecord
                        {
                            Rack = row.Rack,
                            Level = row.Level,
                            ProductCodes = codes,
                            CureBasis = (SlotCureBasis)row.CureBasis,
                            ResumePriorMinutes = row.ResumePrior,
                            BoundAt = boundAt ?? default,
                            UpdatedAt = boundAt ?? default,
                            LoadConfirmed = !string.IsNullOrEmpty(row.LoadConfirmedAt),
                            LoadConfirmedAt = SlotLiveStateStore.ParseTime(row.LoadConfirmedAt),
                        });
                    }
                    // 计时组 → 状态机恢复缓存
                    if (row.PhaseEnum is { } phase &&
                        (phase == SlotPhase.Curing || phase == SlotPhase.Done ||
                         phase == SlotPhase.Terminated))
                    {
                        var started = SlotLiveStateStore.ParseTime(row.CuringStartedAt);
                        if (phase != SlotPhase.Curing || started != null)
                        {
                            _current[(row.Rack, row.Level)] = new SlotRuntimeState(
                                row.Rack, row.Level, phase, started, row.PlannedMinutes,
                                SlotLiveStateStore.ParseTime(row.TerminatedAt));
                            timingCount++;
                        }
                    }
                }
            }
            _restoreReady = true;

            // 回 UI 线程应用（灌绑定会话 + 刷卡片）
            onUiApply(book);
            if (book.Bindings.Count > 0 || timingCount > 0)
            {
                _log?.Invoke(
                    $"启动恢复：自数据库恢复 {timingCount} 个在制库位计时态、" +
                    $"{book.Bindings.Count} 个在架绑定");
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"启动恢复失败（{ex.Message}）——按无在架态启动，绑定与固化时间需重新扫码/重新计时");
            _restoreReady = true;
            onUiApply(new SlotBindingBook());
        }
    }

    /// <summary>
    /// 【V0.0.130】已迁移库的一次性起点/绑定自愈（只在 v1 已迁移、v2 未自愈的升级首启调用）：
    ///
    /// 干什么：把 slot_live_state 的 Curing 行与追溯流水（仍在架 end_reason=0 的库位）对齐——
    ///   · 起点取"追溯起点（真实开计时，缺失则最早绑定时刻兜底）"与库行现有起点的
    ///     较早者——按入库/绑定时间倒推剩余时长；被 V0.0.129 恢复竞态覆盖成启动
    ///     时刻的脏行由此修回；
    ///   · 库行绑定组为空而追溯有未结束产品 → 按追溯补齐产品清单/绑定时刻/上料确认/
    ///     口径/续接前段（竞态下 WriteSlot 抢先写出空绑定组时丢的数据）；
    ///   · 追溯仍在架但实时态表缺该行 → 补插一行。
    ///
    /// 为什么只在升级首启做一次：之后现场正常"先扫码后放托盘"的新轮次绑定可能早于
    /// 开计时（先绑后到位），若每次启动都按追溯取较早者会把起点提前（多算已固化）。
    /// </summary>
    private void RepairMigratedStartsFromTrace(Func<int, int, int> resolveMinutes)
    {
        var rebuilt = _store.BuildFromTrace(resolveMinutes);
        if (rebuilt.Count == 0)
            return;
        var existing = _store.LoadAll().ToDictionary(r => (r.Rack, r.Level));
        int fixedCount = 0;
        foreach (var tr in rebuilt)
        {
            var key = (tr.Rack, tr.Level);
            if (!existing.TryGetValue(key, out var row))
            {
                // 追溯仍在架但实时态表没这行 → 补插（正常不会发生，防竞态删行）。
                if (tr.Codes.Count > 0 && tr.PhaseEnum == SlotPhase.Curing)
                {
                    _store.SaveSlot(tr);
                    fixedCount++;
                }
                continue;
            }
            if (row.PhaseEnum != SlotPhase.Curing)
                continue; // Done/Terminated 是运行期结果，不动

            bool changed = false;
            var curStart = SlotLiveStateStore.ParseTime(row.CuringStartedAt);
            var trStart = SlotLiveStateStore.ParseTime(tr.CuringStartedAt);
            if (trStart is { } earlier && (curStart == null || earlier < curStart))
            {
                string oldText = curStart.HasValue
                    ? SlotLiveStateStore.FormatTime(curStart)
                    : "（空）";
                row.CuringStartedAt = SlotLiveStateStore.FormatTime(earlier);
                changed = true;
                _log?.Invoke(
                    $"库位在架态起点自愈：架{row.Rack}层{row.Level} 固化起点 {oldText} → " +
                    $"{row.CuringStartedAt}（按追溯最早绑定/开计时倒推）");
            }
            var trBound = SlotLiveStateStore.ParseTime(tr.BoundAt);
            var curBound = SlotLiveStateStore.ParseTime(row.BoundAt);
            if (trBound is { } b && (curBound == null || b < curBound))
            {
                row.BoundAt = tr.BoundAt;
                changed = true;
            }
            if (row.Codes.Count == 0 && tr.Codes.Count > 0)
            {
                row.ProductCodes = tr.ProductCodes;
                row.LoadConfirmedAt = tr.LoadConfirmedAt;
                row.CureBasis = tr.CureBasis;
                row.ResumePriorMinutes = tr.ResumePriorMinutes;
                changed = true;
                _log?.Invoke(
                    $"库位在架态绑定补齐：架{row.Rack}层{row.Level} 自追溯恢复 {tr.Codes.Count} 个产品");
            }
            if (changed)
            {
                _store.SaveSlot(row);
                fixedCount++;
            }
        }
        if (fixedCount > 0)
            _log?.Invoke($"库位在架态自愈：修正/补齐 {fixedCount} 个库位（V0.0.129 恢复竞态遗留）");
    }

    /// <summary>
    /// 某库位绑定变化（宿主收到 SlotBindingSession.SlotChanged 时调用）：
    /// 重新合成该库位整行写库。
    ///
    /// **宿主事件在 UI 线程触发** → 本方法内部 Task.Run 写库（铁律 2）。
    /// 绑定变了但计时态也要一起写——所以这里回读状态机（后台线程，安全）。
    /// </summary>
    public void OnSlotChanged(int rack, int level)
    {
        Task.Run(() => WriteSlot(rack, level));
    }

    /// <summary>
    /// 某库位计时态变化（宿主收到 SlotCuringMachine.RuntimeChanged 时调用）：
    /// 重新合成该库位整行写库。
    ///
    /// **状态机事件在其锁内触发** → 本方法只做 Task.Run 投递（不同步回读状态机，
    /// 否则重入死锁——状态机的红线）。
    /// </summary>
    public void OnRuntimeChanged(int rack, int level)
    {
        Task.Run(() => WriteSlot(rack, level));
    }

    /// <summary>
    /// 某库位整行落库（后台线程）：绑定组（会话）+ 计时组（状态机）合成一行。
    /// 两组都空（托盘已走）→ 删行。
    ///
    /// 写库串行（_writeGate）：保证"后写的行内容更新"，不丢更新。
    /// </summary>
    private void WriteSlot(int rack, int level)
    {
        try
        {
            lock (_writeGate)
            {
                var binding = _bindings.Get(rack, level);
                var runtime = _runtimeOf(rack, level);

                bool hasBinding = binding != null && binding.ProductCodes.Count > 0;
                bool hasTiming = runtime != null && runtime.IsPersistablePhase;

                // 当前计时态镜像同步更新：托盘取走（计时态消失）→ 恢复源里也要
                // 消失，否则断连重连时会把已取走的库位"复活"成幽灵计时器。
                lock (_currentGate)
                {
                    if (hasTiming)
                        _current[(rack, level)] = runtime!;
                    else
                        _current.Remove((rack, level));
                }

                if (!hasBinding && !hasTiming)
                {
                    // 该库位此刻在架的东西全没了（托盘取走）→ 删行。
                    _store.DeleteSlot(rack, level);
                    return;
                }

                var row = new SlotLiveState
                {
                    Rack = rack,
                    Level = level,
                    ProductCodes = hasBinding
                        ? JsonSerializer.Serialize(binding!.ProductCodes, JsonOptions)
                        : "[]",
                    CureBasis = (int)(binding?.CureBasis ?? SlotCureBasis.Unset),
                    ResumePriorMinutes = binding != null && binding.ResumePriorMinutes.Count > 0
                        ? JsonSerializer.Serialize(binding.ResumePriorMinutes, JsonOptions)
                        : "{}",
                    BoundAt = SlotLiveStateStore.FormatTime(binding?.BoundAt),
                    LoadConfirmedAt = SlotLiveStateStore.FormatTime(binding?.LoadConfirmedAt),
                    Phase = runtime?.Phase.ToString() ?? "",
                    CuringStartedAt = SlotLiveStateStore.FormatTime(runtime?.StartedAt),
                    PlannedMinutes = runtime?.TotalMinutes ?? 0,
                    TerminatedAt = SlotLiveStateStore.FormatTime(runtime?.TerminatedAt),
                };
                _store.SaveSlot(row);
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"库位在架态落库失败（{ex.Message}）——内存态继续有效，重启后可能丢失该库位在架信息");
        }
    }
}
