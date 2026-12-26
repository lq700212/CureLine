// =========================================================================
// SlotLiveStateCoordinatorTests：库位在架实时态协调器（程序①宿主层）
//
//   ① 绑定+计时合成一行写库（两侧同源，不分叉）；
//   ② 只改一侧 → 另一侧原样保留（不丢已绑产品）；
//   ③ 两侧都空 → 删行（托盘取走）；
//   ④ 启动恢复：库里在架态 → 灌绑定会话 + 计时恢复源（19 小时不会变 24 小时）；
//   ⑤ 老库迁移：库里只有追溯流水 → 自动迁出在架态并恢复。
//
// 用假状态机（Func 返回运行态）替代真状态机：协调器只依赖"回读某库位运行态"
// 这一个接口——测试替身即可覆盖合成/删除/恢复三条主线。
// =========================================================================

using CureLine.Core.Curing;
using CureLine.Core.Data;
using CureLine.Core.Infrastructure;
using CureStation.ViewModels;

namespace CureLine.Tests;

public class SlotLiveStateCoordinatorTests
{
    /// <summary>测试用假状态机：按库位返回运行态（可随时改）。</summary>
    private sealed class FakeRuntime
    {
        public readonly Dictionary<(int Rack, int Level), SlotRuntimeState> States = new();
        public SlotRuntimeState? Get(int rack, int level) =>
            States.TryGetValue((rack, level), out var s) ? s : null;
    }

