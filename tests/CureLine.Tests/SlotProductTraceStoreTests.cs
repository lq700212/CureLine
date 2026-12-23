// =========================================================================
// SlotProductTraceStoreTests：固化追溯库（产品 SN 流水表 + 库位汇总视图）
//
// 干什么：锁住追溯库的四条口径——
//   ① 一件产品一行（同一库位多个产品=多行），绑定/确认/开计时/离架逐段盖章；
//   ② 中途取出只盖那一个 SN（同库位其余产品不受影响）；
//   ③ 统计卡口径（总数/正常/异常/在架/库位数）与筛选一致；
//   ④ 库位汇总视图（一个库位一行：件数/正常/异常/在架/累计固化时长）。
// 全部用临时库（TestScope 隔离），不碰现场 DataBase\CureLine.db3。
// =========================================================================

using CureLine.Core.Data;
using CureLine.Core.Infrastructure;
using CureLine.Tests.Mocks;

namespace CureLine.Tests;

public class SlotProductTraceStoreTests : IDisposable
{
    private readonly string _tmp;

    public SlotProductTraceStoreTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "CureTrace_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { }
    }

    /// <summary>建一个带 schema 的追溯库（临时文件）。</summary>
    private SlotProductTraceStore MakeStore()
    {
        var db = new SqliteHelper(Path.Combine(_tmp, "trace.db3"));
        db.EnsureDatabase();
        var store = new SlotProductTraceStore(db);
        store.EnsureSchema();
        return store;
    }

    /// <summary>构造测试时刻（**本地时区**——库里存的是本地时间字符串，
    /// 用本地时区构造才能让"绑定时刻=期望值"的断言与运行机器时区无关）。</summary>
    private static DateTimeOffset At(int hour = 8, int minute = 0) =>
        new DateTimeOffset(DateTime.Today.AddHours(hour).AddMinutes(minute));

    /// <summary>库里的时间字符串格式（与 Store.FormatTime 同款）。</summary>
    private static string Stamp(int hour, int minute) =>
        DateTime.Today.AddHours(hour).AddMinutes(minute).ToString("yyyy-MM-dd HH:mm:ss");

    // ---------- 续接固化（V0.0.99：前段时长 + 本轮 = 累计） ----------

    [Fact(DisplayName = "追溯库：未调 EnsureSchema 时首次 DB 操作自动补建表/视图（V0.0.126）")]
    public void Store_LazySchema_AutoCreatesOnFirstUse()
    {
        var db = new SqliteHelper(Path.Combine(_tmp, "lazy.db3"));
        var store = new SlotProductTraceStore(db);   // 刻意不调 EnsureSchema（启动后台建表路径）

        long id = store.AddBound(1, 1, "SN-LAZY", At());
        _ = id;
        Assert.Single(store.Query(new SlotTraceFilter(), 0, 10));
        Assert.Equal(0, store.LoadTakeOutIndex());
    }

    [Fact(DisplayName = "追溯库：续接件的累计固化时长=前段+本轮（达标口径）")]
    public void Store_ResumeProduct_AccumulatesPriorMinutes()
    {
        var store = MakeStore();

        // 续接件：前段已固化 480 分钟（8 小时），本轮计划 1440（24 小时）
        store.AddBound(1, 1, "SN-R", At(), priorMinutes: 480);
        store.MarkCuringStarted(1, 1, At(8, 1), 1440);
        store.MarkLeft(1, 1, At(8, 2), 960 * 60, SlotTraceEndReason.Released);

        var row = Assert.Single(store.Query(new SlotTraceFilter(), 0, 10));
        Assert.Equal(480, row.PriorCuredMinutes);
        // 实际固化 = 本轮 960 + 前段 480 = 1440 = 计划时长（累计达标）
        Assert.Equal(1440, row.CuredMinutes);
        Assert.Equal(1440, row.PlannedMinutes);
    }

    [Fact(DisplayName = "追溯库：全新件的累计=本轮（前段为 0）")]
    public void Store_FreshProduct_CuredEqualsCurrentRound()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-N", At());
        store.MarkLeft(1, 1, At(8, 2), 120 * 60, SlotTraceEndReason.Released);

        var row = Assert.Single(store.Query(new SlotTraceFilter(), 0, 10));
        Assert.Equal(0, row.PriorCuredMinutes);
        Assert.Equal(120, row.CuredMinutes);
    }

    [Fact(DisplayName = "追溯库：中途取出登记待放回台账（放回时弹窗问口径的基准）")]
    public void Store_TakenOut_RegistersTakeOutLedger()
    {
        var store = MakeStore();
        store.AddBound(2, 1, "SN-R", At());
        store.MarkCuringStarted(2, 1, At(8, 1), 1440);

        int total = store.MarkTakenOut(2, 1, "SN-R", At(8, 2), 480 * 60, alarmFlag: true,
            note: "报警确认取出（补扫）");

        Assert.Equal(480 * 60, total);        // 累计已固化秒（V0.0.117 秒口径）
        var info = store.TryGetTakeOut("SN-R");
        Assert.NotNull(info);
        Assert.Equal(2, info!.Rack);
        Assert.Equal(1, info.Level);
        Assert.Equal(480, info.CuredMinutes);
        Assert.Equal("B02", info.LocationCode);
        Assert.Single(store.GetTakeOutLedger());
    }

    [Fact(DisplayName = "追溯库：重新上料=出台账（不再算待放回件）")]
    public void Store_Rebound_RemovesFromTakeOutLedger()
    {
        var store = MakeStore();
        store.AddBound(2, 1, "SN-R", At());
        store.MarkTakenOut(2, 1, "SN-R", At(8, 2), 480 * 60);
        Assert.NotNull(store.TryGetTakeOut("SN-R"));

        // 放回新库位重新上料 → 待放回台账移除
        store.AddBound(3, 1, "SN-R", At(9, 0));
        Assert.Null(store.TryGetTakeOut("SN-R"));
        Assert.Empty(store.GetTakeOutLedger());
    }

    [Fact(DisplayName = "追溯库：重启后台账从库里装载（待放回件不丢）")]
    public void Store_LoadTakeOutIndex_RestoresLedger()
    {
        var store = MakeStore();
        store.AddBound(2, 1, "SN-R", At());
        store.MarkTakenOut(2, 1, "SN-R", At(8, 2), 480 * 60);
        store.AddBound(2, 2, "SN-N", At());
        store.MarkTakenOut(2, 2, "SN-N", At(8, 3), 60 * 60);

        // 模拟重启：新实例从同一个库装载台账
        var db = new SqliteHelper(Path.Combine(_tmp, "trace.db3"));
        var reopened = new SlotProductTraceStore(db);
        int n = reopened.LoadTakeOutIndex();

        Assert.Equal(2, n);
        Assert.Equal(480, reopened.TryGetTakeOut("SN-R")!.CuredMinutes);
        Assert.Equal(60, reopened.TryGetTakeOut("SN-N")!.CuredMinutes);
    }

    [Fact(DisplayName = "追溯库：人工解除待放回=出台账+重启不再入账+历史行保留")]
    public void Store_DismissTakeOut_RemovesLedgerButKeepsHistory()
    {
        var store = MakeStore();
        store.AddBound(2, 1, "SN-R", At());
        store.MarkCuringStarted(2, 1, At(8, 1), 1440);
        store.MarkTakenOut(2, 1, "SN-R", At(8, 2), 480 * 60);
        Assert.NotNull(store.TryGetTakeOut("SN-R"));

        // 管理员解除待放回：内存台账移除 + 库内盖 takeout_dismissed=1
        Assert.True(store.DismissTakeOut("SN-R"));
        Assert.Null(store.TryGetTakeOut("SN-R"));
        Assert.Empty(store.GetTakeOutLedger());
        Assert.False(store.DismissTakeOut("SN-R"));         // 重复解除：无记录 → false

        // 历史追溯行原样保留（不删事实），报表仍能查到"中途取出"
        var row = Assert.Single(store.Query(new SlotTraceFilter(), 0, 10));
        Assert.Equal(SlotTraceEndReason.TakenOut, row.EndReason);
        Assert.Equal(480, row.CuredMinutes);

        // 模拟重启：不再把它装回待放回台账
        var reopened = new SlotProductTraceStore(new SqliteHelper(Path.Combine(_tmp, "trace.db3")));
        Assert.Equal(0, reopened.LoadTakeOutIndex());
        Assert.Null(reopened.TryGetTakeOut("SN-R"));

        // 解除后重新上料再被中途取出 → 新记录未解除，会重新入账（生命周期不受影响）
        reopened.AddBound(3, 1, "SN-R", At(9, 0));
        reopened.MarkTakenOut(3, 1, "SN-R", At(9, 5), 60 * 60);
        Assert.NotNull(reopened.TryGetTakeOut("SN-R"));
        var reopened2 = new SlotProductTraceStore(new SqliteHelper(Path.Combine(_tmp, "trace.db3")));
        Assert.Equal(1, reopened2.LoadTakeOutIndex());
        Assert.Equal(3, reopened2.TryGetTakeOut("SN-R")!.Rack);
    }

    [Fact(DisplayName = "追溯库：老库升级自动补 takeout_dismissed 列（可正常解除）")]
    public void Store_LegacySchema_AddsTakeoutDismissedColumn()
    {
        // 模拟 V0.0.117~V0.0.124 老库：有 cured_seconds、缺 takeout_dismissed
        var db = new SqliteHelper(Path.Combine(_tmp, "legacy_dismiss.db3"));
        db.EnsureDatabase();
        db.ExecuteNonQuery(
            "CREATE TABLE slot_product_trace (" +
            "id INTEGER PRIMARY KEY AUTOINCREMENT, rack INTEGER NOT NULL, level INTEGER NOT NULL, " +
            "location_code TEXT NOT NULL, product_sn TEXT NOT NULL, bound_at TEXT NOT NULL, " +
            "load_confirmed_at TEXT, curing_started_at TEXT, planned_minutes INTEGER NOT NULL DEFAULT 0, " +
            "left_at TEXT, cured_minutes INTEGER NOT NULL DEFAULT -1, cured_seconds INTEGER NOT NULL DEFAULT -1, " +
            "end_reason INTEGER NOT NULL DEFAULT 0, alarm_flag INTEGER NOT NULL DEFAULT 0, " +
            "operator_note TEXT NOT NULL DEFAULT '', prior_cured_minutes INTEGER NOT NULL DEFAULT 0)", null);
        db.ExecuteNonQuery(
            "INSERT INTO slot_product_trace " +
            "(rack, level, location_code, product_sn, bound_at, curing_started_at, planned_minutes, " +
            " left_at, cured_minutes, cured_seconds, end_reason, alarm_flag) VALUES " +
            "(2, 1, 'B02', 'SN-OLD', '2026-11-10 08:00:00', '2026-11-10 08:01:00', 1440, " +
            " '2026-11-10 08:02:00', 480, 28800, 2, 1)", null);

        var store = new SlotProductTraceStore(db);
        store.EnsureSchema();                    // 老库升级：ALTER 补列（缺省 0）
        Assert.Equal(1, store.LoadTakeOutIndex());        // 未解除 → 照常入账
        Assert.True(store.DismissTakeOut("SN-OLD"));     // 补列后能正常解除
        Assert.Equal(0, store.LoadTakeOutIndex());
        Assert.Null(store.TryGetTakeOut("SN-OLD"));
    }

    [Fact(DisplayName = "追溯库：一件产品一行（同库位多产品=多行）+ 逐段盖章")]
    public void Store_BoundAndStamped_PerProductRows()
    {
        var store = MakeStore();

        store.AddBound(1, 1, "SN-1", At());
        store.AddBound(1, 1, "SN-2", At(8, 1));
        store.MarkLoadConfirmed(1, 1, At(8, 5));
        store.MarkCuringStarted(1, 1, At(8, 6), 120);

        var rows = store.Query(new SlotTraceFilter(), 0, 50);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.Equal("A01", r.LocationCode);
            Assert.False(string.IsNullOrEmpty(r.LoadConfirmedAt));
            Assert.False(string.IsNullOrEmpty(r.CuringStartedAt));
            Assert.Equal(120, r.PlannedMinutes);
            Assert.Equal(SlotTraceEndReason.None, r.EndReason);
        });
        Assert.Equal(new[] { "SN-2", "SN-1" }, rows.Select(r => r.ProductSn).ToArray());  // 倒序
    }

    [Fact(DisplayName = "追溯库：离架盖实际固化时长与结束原因（正常放行）")]
    public void Store_MarkLeft_Released()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At());
        store.MarkCuringStarted(1, 1, At(8, 0), 120);
        store.MarkLeft(1, 1, At(10, 0), 120 * 60, SlotTraceEndReason.Released);

        var row = store.Query(new SlotTraceFilter(), 0, 10).Single();
        Assert.Equal(120, row.CuredMinutes);
        Assert.Equal(SlotTraceEndReason.Released, row.EndReason);
        Assert.False(string.IsNullOrEmpty(row.LeftAt));
    }

    [Fact(DisplayName = "追溯库：中途取出只盖那一个 SN（同库位其余不受影响）")]
    public void Store_TakenOut_OnlyThatSn()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At());
        store.AddBound(1, 1, "SN-2", At());
        store.MarkCuringStarted(1, 1, At(8, 0), 120);
        store.MarkTakenOut(1, 1, "SN-1", At(8, 30), 30 * 60);

        var rows = store.Query(new SlotTraceFilter(), 0, 10);
        var taken = rows.Single(r => r.ProductSn == "SN-1");
        var other = rows.Single(r => r.ProductSn == "SN-2");
        Assert.Equal(SlotTraceEndReason.TakenOut, taken.EndReason);
        Assert.Equal(30, taken.CuredMinutes);
        Assert.True(taken.AlarmFlag);
        Assert.Equal(SlotTraceEndReason.None, other.EndReason);   // 另一个继续固化
        Assert.Equal(-1, other.CuredMinutes);
    }

    [Fact(DisplayName = "追溯库：统计卡口径（总数/正常/异常/在架/库位数）")]
    public void Store_Stats_CountsMatchFilter()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(1, 1, "SN-2", At(8, 1));
        store.AddBound(2, 1, "SN-3", At(8, 2));
        store.MarkCuringStarted(1, 1, At(8, 0), 120);

        // 1-1：SN-1 中途取出（异常），SN-2 随后正常放行（库位级盖章只盖未结束件）
        store.MarkTakenOut(1, 1, "SN-1", At(8, 30), 30 * 60);
        store.MarkLeft(1, 1, At(9, 0), 60 * 60, SlotTraceEndReason.Released);
        // 2-1：SN-3 仍在架（未结束）

        var stats = store.Stats(new SlotTraceFilter());
        Assert.Equal(3, stats.Total);
        Assert.Equal(1, stats.Finished);
        Assert.Equal(1, stats.Abnormal);
        Assert.Equal(1, stats.Active);
        Assert.Equal(2, stats.SlotCount);
    }

    [Fact(DisplayName = "追溯库：筛选（库位码/SN/结束原因/时间范围）")]
    public void Store_Filter_NarrowsResults()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-A", At(8, 0));
        store.AddBound(2, 1, "SN-B", At(9, 0));
        store.MarkLeft(1, 1, At(10, 0), 120 * 60, SlotTraceEndReason.Released);

        Assert.Equal(1, store.Count(new SlotTraceFilter { LocationCode = "A01" }));
        Assert.Equal(1, store.Count(new SlotTraceFilter { ProductSn = "SN-B" }));
        Assert.Equal(1, store.Count(new SlotTraceFilter { EndReason = SlotTraceEndReason.Released }));
        Assert.Equal(0, store.Count(new SlotTraceFilter { EndReason = SlotTraceEndReason.TakenOut }));
        Assert.Equal(1, store.Count(new SlotTraceFilter { From = Stamp(8, 30) }));  // 只剩 9:00 那条
        Assert.Equal(1, store.Count(new SlotTraceFilter { To = Stamp(8, 30) }));    // 只剩 8:00 那条
    }

    [Fact(DisplayName = "追溯库：库位汇总视图（一个库位一行，件数/正常/异常/在架）")]
    public void Store_SummaryView_GroupsBySlot()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(1, 1, "SN-2", At(8, 1));
        store.AddBound(2, 1, "SN-3", At(8, 2));
        store.MarkTakenOut(1, 1, "SN-1", At(8, 30), 20 * 60);
        store.MarkLeft(1, 1, At(9, 0), 60 * 60, SlotTraceEndReason.Released);
        store.MarkLeft(2, 1, At(9, 2), 90 * 60, SlotTraceEndReason.Released);

        var rows = store.QuerySummary(new SlotTraceFilter(), 0, 50);
        Assert.Equal(2, rows.Count);
        var a01 = rows.Single(r => r.LocationCode == "A01");
        Assert.Equal(2, a01.ProductCount);
        Assert.Equal(1, a01.FinishedCount);
        Assert.Equal(1, a01.AbnormalCount);
        Assert.Equal(0, a01.ActiveCount);
        Assert.Equal(80, a01.CuredMinutes);   // 20 + 60
        var b02 = rows.Single(r => r.LocationCode == "B02");   // 架2层1 → B02
        Assert.Equal(1, b02.ProductCount);
        Assert.Equal(1, b02.FinishedCount);
        Assert.Equal(0, b02.AbnormalCount);
    }

    [Fact(DisplayName = "追溯库：汇总时间筛选按最近一次绑定（老库位晚绑也能筛到）")]
    public void Store_SummaryView_TimeFilter_UsesLastBoundAt()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-OLD", At(8, 0));    // 首绑 8:00
        store.AddBound(1, 1, "SN-NEW", At(20, 0));   // 最近绑定 20:00（同库位）

        // 时间范围 10:00 之后：按"最近一次绑定"口径 → 该库位在范围内；
        // （旧口径按首次绑定筛会把它漏掉——明细里 20:00 那条明明存在，两表对不上）
        Assert.Equal(1, store.CountSummary(new SlotTraceFilter { From = Stamp(10, 0) }));
        Assert.Equal(0, store.CountSummary(new SlotTraceFilter { To = Stamp(9, 0) }));
    }

    [Fact(DisplayName = "追溯库：经历报警标记（现场回查用）")]
    public void Store_MarkAlarm_SetsFlag()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At());
        store.MarkAlarm(1, 1);
        Assert.True(store.Query(new SlotTraceFilter(), 0, 10).Single().AlarmFlag);
    }

    [Fact(DisplayName = "追溯库：重复建表幂等（启动每次都调）")]
    public void Store_EnsureSchema_IsIdempotent()
    {
        var store = MakeStore();
        store.EnsureSchema();
        store.EnsureSchema();
        store.AddBound(1, 1, "SN-1", At());
        Assert.Equal(1, store.Count(new SlotTraceFilter()));
    }

    // ---------- 查询筛选加固（V0.0.116：SN 模糊包含 + 通配符字面量 + 汇总同源） ----------

    [Fact(DisplayName = "追溯库：SN 模糊包含（前缀/中缀/后缀都命中，ASCII 不区分大小写）")]
    public void Store_Filter_SnFuzzy_Contains()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-ALPHA-001", At(8, 0));
        store.AddBound(1, 2, "XX-Beta-002", At(8, 1));
        store.AddBound(1, 3, "GAMMA-999", At(8, 2));

        // 前缀
        Assert.Equal("SN-ALPHA-001",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = "SN-AL" }, 0, 50)).ProductSn);
        // 中缀 + 小写（SQLite LIKE 对 ASCII 不区分大小写）
        Assert.Equal("XX-Beta-002",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = "beta" }, 0, 50)).ProductSn);
        // 后缀
        Assert.Equal("GAMMA-999",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = "999" }, 0, 50)).ProductSn);
        // Count 与 Query 同口径
        Assert.Equal(1, store.Count(new SlotTraceFilter { ProductSn = "beta" }));
        // 无命中
        Assert.Empty(store.Query(new SlotTraceFilter { ProductSn = "NOPE" }, 0, 50));
        Assert.Equal(0, store.Count(new SlotTraceFilter { ProductSn = "NOPE" }));
    }

    [Fact(DisplayName = @"追溯库：SN 里的 %/_/\ 按字面量匹配，不当通配符")]
    public void Store_Filter_SnWildcards_AreLiterals()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN_1", At(8, 0));
        store.AddBound(1, 2, "SN-1", At(8, 1));
        store.AddBound(1, 3, "SN%X", At(8, 2));
        store.AddBound(1, 4, @"SN\1", At(8, 3));

        // _ 是字面量：只命中 SN_1，不会把 SN-1 当"任意一字符"带出来
        Assert.Equal("SN_1",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = "SN_1" }, 0, 50)).ProductSn);
        Assert.Equal(1, store.Count(new SlotTraceFilter { ProductSn = "SN_1" }));

        // % 是字面量：只命中 SN%X
        Assert.Equal("SN%X",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = "SN%X" }, 0, 50)).ProductSn);
        // 只输入 % 不能命中全表，只命中真正含 % 的那一件
        Assert.Equal("SN%X",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = "%" }, 0, 50)).ProductSn);

        // 反斜杠本身也按字面量（转义符顺序正确：先转 \ 再转 %/_）
        Assert.Equal(@"SN\1",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = @"SN\1" }, 0, 50)).ProductSn);
        Assert.Equal(@"SN\1",
            Assert.Single(store.Query(new SlotTraceFilter { ProductSn = @"\" }, 0, 50)).ProductSn);
    }

    [Fact(DisplayName = "追溯库：库位码筛选里的 %/_ 按字面量（前缀模糊但不吃通配符）")]
    public void Store_Filter_LocationWildcards_AreLiterals()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));   // A01
        store.AddBound(2, 1, "SN-2", At(8, 1));   // B02

        // 正常前缀：A0 命中 A01
        Assert.Equal(1, store.Count(new SlotTraceFilter { LocationCode = "A0" }));
        // 下划线按字面量：A_1 不匹配 A01
        Assert.Equal(0, store.Count(new SlotTraceFilter { LocationCode = "A_1" }));
        Assert.Equal(0, store.CountSummary(new SlotTraceFilter { LocationCode = "A_1" }));
        // % 按字面量：A% 与单独的 % 都不能把库位带出来
        Assert.Equal(0, store.Count(new SlotTraceFilter { LocationCode = "A%" }));
        Assert.Equal(0, store.Count(new SlotTraceFilter { LocationCode = "%" }));
        Assert.Equal(0, store.CountSummary(new SlotTraceFilter { LocationCode = "%" }));
    }

    [Fact(DisplayName = "追溯库：汇总按 SN 筛库位（多件库位只命中一件，行数字仍是该库位全量）")]
    public void Store_SummaryView_SnFilter_KeepsWholeSlotNumbers()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-A", At(8, 0));
        store.AddBound(1, 1, "SN-B", At(8, 1));
        store.AddBound(2, 1, "SN-C", At(8, 2));
        store.MarkLeft(1, 1, At(9, 0), 60 * 60, SlotTraceEndReason.Released);
        store.MarkLeft(2, 1, At(9, 2), 90 * 60, SlotTraceEndReason.Released);

        // 按 SN 片段筛：只出 A01 一行；汇总数字仍是 A01 全量 2 件（不是只算命中的 1 件）
        var a01 = Assert.Single(store.QuerySummary(new SlotTraceFilter { ProductSn = "SN-A" }, 0, 50));
        Assert.Equal("A01", a01.LocationCode);
        Assert.Equal(2, a01.ProductCount);
        Assert.Equal(1, store.CountSummary(new SlotTraceFilter { ProductSn = "SN-A" }));
        Assert.Equal(0, store.CountSummary(new SlotTraceFilter { ProductSn = "NOPE" }));

        // 通配符同样按字面量：SN_ 不命中 SN-A/SN-B/SN-C，单独的 % 也不命中任何库位
        Assert.Equal(0, store.CountSummary(new SlotTraceFilter { ProductSn = "SN_" }));
        Assert.Equal(0, store.CountSummary(new SlotTraceFilter { ProductSn = "%" }));
    }

    [Fact(DisplayName = "追溯库：汇总按结束原因筛库位（存在该原因的件即命中）")]
    public void Store_SummaryView_EndReasonFilter()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(1, 1, "SN-2", At(8, 1));
        store.AddBound(2, 1, "SN-3", At(8, 2));
        store.MarkTakenOut(1, 1, "SN-1", At(8, 30), 20 * 60);
        store.MarkLeft(1, 1, At(9, 0), 60 * 60, SlotTraceEndReason.Released);
        store.MarkLeft(2, 1, At(9, 2), 90 * 60, SlotTraceEndReason.Released);

        // 中途取出只在 A01：汇总只出 A01，行数字仍全量（2 件、正常 1、异常 1）
        var taken = Assert.Single(store.QuerySummary(
            new SlotTraceFilter { EndReason = SlotTraceEndReason.TakenOut }, 0, 50));
        Assert.Equal("A01", taken.LocationCode);
        Assert.Equal(2, taken.ProductCount);
        Assert.Equal(1, taken.AbnormalCount);
        // 正常放行两库位都有
        Assert.Equal(2, store.CountSummary(new SlotTraceFilter { EndReason = SlotTraceEndReason.Released }));
    }

    [Fact(DisplayName = "追溯库：汇总 SN + 结束原因要求同一件同时满足（不能各命中一件拼出来）")]
    public void Store_SummaryView_SnAndReason_SameProduct()
    {
        var store = MakeStore();
        // 同库位两件：SN-RELEASE 正常放行，SN-TAKEN 中途取出
        store.AddBound(1, 1, "SN-RELEASE", At(8, 0));
        store.AddBound(1, 1, "SN-TAKEN", At(8, 1));
        store.MarkTakenOut(1, 1, "SN-TAKEN", At(8, 30), 20 * 60);
        store.MarkLeft(1, 1, At(9, 0), 60 * 60, SlotTraceEndReason.Released);

        // 明细口径：SN-RELEASE 且 中途取出 = 0 条（同一件不满足）
        Assert.Equal(0, store.Count(new SlotTraceFilter
        {
            ProductSn = "SN-RELEASE", EndReason = SlotTraceEndReason.TakenOut,
        }));
        // 汇总必须同口径：拆成两个独立 EXISTS 会误命中 A01
        Assert.Equal(0, store.CountSummary(new SlotTraceFilter
        {
            ProductSn = "SN-RELEASE", EndReason = SlotTraceEndReason.TakenOut,
        }));
        Assert.Empty(store.QuerySummary(new SlotTraceFilter
        {
            ProductSn = "SN-RELEASE", EndReason = SlotTraceEndReason.TakenOut,
        }, 0, 50));

        // 同一件同时满足才命中
        Assert.Equal(1, store.CountSummary(new SlotTraceFilter
        {
            ProductSn = "SN-TAKEN", EndReason = SlotTraceEndReason.TakenOut,
        }));
    }

    // ---------- 秒级固化时长（V0.0.117：中途取出记录取出前已固化时长） ----------

    [Fact(DisplayName = "追溯库：中途取出按秒记录取出前时长（25 秒不再被分钟取整成 0）")]
    public void Store_TakenOut_RecordsSeconds_ShowsPreTakeOutDuration()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-25S", At());
        store.MarkCuringStarted(1, 1, At(8, 0), 1440);
        store.MarkLeft(1, 1, At(8, 0), 25, SlotTraceEndReason.TakenOut);

        var row = Assert.Single(store.Query(new SlotTraceFilter(), 0, 10));
        Assert.Equal(25, row.CuredSeconds);
        Assert.Equal(0, row.CuredMinutes);        // 分钟列按整分钟换算，仍是 0
        Assert.Equal("25秒", row.CuredText);      // 报表列看取出前真实固化时长
    }

    [Fact(DisplayName = "追溯库：续接件累计秒=前段分钟×60+本轮秒")]
    public void Store_Resume_AccumulatesSeconds()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-R", At(), priorMinutes: 480);
        store.MarkCuringStarted(1, 1, At(8, 0), 1440);
        store.MarkLeft(1, 1, At(8, 1), 25, SlotTraceEndReason.TakenOut);

        var row = Assert.Single(store.Query(new SlotTraceFilter(), 0, 10));
        Assert.Equal(480 * 60 + 25, row.CuredSeconds);
        Assert.Equal(480, row.CuredMinutes);
        Assert.Equal("8小时", row.CuredText);      // 满 1 分钟按分钟口径显示（零分省略）
    }

    [Fact(DisplayName = "追溯库：MarkTakenOut 返回累计秒、台账续接基准按分钟向下取整")]
    public void Store_TakenOut_ReturnsSeconds_LedgerMinutesFloor()
    {
        var store = MakeStore();
        store.AddBound(2, 1, "SN-S", At());
        store.MarkCuringStarted(2, 1, At(8, 0), 1440);

        int total = store.MarkTakenOut(2, 1, "SN-S", At(8, 0), 25);

        Assert.Equal(25, total);                   // 返回值=累计秒
        var info = store.TryGetTakeOut("SN-S")!;
        Assert.Equal(0, info.CuredMinutes);        // 不足 1 分钟：续接基准 0（本轮多固化，宁多勿少）
        Assert.Equal(25, store.Query(new SlotTraceFilter(), 0, 10).Single().CuredSeconds);
    }

    [Fact(DisplayName = "追溯库：老库升级自动补 cured_seconds 列并回填中途取出的真实秒数")]
    public void Store_LegacySchema_BackfillsCuredSeconds()
    {
        // 模拟 V0.0.116 老库（无 cured_seconds 列）+ 现场两条"中途取出 0 分钟"样本
        var db = new SqliteHelper(Path.Combine(_tmp, "legacy.db3"));
        db.EnsureDatabase();
        db.ExecuteNonQuery(
            "CREATE TABLE slot_product_trace (" +
            "id INTEGER PRIMARY KEY AUTOINCREMENT, rack INTEGER NOT NULL, level INTEGER NOT NULL, " +
            "location_code TEXT NOT NULL, product_sn TEXT NOT NULL, bound_at TEXT NOT NULL, " +
            "load_confirmed_at TEXT, curing_started_at TEXT, planned_minutes INTEGER NOT NULL DEFAULT 0, " +
            "left_at TEXT, cured_minutes INTEGER NOT NULL DEFAULT -1, end_reason INTEGER NOT NULL DEFAULT 0, " +
            "alarm_flag INTEGER NOT NULL DEFAULT 0, operator_note TEXT NOT NULL DEFAULT '', " +
            "prior_cured_minutes INTEGER NOT NULL DEFAULT 0)", null);
        db.ExecuteNonQuery(
            "INSERT INTO slot_product_trace " +
            "(rack, level, location_code, product_sn, bound_at, curing_started_at, planned_minutes, " +
            " left_at, cured_minutes, end_reason, alarm_flag) VALUES " +
            "(1, 1, 'A01', 'SN-25S', '2026-11-10 23:29:30', '2026-11-10 23:29:36', 1440, " +
            " '2026-11-10 23:30:01', 0, 2, 1), " +
            "(1, 2, 'A02', 'SN-1S', '2026-12-22 11:44:53', '2026-12-22 11:55:47', 1440, " +
            " '2026-12-22 11:55:48', 0, 2, 1)", null);

        var store = new SlotProductTraceStore(db);
        store.EnsureSchema();   // 老库升级：ALTER 补列 + 回填 + 重建视图

        var rows = store.Query(new SlotTraceFilter(), 0, 10);
        var row25 = rows.Single(r => r.ProductSn == "SN-25S");
        var row1 = rows.Single(r => r.ProductSn == "SN-1S");
        Assert.Equal(25, row25.CuredSeconds);
        Assert.Equal("25秒", row25.CuredText);
        Assert.Equal(1, row1.CuredSeconds);
        Assert.Equal("1秒", row1.CuredText);

        // 汇总视图同步带出秒（A01=25 秒、A02=1 秒，不再都是 0 分）
        var summaries = store.QuerySummary(new SlotTraceFilter(), 0, 10);
        Assert.Equal(2, summaries.Count);
        var a01 = summaries.Single(s => s.LocationCode == "A01");
        var a02 = summaries.Single(s => s.LocationCode == "A02");
        Assert.Equal(25, a01.CuredSeconds);
        Assert.Equal("25秒", a01.CuredText);
        Assert.Equal(1, a02.CuredSeconds);
        Assert.Equal("1秒", a02.CuredText);
    }

    [Fact(DisplayName = "追溯时长文本：不足 1 分钟显示秒、满 1 分钟按分钟向下取整且零分省略")]
    public void DurationText_FormatsAllRanges()
    {
        Assert.Equal("—", SlotTraceDuration.Format(-1));
        Assert.Equal("0秒", SlotTraceDuration.Format(0));
        Assert.Equal("25秒", SlotTraceDuration.Format(25));
        Assert.Equal("59秒", SlotTraceDuration.Format(59));
        Assert.Equal("1分", SlotTraceDuration.Format(60));
        Assert.Equal("18分", SlotTraceDuration.Format(18 * 60 + 30));     // 满 1 分钟收起秒数
        Assert.Equal("1小时", SlotTraceDuration.Format(3600));
        Assert.Equal("8小时30分", SlotTraceDuration.Format(8 * 3600 + 30 * 60));
        Assert.Equal("8小时", SlotTraceDuration.Format(8 * 3600 + 25));   // 零分省略、秒不计
        Assert.Equal("1小时1分", SlotTraceDuration.Format(3661));
    }
}
