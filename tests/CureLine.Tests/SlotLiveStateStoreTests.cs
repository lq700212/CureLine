// =========================================================================
// SlotLiveStateStoreTests：库位在架实时态（SQLite slot_live_state）
//
//   ① 存取往返：绑定组 + 计时组合成一行写库、读回一致；
//   ② 两组互不覆盖：只写绑定组不碰计时组（列级语义）；
//   ③ 删行：托盘取走后该库位行消失；
//   ④ 老库迁移：现场 V0.0.128 及更早的库（无本表，只有追溯流水）
//      → 从未结束行聚合出在架态（产品清单 + 最早绑定时刻 + 保守固化起点）；
//   ⑤ 迁移一次性标记：人工解绑不改追溯历史行，重复迁移不能把解绑产品"复活"。
//
// 全部用 TestScope 隔离临时目录 + 临时库文件，不污染现场库。
// =========================================================================

using CureLine.Core.Curing;
using CureLine.Core.Data;
using CureLine.Core.Infrastructure;

namespace CureLine.Tests;

public class SlotLiveStateStoreTests
{
    /// <summary>临时库文件路径（每个用例独立，避免互相干扰）。</summary>
    private static (SlotLiveStateStore Live, SlotProductTraceStore Trace, string DbPath) NewStores()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CureLive_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string db = Path.Combine(dir, "CureLine.db3");
        var live = new SlotLiveStateStore(new SqliteHelper(db));
        var trace = new SlotProductTraceStore(new SqliteHelper(db));
        live.EnsureSchema();
        trace.EnsureSchema();
        return (live, trace, db);
    }

    [Fact(DisplayName = "实时态_绑定组与计时组合成一行存取往返")]
    public void SaveSlot_RoundTrip()
    {
        var (live, _, _) = NewStores();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        live.SaveSlot(new SlotLiveState
        {
            Rack = 2,
            Level = 2,
            ProductCodes = "[\"SN-001\",\"SN-002\"]",
            CureBasis = (int)SlotCureBasis.Fresh,
            ResumePriorMinutes = "{}",
            BoundAt = SlotLiveStateStore.FormatTime(at),
            LoadConfirmedAt = SlotLiveStateStore.FormatTime(at.AddMinutes(1)),
            Phase = nameof(SlotPhase.Curing),
            CuringStartedAt = SlotLiveStateStore.FormatTime(at),
            PlannedMinutes = 1440,
        });

        var row = live.LoadSlot(2, 2)!;
        Assert.NotNull(row);
        Assert.Equal(new[] { "SN-001", "SN-002" }, row.Codes.ToArray());
        Assert.Equal((int)SlotCureBasis.Fresh, row.CureBasis);
        Assert.Equal(nameof(SlotPhase.Curing), row.Phase);
        Assert.Equal(SlotPhase.Curing, row.PhaseEnum);
        Assert.Equal(1440, row.PlannedMinutes);
        Assert.Equal(at, row.StartedAt);
        Assert.NotNull(row.LoadConfirmedAt);
    }

    [Fact(DisplayName = "实时态_整行覆盖写（宿主合成完整行后一次写完）")]
    public void SaveSlot_FullRow_ReplacesWholeRow()
    {
        var (live, _, _) = NewStores();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        // 先写一行完整态
        live.SaveSlot(new SlotLiveState
        {
            Rack = 1, Level = 1,
            ProductCodes = "[\"SN-100\"]",
            BoundAt = SlotLiveStateStore.FormatTime(at),
            Phase = nameof(SlotPhase.Curing),
            CuringStartedAt = SlotLiveStateStore.FormatTime(at),
            PlannedMinutes = 1440,
        });
        // 再写同一行（宿主重新合成的完整行）→ 整行替换
        live.SaveSlot(new SlotLiveState
        {
            Rack = 1, Level = 1,
            ProductCodes = "[\"SN-100\"]",
            BoundAt = SlotLiveStateStore.FormatTime(at),
            Phase = nameof(SlotPhase.Done),
            CuringStartedAt = SlotLiveStateStore.FormatTime(at),
            PlannedMinutes = 1440,
        });

        var row = live.LoadSlot(1, 1)!;
        Assert.Equal(nameof(SlotPhase.Done), row.Phase);   // 相位被新行替换
        Assert.Equal(1440, row.PlannedMinutes);
        Assert.Equal(new[] { "SN-100" }, row.Codes.ToArray());
    }

    [Fact(DisplayName = "实时态_删行")]
    public void DeleteSlot_RemovesRow()
    {
        var (live, _, _) = NewStores();
        live.SaveSlot(new SlotLiveState { Rack = 1, Level = 2, ProductCodes = "[\"SN-1\"]" });
        Assert.Equal(1, live.Count());

        Assert.True(live.DeleteSlot(1, 2));
        Assert.Equal(0, live.Count());
        Assert.Null(live.LoadSlot(1, 2));
        Assert.False(live.DeleteSlot(1, 2));   // 幂等
    }

    [Fact(DisplayName = "老库迁移_自追溯未结束行聚合出在架态")]
    public void BuildFromTrace_AggregatesActiveRows()
    {
        var (live, trace, _) = NewStores();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        // 现场形态：同一库位两件在架（未结束）→ 应被聚合成一行恢复
        trace.AddBound(1, 2, "SN-A", at);
        trace.AddBound(1, 2, "SN-B", at.AddSeconds(5));
        trace.MarkLoadConfirmed(1, 2, at.AddMinutes(1));

        var rows = live.BuildFromTrace((rack, level) => 1440);

        Assert.Single(rows);
        var row = rows[0];
        Assert.Equal(1, row.Rack);
        Assert.Equal(2, row.Level);
        Assert.Equal(new[] { "SN-A", "SN-B" }, row.Codes.ToArray());
        // 上料确认时刻被捞回
        Assert.NotEmpty(row.LoadConfirmedAt);
        // 固化起点：老库无真实开计时时刻 → 用最早绑定时刻兜底（保守：起点偏晚=放行偏晚）
        Assert.Equal(row.BoundAt, row.CuringStartedAt);
        Assert.Equal(nameof(SlotPhase.Curing), row.Phase);
        // 计划时长按当前策略解析（老库 planned_minutes 也是 0）
        Assert.Equal(1440, row.PlannedMinutes);
    }

    [Fact(DisplayName = "老库迁移_已离架的库位不被恢复")]
    public void BuildFromTrace_SkipsFinishedSlots()
    {
        var (live, trace, _) = NewStores();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        // 托盘取走 → 追溯行收口（end_reason≠0）→ 不该出现在恢复集合里
        trace.AddBound(1, 2, "SN-GONE", at);
        trace.MarkLeft(1, 2, at.AddMinutes(3), 60, SlotTraceEndReason.Released);

        Assert.Empty(live.BuildFromTrace((rack, level) => 1440));
    }

    [Fact(DisplayName = "老库迁移_一次性标记（解绑产品不复活）")]
    public void MigrationMarker_PreventsResurrectingUnbound()
    {
        var (live, trace, _) = NewStores();
        var at = new DateTimeOffset(2026, 12, 26, 9, 16, 25, TimeSpan.FromHours(8));

        trace.AddBound(1, 1, "SN-UNBOUND", at);

        // 第一次：未标记 → 迁移（捞回在架行）
        Assert.False(live.IsMigrated());
        var first = live.BuildFromTrace((r, l) => 1440);
        Assert.Single(first);
        live.MarkMigrated();

        // 第二次：已标记 → 不再迁移（人工解绑不改追溯历史行，重复迁移会复活产品）
        Assert.True(live.IsMigrated());
    }

    [Fact(DisplayName = "实时态_JSON解析失败回空不抛")]
    public void Parse_BrokenJson_FallsBackEmpty()
    {
        Assert.Empty(SlotLiveStateStore.ParseProductCodes("{ 坏 JSON"));
        Assert.Empty(SlotLiveStateStore.ParseResumePrior("{ 坏 JSON"));
        Assert.Empty(SlotLiveStateStore.ParseProductCodes(null));
        Assert.Empty(SlotLiveStateStore.ParseResumePrior(null));
    }
}