    private static (SlotLiveStateStore Live, SlotBindingSession Session, FakeRuntime Runtime,
        SlotLiveStateCoordinator Coordinator, string DbPath) NewCoordinator()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CureCoord_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string db = Path.Combine(dir, "CureLine.db3");
        var live = new SlotLiveStateStore(new SqliteHelper(db));
        live.EnsureSchema();
        var session = new SlotBindingSession();
        var runtime = new FakeRuntime();
        var coordinator = new SlotLiveStateCoordinator(
            live, session, (rack, level) => runtime.Get(rack, level));
        return (live, session, runtime, coordinator, db);
    }

    /// <summary>等后台写库任务落地（协调器内部 Task.Run 写库，测试需等一下）。</summary>
    private static void WaitForWrite(Func<bool> done, int timeoutMs = 3000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs && !done())
            Thread.Sleep(20);
    }

    [Fact(DisplayName = "协调器_绑定与计时合成一行写库")]
    public void WriteSlot_ComposesBindingAndTiming()
    {
        var (live, session, runtime, coordinator, _) = NewCoordinator();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        session.Handle("A02");                       // 扫库位码（A02 = 架1层2）
        session.Handle("SN-001");                    // 扫产品码
        runtime.States[(1, 2)] = new SlotRuntimeState(1, 2, SlotPhase.Curing, at, 1440, null);

        coordinator.OnSlotChanged(1, 2);
        WaitForWrite(() => live.LoadSlot(1, 2) != null);

        var row = live.LoadSlot(1, 2)!;
        Assert.Equal(new[] { "SN-001" }, row.Codes.ToArray());
        Assert.Equal(nameof(SlotPhase.Curing), row.Phase);
        Assert.Equal(1440, row.PlannedMinutes);
        Assert.Equal(at, row.StartedAt);
    }

    [Fact(DisplayName = "协调器_只改计时不丢已绑产品")]
    public void WriteSlot_TimingOnly_KeepsBinding()
    {
        var (live, session, runtime, coordinator, _) = NewCoordinator();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        session.Handle("A02");
        session.Handle("SN-001");
        runtime.States[(1, 2)] = new SlotRuntimeState(1, 2, SlotPhase.Curing, at, 1440, null);
        coordinator.OnSlotChanged(1, 2);
        WaitForWrite(() => live.LoadSlot(1, 2)?.Codes.Count == 1);

        // 计时推进到放行（绑定不动）
        runtime.States[(1, 2)] = new SlotRuntimeState(1, 2, SlotPhase.Done, at, 1440, null);
        coordinator.OnRuntimeChanged(1, 2);
        WaitForWrite(() => live.LoadSlot(1, 2)?.Phase == nameof(SlotPhase.Done));

        var row = live.LoadSlot(1, 2)!;
        Assert.Equal(nameof(SlotPhase.Done), row.Phase);
        Assert.Equal(new[] { "SN-001" }, row.Codes.ToArray());   // 绑定没丢
    }

    [Fact(DisplayName = "协调器_两侧都空则删行（托盘取走）")]
    public void WriteSlot_BothEmpty_DeletesRow()
    {
        var (live, session, runtime, coordinator, _) = NewCoordinator();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        session.Handle("A02");
        session.Handle("SN-001");
        runtime.States[(1, 2)] = new SlotRuntimeState(1, 2, SlotPhase.Curing, at, 1440, null);
        coordinator.OnSlotChanged(1, 2);
        WaitForWrite(() => live.LoadSlot(1, 2) != null);

        // 托盘取走：绑定清空 + 计时回空闲 → 整行删除
        session.Remove(1, 2);
        runtime.States.Remove((1, 2));
        coordinator.OnSlotChanged(1, 2);
        WaitForWrite(() => live.LoadSlot(1, 2) == null);

        Assert.Null(live.LoadSlot(1, 2));
        Assert.Equal(0, live.Count());
    }

    [Fact(DisplayName = "启动恢复_自数据库恢复绑定与固化时间")]
    public void RestoreOnStartup_RestoresBindingAndTiming()
    {
        var (live, session, runtime, coordinator, _) = NewCoordinator();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        // 库里已有在架态（模拟上次运行留下的）
        live.SaveSlot(new SlotLiveState
        {
            Rack = 2, Level = 2,
            ProductCodes = "[\"SN-001\",\"SN-002\"]",
            BoundAt = SlotLiveStateStore.FormatTime(at),
            LoadConfirmedAt = SlotLiveStateStore.FormatTime(at.AddMinutes(1)),
            Phase = nameof(SlotPhase.Curing),
            CuringStartedAt = SlotLiveStateStore.FormatTime(at),
            PlannedMinutes = 1440,
        });

        SlotBindingBook? applied = null;
        coordinator.RestoreOnStartup((r, l) => 1440, book => applied = book);

        // 绑定恢复
        Assert.NotNull(applied);
        Assert.Single(applied!.Bindings);
        Assert.Equal(new[] { "SN-001", "SN-002" }, applied.Bindings[0].ProductCodes.ToArray());

        // 计时恢复源：断电期间流逝的时间自然计入（19 小时不会变 24 小时）
        var source = coordinator.RestoreSource;
        Assert.NotNull(source);
        Assert.True(source!.ContainsKey((2, 2)));
        var state = source[(2, 2)];
        Assert.Equal(SlotPhase.Curing, state.Phase);
        Assert.Equal(at, state.StartedAt);
        Assert.Equal(1440, state.TotalMinutes);
    }

    [Fact(DisplayName = "启动恢复_老库自动迁出在架态")]
    public void RestoreOnStartup_MigratesLegacyTrace()
    {
        var (live, session, runtime, coordinator, dbPath) = NewCoordinator();
        var trace = new SlotProductTraceStore(new SqliteHelper(dbPath));
        trace.EnsureSchema();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        // 老库形态：只有追溯流水，没有实时态表
        trace.AddBound(2, 2, "SN-LEGACY-1", at);
        trace.AddBound(2, 2, "SN-LEGACY-2", at.AddSeconds(5));
        trace.MarkLoadConfirmed(2, 2, at.AddMinutes(1));

        SlotBindingBook? applied = null;
        coordinator.RestoreOnStartup((r, l) => 1440, book => applied = book);

        // 自动迁出：产品清单 + 保守固化起点（老库无真实开计时时刻）
        Assert.NotNull(applied);
        Assert.Single(applied!.Bindings);
        Assert.Equal(new[] { "SN-LEGACY-1", "SN-LEGACY-2" },
            applied.Bindings[0].ProductCodes.ToArray());

        var source = coordinator.RestoreSource;
        Assert.NotNull(source);
        Assert.True(source!.ContainsKey((2, 2)));
        Assert.Equal(SlotPhase.Curing, source[(2, 2)].Phase);
        Assert.Equal(1440, source[(2, 2)].TotalMinutes);
    }

    [Fact(DisplayName = "起点自愈_已迁移库被竞态重计后按追溯绑定时刻修回并补回绑定")]
    public void RestoreOnStartup_RepairsPollutedStartFromTrace()
    {
        // V0.0.130 现场根因回归：V0.0.129 首启时恢复未就绪→首轮托盘边沿重计 24h，
        // 把已迁移行的 curing_started_at 覆盖成启动时刻、绑定组写空。V0.0.130 首启
        // （v1 已迁移、v2 未自愈）要按追溯流水仍在架行把起点修回最早绑定时刻并补绑定。
        var (live, session, runtime, coordinator, dbPath) = NewCoordinator();
        var trace = new SlotProductTraceStore(new SqliteHelper(dbPath));
        trace.EnsureSchema();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));
        trace.AddBound(1, 2, "SN-1", at);
        trace.AddBound(1, 2, "SN-2", at.AddSeconds(5));
        trace.MarkLoadConfirmed(1, 2, at.AddMinutes(10));

        live.MarkMigrated(); // v1 已做完（老库已迁过）
        live.SaveSlot(new SlotLiveState
        {
            Rack = 1, Level = 2,
            ProductCodes = "[]",                       // 竞态 WriteSlot 写空
            BoundAt = "",
            LoadConfirmedAt = "",
            Phase = nameof(SlotPhase.Curing),
            CuringStartedAt = SlotLiveStateStore.FormatTime(at.AddHours(9)), // 被覆盖成启动时刻
            PlannedMinutes = 1440,
        });

        SlotBindingBook? applied = null;
        coordinator.RestoreOnStartup((r, l) => 1440, book => applied = book);

        Assert.True(live.IsStartFixed());
        var row = live.LoadSlot(1, 2)!;
        Assert.Equal(at, row.StartedAt);                               // 起点修回最早绑定时刻
        Assert.Equal(SlotLiveStateStore.FormatTime(at), row.BoundAt);
        Assert.Equal(new[] { "SN-1", "SN-2" }, row.Codes.ToArray());   // 绑定补齐
        Assert.NotNull(applied);
        Assert.Single(applied!.Bindings);
        Assert.Equal(new[] { "SN-1", "SN-2" }, applied.Bindings[0].ProductCodes.ToArray());
        var source = coordinator.RestoreSource!;
        Assert.Equal(at, source[(1, 2)].StartedAt);
        Assert.Equal(1440, source[(1, 2)].TotalMinutes);
    }
}
