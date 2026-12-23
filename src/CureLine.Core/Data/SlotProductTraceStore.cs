// =========================================================================
// SlotProductTraceStore：固化追溯库（库位 ↔ 产品 SN ↔ 固化时长）
//
// 干什么：把"哪个库位放了哪些产品、固化了多久、为什么结束"落成可查询的本地
//   库，供客户追溯与质量核查。两张件：
//   ① 表 slot_product_trace —— **一个产品 SN 一行**（流水）。同一库位放了
//      几个产品就有几行，各行独立记录绑定时刻/上料确认时刻/开计时时刻/
//      离架时刻/实际固化时长/结束原因。这样"某个 SN 固化不足"能逐件查出来。
//   ② 视图 slot_trace_summary —— **一个库位一行**（汇总）。给现场看"这个
//      库位一共放过几个产品、几个正常完成、几个异常终止"用。
//   与绑定簿（config/slotbindings.json）的关系：绑定簿是**在架实时态**
//   （托盘一走就清），本库是**历史流水**（永不删除）——两者互补，不是替代。
//
// 为什么不用 JSON 落盘：客户要求"记录能追溯"，现场要按时间/库位/SN 检索，
//   要统计（几个完成几个异常），JSON 每次全量重写且无法按条件查——SQLite
//   天生干这个，且本项目已有 SqliteHelper 唯一出入口（不引第二个 DB 依赖）。
//
// 时长口径（V0.0.117，用户现场反馈）：
//   "中途取出了产品，追溯里实际固化显示 0（像没记录）"——根因是表里只有整数分钟列
//   （cured_minutes = 秒 / 60 向下取整，取出前只固化几秒~几十秒就记成 0 分钟）。
//   现在以**秒**为事实源：`cured_seconds` 列记本轮秒 + 前段分钟*60（累计口径），
//   `cured_minutes` 由同一式子整除换算（保持续接基准/汇总的分钟口径不变）；
//   报表实际固化列走 `CuredText`（不足 1 分钟显示秒、满 1 分钟按分钟显示，未开计时="—"）；老库升级时
//   EnsureSchema 自动 ALTER 补列并按"开计时→离架"时刻差回填历史"中途取出"行的秒数。
//
// 线程纪律（铁律 2）：**所有写库调用方必须放后台线程**（扫码事件、过账
//   挂点都在 UI 线程/状态机锁内触发，绝不能同步写库）。本类内部对写操作
//   加锁串行化——SQLite 写锁是文件级的，短连接 + 串行写是最省心的并发策略
//   （与 SqliteHelper 头注释同款口径）。读不锁（短连接 + 30s 命令超时）。
//
// 怎么改：新增追溯维度（如批次号/工单号）= 加列 + EnsureSchema 里补
//   ALTER TABLE（SQLite 不支持 IF NOT EXISTS 的加列，需先查 pragma 决定），
//   两处一致；新结束原因 = SlotTraceEndReason 加值 + 中文映射表补一条。
//
// 编码口径：库位显示一律走 SlotLocationCode.EncodeInRack（双架各一套
//   A01~J12，与主窗卡片标题、扫码绑定同源，禁止另拼字符串）。
// =========================================================================

using CureLine.Core.Curing;
using CureLine.Core.Infrastructure;

namespace CureLine.Core.Data;

/// <summary>
/// 追溯记录的结束原因（产品从库位上"消失"的原因）。
/// 现场质量追溯最关心的就是"它为什么没固化够"——所以原因必须逐件落库，
/// 不能只在日志里留一行（日志会被清、会被刷屏）。
/// </summary>
public enum SlotTraceEndReason
{
    /// <summary>未结束（产品仍在架上，或记录刚建还没到结束点）。</summary>
    None = 0,

    /// <summary>正常放行：固化到点，产品可取。</summary>
    Released = 1,

    /// <summary>中途取出：固化未到点就被拿出（光栅报警确认后补扫 SN 落这条）。</summary>
    TakenOut = 2,

    /// <summary>报警终止：操作员确认后选择"终止计时"，整个库位产品停表。</summary>
    AlarmStopped = 3,

    /// <summary>误报解除：光栅被挡但确认无人取件，纯误触。</summary>
    AlarmFalse = 4,

    /// <summary>人工终止：其他人工干预结束（非报警场景）。</summary>
    ManualStop = 5,
}

/// <summary>结束原因的中文文案（报表列、弹窗、日志三处同源）。</summary>
public static class SlotTraceEndReasonText
{
    /// <summary>枚举 → 中文（None 返回空串——在架件不显示结束原因）。</summary>
    public static string ToText(SlotTraceEndReason reason) => reason switch
    {
        SlotTraceEndReason.Released => "正常放行",
        SlotTraceEndReason.TakenOut => "中途取出",
        SlotTraceEndReason.AlarmStopped => "报警终止",
        SlotTraceEndReason.AlarmFalse => "误报解除",
        SlotTraceEndReason.ManualStop => "人工终止",
        _ => "",
    };

    /// <summary>中文 → 枚举（供报表筛选下拉反查；认不出返回 None）。</summary>
    public static SlotTraceEndReason FromText(string? text) => text switch
    {
        "正常放行" => SlotTraceEndReason.Released,
        "中途取出" => SlotTraceEndReason.TakenOut,
        "报警终止" => SlotTraceEndReason.AlarmStopped,
        "误报解除" => SlotTraceEndReason.AlarmFalse,
        "人工终止" => SlotTraceEndReason.ManualStop,
        _ => SlotTraceEndReason.None,
    };
}

/// <summary>追溯流水的一行（产品 SN 维度）。</summary>
public sealed class SlotTraceRow
{
    /// <summary>自增主键。</summary>
    public long Id { get; set; }

    /// <summary>全局架号（点表口径 1~N）。</summary>
    public int Rack { get; set; }

    /// <summary>层号（1~3）。</summary>
    public int Level { get; set; }

    /// <summary>库位显示码（A01~J12，客户标签口径）。</summary>
    public string LocationCode { get; set; } = "";

    /// <summary>产品 SN（二维码原文）。</summary>
    public string ProductSn { get; set; } = "";

    /// <summary>扫码绑定时刻。</summary>
    public string BoundAt { get; set; } = "";

    /// <summary>上料确认时刻（二次扫同库位码=上料结束）；空=尚未确认。</summary>
    public string LoadConfirmedAt { get; set; } = "";

    /// <summary>开计时时刻；空=未开计时。</summary>
    public string CuringStartedAt { get; set; } = "";

    /// <summary>计划固化时长（分钟）；0=未知。</summary>
    public int PlannedMinutes { get; set; }

    /// <summary>离架时刻；空=仍在架。</summary>
    public string LeftAt { get; set; } = "";

    /// <summary>实际固化时长（分钟，累计=本轮分钟+前段；向下取整）；-1=未开过计时。</summary>
    public int CuredMinutes { get; set; } = -1;

    /// <summary>
    /// 实际固化时长（**秒**，V0.0.117 起的事实源）：本轮从开计时到离架/取出的
    /// 秒数 + 前段已固化分钟 × 60（续接件累计口径）。-1=未开过计时。
    ///
    /// 为什么要秒：现场中途取出往往只固化了几十秒，旧版只存分钟（秒/60 向下取整）
    /// 记成 0 分钟，客户看报表"实际固化=0"以为没有记录取出前的时间。
    /// </summary>
    public int CuredSeconds { get; set; } = -1;

    /// <summary>实际固化时长的报表展示文本（"25秒"/"18分"/"8小时"；未开计时="—"）。</summary>
    public string CuredText => SlotTraceDuration.Format(CuredSeconds);

    /// <summary>结束原因（枚举）。</summary>
    public SlotTraceEndReason EndReason { get; set; } = SlotTraceEndReason.None;

    /// <summary>
    /// 是否经历过光栅报警（1=是）。
    /// </summary>
    public bool AlarmFlag { get; set; }

    /// <summary>
    /// 该产品"进入本轮前"已累计固化的分钟（V0.0.99 续接固化）。
    ///
    /// 干什么：中途取出再加工的产品放回时选【接着之前固化继续】——它之前
    ///   已固化过 N 分钟，本轮只需再固化（计划 − N）即累计达标。这 N 落在
    ///   本列，追溯库盖章时"实际固化(分)"= 本轮时长 + N = **累计**时长，
    ///   正好等于计划时长（达标口径）。
    /// 口径：全新件 = 0；选【完全重新开始固化】的放回件也 = 0（前段作废）。
    /// </summary>
    public int PriorCuredMinutes { get; set; }

    /// <summary>操作员备注（如"中途取出2件"）。</summary>
    public string OperatorNote { get; set; } = "";
}

/// <summary>库位汇总的一行（视图口径：一个库位一条）。</summary>
public sealed class SlotTraceSummaryRow
{
    /// <summary>全局架号。</summary>
    public int Rack { get; set; }

    /// <summary>层号。</summary>
    public int Level { get; set; }

    /// <summary>库位显示码。</summary>
    public string LocationCode { get; set; } = "";

    /// <summary>该库位累计放过多少件产品。</summary>
    public int ProductCount { get; set; }

    /// <summary>正常放行件数。</summary>
    public int FinishedCount { get; set; }

    /// <summary>异常终止件数（中途取出/报警终止/误报解除/人工终止）。</summary>
    public int AbnormalCount { get; set; }

    /// <summary>仍在架件数（没有结束原因）。</summary>
    public int ActiveCount { get; set; }

    /// <summary>首次绑定时刻。</summary>
    public string FirstBoundAt { get; set; } = "";

    /// <summary>最近一次离架时刻。</summary>
    public string LastLeftAt { get; set; } = "";

    /// <summary>累计固化时长（分钟，各件 cured_minutes 正数求和；保留分钟口径）。</summary>
    public int CuredMinutes { get; set; }

    /// <summary>累计固化时长（秒，各件 cured_seconds 正数求和；V0.0.117 起汇总展示用它）。</summary>
    public int CuredSeconds { get; set; }

    /// <summary>累计固化时长的报表展示文本（"25秒"/"18分"/"8小时"）。</summary>
    public string CuredText => SlotTraceDuration.Format(CuredSeconds);
}

/// <summary>
/// 追溯时长展示文本（纯函数，报表明细/汇总/日志/CSV 同源）：
///   -1（未开计时）→ "—"；**不足 1 分钟** → "N秒"（如 25 秒取出也能看见真实值）；
///   **满 1 分钟**按分钟口径显示（向下取整，与 cured_minutes 同口径）——&lt;1 小时 → "M分"；
///   ≥1 小时 → "H小时"（零分省略）/ "H小时M分"。
/// 为什么不在 XAML 用字符串格式化：秒/分/小时三档与零分省略是业务口径，
/// 放 Core 一份，界面/CSV/日志三处不会各写各的。
/// </summary>
public static class SlotTraceDuration
{
    /// <summary>秒数 → 展示文本（负值="—"；不足 1 分钟显示秒，满 1 分钟按分钟向下取整显示）。</summary>
    public static string Format(int totalSeconds)
    {
        if (totalSeconds < 0)
            return "—";
        if (totalSeconds < 60)
            return $"{totalSeconds}秒";
        int totalMinutes = totalSeconds / 60;      // 满 1 分钟收起秒数（与 cured_minutes 同口径）
        int hours = totalMinutes / 60;
        int minutes = totalMinutes % 60;
        if (hours > 0)
            return minutes > 0 ? $"{hours}小时{minutes}分" : $"{hours}小时";
        return $"{minutes}分";
    }
}

/// <summary>报表筛选条件（时间范围/库位码/SN/结束原因，空=不限）。</summary>
public sealed class SlotTraceFilter
{
    /// <summary>绑定时刻起（含）；空=不限。</summary>
    public string? From { get; set; }

    /// <summary>绑定时刻止（含）；空=不限。</summary>
    public string? To { get; set; }

    /// <summary>库位码（支持 A01 精确 / A 前缀模糊）；空=不限。</summary>
    public string? LocationCode { get; set; }

    /// <summary>产品 SN 关键字（模糊包含）；空=不限。</summary>
    public string? ProductSn { get; set; }

    /// <summary>结束原因；None=不限。</summary>
    public SlotTraceEndReason EndReason { get; set; } = SlotTraceEndReason.None;
}

/// <summary>报表顶部的统计数字（统计卡数据源）。</summary>
public sealed class SlotTraceStats
{
    /// <summary>符合条件的记录总数（件）。</summary>
    public int Total { get; set; }

    /// <summary>正常放行件数。</summary>
    public int Finished { get; set; }

    /// <summary>异常终止件数（中途取出等——质量追溯最关心的一档）。</summary>
    public int Abnormal { get; set; }

    /// <summary>仍在架件数（未结束）。</summary>
    public int Active { get; set; }

    /// <summary>涉及库位数（去重）。</summary>
    public int SlotCount { get; set; }
}

/// <summary>
/// 固化追溯库存取（表 slot_product_trace + 视图 slot_trace_summary）。
/// 构造注入 SqliteHelper（测试用临时库，不碰现场库）。
/// </summary>
public sealed class SlotProductTraceStore
{
    private readonly SqliteHelper _db;

    /// <summary>写锁：同进程内写操作串行（SQLite 写锁是文件级的，避免 SQLITE_BUSY）。</summary>
    private readonly object _writeGate = new();

    /// <summary>
    /// 建表/建视图一次性闸（V0.0.126 启动提速）：EnsureSchema 原先在 MainViewModel
    /// 构造里同步跑在 UI 线程（SQLite 打开+DDL 冷启动可上百 ms），现改后台线程建，
    /// 各 DB 公共方法入口先过 EnsurePrepared——还没建好就现场补建一次（幂等），
    /// 保证任何调用顺序都不会撞"no such table"。
    /// </summary>
    private readonly object _schemaGate = new();
    private volatile bool _schemaReady;

    /// <summary>构造（注入数据库句柄）。</summary>
    public SlotProductTraceStore(SqliteHelper db)
    {
        _db = db;
    }

    /// <summary>未建表就补建（所有 DB 方法入口调用；已就绪路径只是一次布尔读）。</summary>
    private void EnsurePrepared()
    {
        if (!_schemaReady)
            EnsureSchema();
    }

    /// <summary>
    /// 建表 + 建视图（幂等；启动时装配调一次即可，删表重建也安全）。
    /// 列名用英文 snake_case（中文列名是老 VB 项目遗留，新表不复制）。
    ///
    /// 迁移（老库自动升级，幂等）：
    ///   - 缺 prior_cured_minutes（V0.0.98 老库）→ ALTER 补列（缺省 0=全新件）；
    ///   - 缺 cured_seconds（V0.0.117 前老库）→ ALTER 补列 + 回填（见 BackfillCuredSeconds：
    ///     中途取出且旧版按分钟取整成 0 的记录按"开计时→离架"时间差还原秒数）；
    ///   - 视图每次 DROP+CREATE 重建（派生数据零风险，顺带补上 cured_seconds 汇总列）。
    /// </summary>
    public void EnsureSchema()
    {
        lock (_schemaGate)
        {
            if (_schemaReady)
                return;
            EnsureSchemaCore();
            _schemaReady = true;
        }
    }

    /// <summary>建表/迁移/重建视图本体（调用方持 _schemaGate；写操作由 _writeGate 串行）。</summary>
    private void EnsureSchemaCore()
    {
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "CREATE TABLE IF NOT EXISTS slot_product_trace (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT, " +
                "rack INTEGER NOT NULL, " +
                "level INTEGER NOT NULL, " +
                "location_code TEXT NOT NULL, " +
                "product_sn TEXT NOT NULL, " +
                "bound_at TEXT NOT NULL, " +
                "load_confirmed_at TEXT, " +
                "curing_started_at TEXT, " +
                "planned_minutes INTEGER NOT NULL DEFAULT 0, " +
                "left_at TEXT, " +
                "cured_minutes INTEGER NOT NULL DEFAULT -1, " +
                "cured_seconds INTEGER NOT NULL DEFAULT -1, " +
                "end_reason INTEGER NOT NULL DEFAULT 0, " +
                "alarm_flag INTEGER NOT NULL DEFAULT 0, " +
                "prior_cured_minutes INTEGER NOT NULL DEFAULT 0, " +
                "operator_note TEXT NOT NULL DEFAULT '', " +
                "takeout_dismissed INTEGER NOT NULL DEFAULT 0)", null);

            // 老库补列（幂等：列已在则跳过）。
            if (!ColumnExists("slot_product_trace", "prior_cured_minutes"))
            {
                _db.ExecuteNonQuery(
                    "ALTER TABLE slot_product_trace " +
                    "ADD COLUMN prior_cured_minutes INTEGER NOT NULL DEFAULT 0", null);
            }
            if (!ColumnExists("slot_product_trace", "cured_seconds"))
            {
                _db.ExecuteNonQuery(
                    "ALTER TABLE slot_product_trace " +
                    "ADD COLUMN cured_seconds INTEGER NOT NULL DEFAULT -1", null);
                BackfillCuredSeconds();
            }
            // V0.0.125：人工解除待放回标记列（0=正常待放回；1=管理员已解除，不再算待放回；
            // 历史行原样保留供追溯报表查询）。老库缺列自动补 0。
            if (!ColumnExists("slot_product_trace", "takeout_dismissed"))
            {
                _db.ExecuteNonQuery(
                    "ALTER TABLE slot_product_trace " +
                    "ADD COLUMN takeout_dismissed INTEGER NOT NULL DEFAULT 0", null);
            }

            // 库位汇总视图：一个库位一行（现场看"这个库位放过几个、几个正常"）。
            // 用 COUNT/SUM 聚合，异常件 = 结束原因非 0 且非"正常放行"。
            // last_bound_at = 该库位最近一次绑定时刻——报表"时间范围"筛汇总时
            // 按"最近一次绑定落在范围内"判定（V0.0.100 修正：此前按 first_bound_at
            // 筛，老库位晚些再绑产品时筛"今天"反而看不到，与明细口径对不上）。
            // cured_seconds = 各件累计秒正数求和（V0.0.117：汇总展示按秒，避免短时
            // 取出全记 0 分；cured_minutes 列保留分钟口径）。
            // 视图是派生数据，先 DROP 再建零风险——老库（无 last_bound_at /
            // cured_seconds 列）重启即升级。
            _db.ExecuteNonQuery("DROP VIEW IF EXISTS slot_trace_summary", null);
            _db.ExecuteNonQuery(
                "CREATE VIEW slot_trace_summary AS " +
                "SELECT rack, level, location_code, " +
                "COUNT(1) AS product_count, " +
                "SUM(CASE WHEN end_reason = 1 THEN 1 ELSE 0 END) AS finished_count, " +
                "SUM(CASE WHEN end_reason <> 0 AND end_reason <> 1 THEN 1 ELSE 0 END) AS abnormal_count, " +
                "SUM(CASE WHEN end_reason = 0 THEN 1 ELSE 0 END) AS active_count, " +
                "MIN(bound_at) AS first_bound_at, " +
                "MAX(bound_at) AS last_bound_at, " +
                "MAX(left_at) AS last_left_at, " +
                "SUM(CASE WHEN cured_minutes > 0 THEN cured_minutes ELSE 0 END) AS cured_minutes, " +
                "SUM(CASE WHEN cured_seconds > 0 THEN cured_seconds ELSE 0 END) AS cured_seconds " +
                "FROM slot_product_trace GROUP BY rack, level, location_code", null);
        }
    }

    /// <summary>
    /// 老库升级回填 `cured_seconds`（V0.0.117；只在列刚补上时调用一次）：
    ///   - 中途取出（end_reason=2）且有开计时与离架时刻 → 用两时刻差（秒，四舍五入）
    ///     + 前段分钟 × 60。旧版按分钟向下取整记成 0 的短时取出，回填后能还原真实秒数
    ///     （现场样本：A01 25 秒、A02 1 秒）；
    ///   - 其余已结束行 → `cured_minutes * 60`（分钟口径原样换算；报警终止行的离架
    ///     时刻晚于终止时刻，不能拿时刻差算）；
    ///   - 未开计时（cured_minutes=-1）→ -1。
    /// </summary>
    private void BackfillCuredSeconds()
    {
        _db.ExecuteNonQuery(
            "UPDATE slot_product_trace SET cured_seconds = CASE " +
            "WHEN end_reason = @takenOut " +
            "     AND curing_started_at IS NOT NULL AND curing_started_at <> '' " +
            "     AND left_at IS NOT NULL AND left_at <> '' " +
            "  THEN (CASE WHEN CAST(ROUND((julianday(left_at) - julianday(curing_started_at)) * 86400) AS INTEGER) < 0 " +
            "             THEN 0 " +
            "             ELSE CAST(ROUND((julianday(left_at) - julianday(curing_started_at)) * 86400) AS INTEGER) END) " +
            "       + prior_cured_minutes * 60 " +
            "WHEN cured_minutes < 0 THEN -1 " +
            "ELSE cured_minutes * 60 END",
            new Dictionary<string, object?> { ["@takenOut"] = (int)SlotTraceEndReason.TakenOut });
    }

    /// <summary>
    /// 列是否存在（pragma table_info；SQLite 无 ADD COLUMN IF NOT EXISTS，
    /// 迁移前必须先问一句）。
    /// 用表值函数 pragma_table_info(@t) 而非 PRAGMA 语句——PRAGMA 不支持
    /// 绑定参数（只能拼字符串，违反"SQL 一律参数化"红线），表值函数可以。
    /// </summary>
    private bool ColumnExists(string table, string column)
    {
        var tableData = _db.ExecuteDataTable(
            "SELECT name FROM pragma_table_info(@t)", new Dictionary<string, object?> { ["@t"] = table });
        foreach (System.Data.DataRow r in tableData.Rows)
        {
            if (string.Equals(r["name"]?.ToString(), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // ---------------- 写入（调用方必须放后台线程） ----------------

    /// <summary>
    /// 扫码绑定：新增一件产品（该库位可能有多件，逐件一行）。
    ///
    /// priorMinutes=续接件"进入本轮前累计已固化分钟"（0=全新件）——落库后
    /// 追溯库盖章时"实际固化(分)"= 本轮时长 + 本值 = **累计**时长（达标口径）。
    ///
    /// 返回新记录的自增 id（0=写失败）。
    /// </summary>
    public long AddBound(int rack, int level, string productSn, DateTimeOffset at, int priorMinutes = 0)
    {
        if (string.IsNullOrWhiteSpace(productSn))
            return 0;
        EnsurePrepared();
        string sn = productSn.Trim();
        long id;
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "INSERT INTO slot_product_trace " +
                "(rack, level, location_code, product_sn, bound_at, prior_cured_minutes) " +
                "VALUES (@rack, @level, @loc, @sn, @bound, @prior)", new Dictionary<string, object?>
                {
                    ["@rack"] = rack,
                    ["@level"] = level,
                    ["@loc"] = SlotLocationCode.EncodeInRack(rack, level),
                    ["@sn"] = sn,
                    ["@bound"] = FormatTime(at),
                    ["@prior"] = priorMinutes < 0 ? 0 : priorMinutes,
                });
            object? idObj = _db.ExecuteScalar(
                "SELECT last_insert_rowid()", null);
            id = idObj == null ? 0 : Convert.ToInt64(idObj);
        }
        // 重新上料 → 该产品不再是"待放回"件（出台账）。
        // 放在写锁之外：字典操作有自己的锁，嵌套无必要。
        RemoveTakeOut(sn);
        return id;
    }

    /// <summary>
    /// 上料确认（二次扫同库位码=上料结束）：给该库位所有"尚未结束"的记录盖
    /// 确认时刻。只更新未结束的——已结束的历史件不受影响。
    /// </summary>
    public void MarkLoadConfirmed(int rack, int level, DateTimeOffset at)
    {
        EnsurePrepared();
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "UPDATE slot_product_trace SET load_confirmed_at = @at " +
                "WHERE rack = @rack AND level = @level AND end_reason = 0 " +
                "AND (load_confirmed_at IS NULL OR load_confirmed_at = '')",
                new Dictionary<string, object?>
                {
                    ["@at"] = FormatTime(at),
                    ["@rack"] = rack,
                    ["@level"] = level,
                });
        }
    }

    /// <summary>
    /// 开计时：给该库位所有未结束记录盖开计时时刻与计划时长。
    /// </summary>
    public void MarkCuringStarted(int rack, int level, DateTimeOffset at, int plannedMinutes)
    {
        EnsurePrepared();
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "UPDATE slot_product_trace SET curing_started_at = @at, planned_minutes = @pm " +
                "WHERE rack = @rack AND level = @level AND end_reason = 0",
                new Dictionary<string, object?>
                {
                    ["@at"] = FormatTime(at),
                    ["@pm"] = plannedMinutes,
                    ["@rack"] = rack,
                    ["@level"] = level,
                });
        }
    }

    /// <summary>
    /// 离架（托盘离开 / 报警终止）：给该库位所有未结束记录盖离架时刻、
    /// 实际固化时长与结束原因。curedSeconds=-1 表示没开过计时。
    ///
    /// 累计口径（V0.0.99；V0.0.117 起输入改为秒）：实际固化**秒** = 本轮秒 + 该件
    /// "前段已固化分钟" × 60（prior_cured_minutes）——续接件放回后累计正好达计划
    /// 时长；全新件 prior=0，累计=本轮。`cured_minutes` 由同一式子整除换算
    /// （保留分钟口径：续接基准/汇总用；短时取出不再因内部按分钟取整丢失秒数）。
    /// </summary>
    public void MarkLeft(int rack, int level, DateTimeOffset at, int curedSeconds,
        SlotTraceEndReason reason, bool alarmFlag = false, string? note = null)
    {
        EnsurePrepared();
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "UPDATE slot_product_trace SET left_at = @at, " +
                "cured_seconds = CASE WHEN @cs < 0 THEN -1 ELSE @cs + prior_cured_minutes * 60 END, " +
                "cured_minutes = CASE WHEN @cs < 0 THEN -1 ELSE (@cs + prior_cured_minutes * 60) / 60 END, " +
                "end_reason = @er, " +
                "alarm_flag = CASE WHEN @af = 1 THEN 1 ELSE alarm_flag END, " +
                "operator_note = CASE WHEN @note IS NULL OR @note = '' THEN operator_note ELSE @note END " +
                "WHERE rack = @rack AND level = @level AND end_reason = 0",
                new Dictionary<string, object?>
                {
                    ["@at"] = FormatTime(at),
                    ["@cs"] = curedSeconds,
                    ["@er"] = (int)reason,
                    ["@af"] = alarmFlag ? 1 : 0,
                    ["@note"] = note,
                    ["@rack"] = rack,
                    ["@level"] = level,
                });
        }
    }

    /// <summary>
    /// 中途取出（单件）：只给这一件 SN 盖离架时刻与"中途取出"原因——
    /// 同一库位里其他产品继续固化，不受影响（这正是报警确认里
    /// 【继续计时】分支要表达的语义）。
    ///
    /// 累计口径（V0.0.117 起输入为秒）：本轮秒 + 前段分钟 × 60 = 累计秒；
    /// 续接件再被取出时累计接着算（否则"接着之前固化继续"的基准会算少）。
    /// 短时取出（几秒~几十秒）不再因按分钟取整显示成 0。
    ///
    /// 返回该件的**累计**已固化秒数（-1=没开过计时）；调用方据此登记
    /// "待放回"台账（台账分钟 = 累计秒整除 60，作为续接基准——向下取整
    /// = 前段少算 → 本轮多固化，宁多勿少）。
    /// </summary>
    public int MarkTakenOut(int rack, int level, string productSn, DateTimeOffset at,
        int curedSeconds, bool alarmFlag = true, string? note = null)
    {
        if (string.IsNullOrWhiteSpace(productSn))
            return -1;
        EnsurePrepared();
        string sn = productSn.Trim();
        int totalSeconds = -1;
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "UPDATE slot_product_trace SET left_at = @at, " +
                "cured_seconds = CASE WHEN @cs < 0 THEN -1 ELSE @cs + prior_cured_minutes * 60 END, " +
                "cured_minutes = CASE WHEN @cs < 0 THEN -1 ELSE (@cs + prior_cured_minutes * 60) / 60 END, " +
                "end_reason = @er, " +
                "alarm_flag = 1, " +
                "operator_note = CASE WHEN @note IS NULL OR @note = '' THEN operator_note ELSE @note END " +
                "WHERE rack = @rack AND level = @level AND product_sn = @sn AND end_reason = 0",
                new Dictionary<string, object?>
                {
                    ["@at"] = FormatTime(at),
                    ["@cs"] = curedSeconds,
                    ["@er"] = (int)SlotTraceEndReason.TakenOut,
                    ["@note"] = note,
                    ["@rack"] = rack,
                    ["@level"] = level,
                    ["@sn"] = sn,
                });
            // 回读累计秒值（写完再读一次，保证台账登记的数与库里一致）。
            object? v = _db.ExecuteScalar(
                "SELECT cured_seconds FROM slot_product_trace " +
                "WHERE rack = @rack AND level = @level AND product_sn = @sn AND end_reason = @er " +
                "ORDER BY id DESC LIMIT 1",
                new Dictionary<string, object?>
                {
                    ["@rack"] = rack,
                    ["@level"] = level,
                    ["@sn"] = sn,
                    ["@er"] = (int)SlotTraceEndReason.TakenOut,
                });
            totalSeconds = v == null || v == DBNull.Value ? -1 : Convert.ToInt32(v);
        }
        // 登记"待放回"台账：这件产品被中途取出过，再放回来时要问固化口径。
        if (totalSeconds >= 0)
        {
            RegisterTakeOut(new SlotTakeOutInfo
            {
                ProductSn = sn,
                Rack = rack,
                Level = level,
                CuredMinutes = totalSeconds / 60,
                At = at,
            });
        }
        return totalSeconds;
    }

    /// <summary>
    /// 标记经历过光栅报警（该库位所有未结束记录盖 alarm_flag=1）——
    /// 现场回查"这个库位报警过没有"用。
    /// </summary>
    public void MarkAlarm(int rack, int level)
    {
        EnsurePrepared();
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "UPDATE slot_product_trace SET alarm_flag = 1 " +
                "WHERE rack = @rack AND level = @level AND end_reason = 0",
                new Dictionary<string, object?>
                {
                    ["@rack"] = rack,
                    ["@level"] = level,
                });
        }
    }

    // ---------------- 查询（报表用；调用方放后台线程） ----------------

    /// <summary>按条件查流水（默认按绑定时刻倒序，最新的在最前）。</summary>
    public List<SlotTraceRow> Query(SlotTraceFilter filter, int skip, int take)
    {
        EnsurePrepared();
        var (where, ps) = BuildWhere(filter);
        string sql =
            "SELECT id, rack, level, location_code, product_sn, bound_at, " +
            "COALESCE(load_confirmed_at,'') AS load_confirmed_at, " +
            "COALESCE(curing_started_at,'') AS curing_started_at, " +
            "planned_minutes, COALESCE(left_at,'') AS left_at, cured_minutes, cured_seconds, " +
            "end_reason, alarm_flag, prior_cured_minutes, operator_note " +
            "FROM slot_product_trace" + where + " ORDER BY id DESC LIMIT @take OFFSET @skip";
        ps["@take"] = take;
        ps["@skip"] = skip;

        var rows = new List<SlotTraceRow>();
        var table = _db.ExecuteDataTable(sql, ps);
        foreach (System.Data.DataRow r in table.Rows)
        {
            rows.Add(new SlotTraceRow
            {
                Id = Convert.ToInt64(r["id"]),
                Rack = Convert.ToInt32(r["rack"]),
                Level = Convert.ToInt32(r["level"]),
                LocationCode = r["location_code"]?.ToString() ?? "",
                ProductSn = r["product_sn"]?.ToString() ?? "",
                BoundAt = r["bound_at"]?.ToString() ?? "",
                LoadConfirmedAt = r["load_confirmed_at"]?.ToString() ?? "",
                CuringStartedAt = r["curing_started_at"]?.ToString() ?? "",
                PlannedMinutes = Convert.ToInt32(r["planned_minutes"]),
                LeftAt = r["left_at"]?.ToString() ?? "",
                CuredMinutes = Convert.ToInt32(r["cured_minutes"]),
                CuredSeconds = Convert.ToInt32(r["cured_seconds"]),
                EndReason = (SlotTraceEndReason)Convert.ToInt32(r["end_reason"]),
                AlarmFlag = Convert.ToInt32(r["alarm_flag"]) != 0,
                PriorCuredMinutes = Convert.ToInt32(r["prior_cured_minutes"]),
                OperatorNote = r["operator_note"]?.ToString() ?? "",
            });
        }
        return rows;
    }

    /// <summary>按条件数流水条数（分页用）。</summary>
    public int Count(SlotTraceFilter filter)
    {
        EnsurePrepared();
        var (where, ps) = BuildWhere(filter);
        object? v = _db.ExecuteScalar(
            "SELECT COUNT(1) FROM slot_product_trace" + where, ps);
        return v == null ? 0 : Convert.ToInt32(v);
    }

    /// <summary>
    /// 统计卡数据源：总数 / 正常 / 异常 / 在架 / 涉及库位数。
    /// 一条 SQL 聚合出来（不拉明细进内存统计——数据量大时省时省内存）。
    /// </summary>
    public SlotTraceStats Stats(SlotTraceFilter filter)
    {
        EnsurePrepared();
        var (where, ps) = BuildWhere(filter);
        // 多列聚合取**整行**（ExecuteScalar 只回第一列——用错会永远拿到 0）。
        var row = _db.ExecuteDataRow(
            "SELECT COUNT(1), " +
            "SUM(CASE WHEN end_reason = 1 THEN 1 ELSE 0 END), " +
            "SUM(CASE WHEN end_reason <> 0 AND end_reason <> 1 THEN 1 ELSE 0 END), " +
            "SUM(CASE WHEN end_reason = 0 THEN 1 ELSE 0 END), " +
            "COUNT(DISTINCT rack || '-' || level) " +
            "FROM slot_product_trace" + where, ps);
        var s = new SlotTraceStats();
        if (row == null)
            return s;
        s.Total = ToInt(row[0]);
        s.Finished = ToInt(row[1]);
        s.Abnormal = ToInt(row[2]);
        s.Active = ToInt(row[3]);
        s.SlotCount = ToInt(row[4]);
        return s;
    }

    /// <summary>
    /// 库位汇总（视图口径：一个库位一行）。筛选口径：库位码前缀模糊 + 时间范围
    /// 按"最近一次绑定"落在范围内 + SN/结束原因按"该库位存在同时满足条件的
    /// 产品记录"筛库位（汇总行本身仍是该库位全量聚合，不是只汇总命中件）。
    /// 视图别名固定为 s（WHERE 子句由 BuildSummaryWhere 生成，EXISTS 关联靠它）。
    /// </summary>
    public List<SlotTraceSummaryRow> QuerySummary(SlotTraceFilter filter, int skip, int take)
    {
        EnsurePrepared();
        var (where, ps) = BuildSummaryWhere(filter);
        string sql =
            "SELECT s.rack, s.level, s.location_code, s.product_count, s.finished_count, " +
            "s.abnormal_count, s.active_count, COALESCE(s.first_bound_at,'') AS first_bound_at, " +
            "COALESCE(s.last_left_at,'') AS last_left_at, s.cured_minutes, s.cured_seconds " +
            "FROM slot_trace_summary s" + where +
            " ORDER BY s.rack, s.level LIMIT @take OFFSET @skip";
        ps["@take"] = take;
        ps["@skip"] = skip;

        var rows = new List<SlotTraceSummaryRow>();
        var table = _db.ExecuteDataTable(sql, ps);
        foreach (System.Data.DataRow r in table.Rows)
        {
            rows.Add(new SlotTraceSummaryRow
            {
                Rack = Convert.ToInt32(r["rack"]),
                Level = Convert.ToInt32(r["level"]),
                LocationCode = r["location_code"]?.ToString() ?? "",
                ProductCount = Convert.ToInt32(r["product_count"]),
                FinishedCount = Convert.ToInt32(r["finished_count"]),
                AbnormalCount = Convert.ToInt32(r["abnormal_count"]),
                ActiveCount = Convert.ToInt32(r["active_count"]),
                FirstBoundAt = r["first_bound_at"]?.ToString() ?? "",
                LastLeftAt = r["last_left_at"]?.ToString() ?? "",
                CuredMinutes = Convert.ToInt32(r["cured_minutes"]),
                CuredSeconds = Convert.ToInt32(r["cured_seconds"]),
            });
        }
        return rows;
    }

    /// <summary>库位汇总条数（分页用）。</summary>
    public int CountSummary(SlotTraceFilter filter)
    {
        EnsurePrepared();
        var (where, ps) = BuildSummaryWhere(filter);
        object? v = _db.ExecuteScalar(
            "SELECT COUNT(1) FROM slot_trace_summary s" + where, ps);
        return v == null ? 0 : Convert.ToInt32(v);
    }

    // ---------------- 待放回台账（V0.0.99：中途取出后再放回） ----------------

    /// <summary>
    /// 待放回台账锁（字典读写；UI 线程读、后台线程写）。
    /// </summary>
    private readonly object _takeOutGate = new();

    /// <summary>
    /// 待放回台账（SN → 取出履历）：内存索引，扫码判定时**同步纯内存查**
    /// （铁律 2：UI 线程不做 DB IO，所以库里查出来的结果缓存在这里）。
    /// 真源仍是 SQLite（slot_product_trace 里 end_reason=中途取出 的行）——
    /// 本索引是它的运行期投影，启动时后台装载一次，之后随事件增量维护。
    /// </summary>
    private readonly Dictionary<string, SlotTakeOutInfo> _takeOutIndex = new();

    /// <summary>
    /// 查某产品当前是不是"待放回"件（中途取出过、尚未重新上料）。
    /// 返回 null=没有取出履历（全新产品，按正常上料处理）。
    /// 线程安全（UI 线程读 / 后台线程写都可以）。
    /// </summary>
    public SlotTakeOutInfo? TryGetTakeOut(string? productSn)
    {
        if (string.IsNullOrWhiteSpace(productSn))
            return null;
        lock (_takeOutGate)
        {
            return _takeOutIndex.TryGetValue(productSn.Trim(), out var info) ? info : null;
        }
    }

    /// <summary>
    /// 登记一件"待放回"产品（中途取出时调；同 SN 覆盖=又取出了一次）。
    /// </summary>
    private void RegisterTakeOut(SlotTakeOutInfo info)
    {
        if (string.IsNullOrWhiteSpace(info.ProductSn))
            return;
        lock (_takeOutGate)
            _takeOutIndex[info.ProductSn.Trim()] = info;
    }

    /// <summary>
    /// 移出待放回台账（产品重新上料时调——它已经回到产线上了）。
    /// </summary>
    private bool RemoveTakeOut(string? productSn)
    {
        if (string.IsNullOrWhiteSpace(productSn))
            return false;
        lock (_takeOutGate)
            return _takeOutIndex.Remove(productSn.Trim());
    }

    /// <summary>
    /// 【人工解除待放回·管理员+ 绑定管理窗用】解除某产品的"中途取出待放回"履历：
    ///   · 把该 SN 的"中途取出"历史行盖 `takeout_dismissed=1`（**不删历史行**——
    ///     slot_product_trace 是质量追溯事实，报表仍能查到它当时中途取出、已固化时长）；
    ///   · 同时从内存待放回台账移除该 SN；
    ///   · 重启后 LoadTakeOutIndex 过滤掉 dismissed 行，不会把它重新装回台账；
    ///   · 解除后该产品再扫码按全新件处理（可放回原库位、不弹续接口径）；
    ///     以后重新上料再被中途取出时，新产生的"中途取出"记录 dismissed 缺省 0，
    ///     会重新登记台账（不影响的后续生命周期）。
    ///
    /// 线程纪律（铁律 2）：写 SQLite——调用方必须放后台线程（绑定管理窗 VM 走 Task.Run）；
    /// 返回 true=确有记录/台账被解除（false=该 SN 当前不在待放回状态）。
    /// </summary>
    public bool DismissTakeOut(string? productSn)
    {
        if (string.IsNullOrWhiteSpace(productSn))
            return false;
        EnsurePrepared();
        string sn = productSn.Trim();
        int rows;
        lock (_writeGate)
        {
            rows = _db.ExecuteNonQuery(
                "UPDATE slot_product_trace SET takeout_dismissed = 1 " +
                "WHERE product_sn = @sn AND end_reason = @er AND takeout_dismissed = 0",
                new Dictionary<string, object?>
                {
                    ["@sn"] = sn,
                    ["@er"] = (int)SlotTraceEndReason.TakenOut,
                });
        }
        bool had = RemoveTakeOut(sn);
        return rows > 0 || had;
    }

    /// <summary>
    /// 装载待放回台账（启动时后台调一次，DB IO——铁律 2）。
    ///
    /// 判定口径：某个 SN 的**最新一条**记录是"中途取出"（end_reason=2）且未被
    /// 管理员解除（takeout_dismissed=0）→ 该产品当前是待放回件。若它后来重新
    /// 上料过，会有更新的一条记录（end_reason=0 或放行），自然就不在结果里了
    /// ——不需要额外的状态位。V0.0.125：管理员"解除待放回"会盖
    /// takeout_dismissed=1，重启后同样不再入账（历史行保留）。
    /// </summary>
    public int LoadTakeOutIndex()
    {
        EnsurePrepared();
        var table = _db.ExecuteDataTable(
            "SELECT t.rack, t.level, t.product_sn, t.cured_seconds, t.left_at " +
            "FROM slot_product_trace t " +
            "WHERE t.end_reason = @er " +
            "  AND COALESCE(t.takeout_dismissed, 0) = 0 " +
            "  AND t.id = (SELECT MAX(t2.id) FROM slot_product_trace t2 " +
            "               WHERE t2.product_sn = t.product_sn)",
            new Dictionary<string, object?> { ["@er"] = (int)SlotTraceEndReason.TakenOut });

        var items = new List<SlotTakeOutInfo>();
        foreach (System.Data.DataRow r in table.Rows)
        {
            string sn = r["product_sn"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(sn))
                continue;
            int seconds = Convert.ToInt32(r["cured_seconds"]);
            items.Add(new SlotTakeOutInfo
            {
                ProductSn = sn,
                Rack = Convert.ToInt32(r["rack"]),
                Level = Convert.ToInt32(r["level"]),
                // 续接基准是分钟口径：累计秒向下取整为分钟（前段少算→本轮多固化，宁多勿少）。
                CuredMinutes = seconds < 0 ? 0 : seconds / 60,
                At = ParseTime(r["left_at"]?.ToString()),
            });
        }

        lock (_takeOutGate)
        {
            _takeOutIndex.Clear();
            foreach (var info in items)
                _takeOutIndex[info.ProductSn] = info;
        }
        return items.Count;
    }

    /// <summary>
    /// 待放回清单（报表/弹窗用；台账是内存投影，直接拷出去即可）。
    /// </summary>
    public List<SlotTakeOutInfo> GetTakeOutLedger()
    {
        lock (_takeOutGate)
            return _takeOutIndex.Values.OrderBy(i => i.At).ToList();
    }

    // ---------------- 内部 ----------------

    /// <summary>时间统一格式（与 cure_record 一致：yyyy-MM-dd HH:mm:ss，字典序=时间序）。</summary>
    private static string FormatTime(DateTimeOffset at) =>
        at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    /// <summary>
    /// 时间文本 → 时间点（台账装载时还原取出时刻；解析不了回纪元——
    /// 台账只用来排序与展示时刻，解析失败不影响判定）。
    /// </summary>
    private static DateTimeOffset ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return DateTimeOffset.MinValue;
        return DateTimeOffset.TryParse(text, out var t) ? t : DateTimeOffset.MinValue;
    }

    /// <summary>流水筛选条件 → WHERE 子句 + 参数字典（一律参数化，禁止拼接）。</summary>
    private static (string Where, Dictionary<string, object?> Params) BuildWhere(SlotTraceFilter filter)
    {
        var parts = new List<string>();
        var ps = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(filter.From))
        {
            parts.Add("bound_at >= @from");
            ps["@from"] = filter.From;
        }
        if (!string.IsNullOrWhiteSpace(filter.To))
        {
            parts.Add("bound_at <= @to");
            ps["@to"] = filter.To;
        }
        if (!string.IsNullOrWhiteSpace(filter.LocationCode))
        {
            parts.Add("location_code LIKE @loc ESCAPE '\\'");
            ps["@loc"] = EscapeLike(filter.LocationCode.Trim()) + "%";
        }
        if (!string.IsNullOrWhiteSpace(filter.ProductSn))
        {
            // SN 模糊包含：%关键字% 命中任意片段；%/_/\ 先转义再拼，按字面量匹配。
            parts.Add("product_sn LIKE @sn ESCAPE '\\'");
            ps["@sn"] = "%" + EscapeLike(filter.ProductSn.Trim()) + "%";
        }
        if (filter.EndReason != SlotTraceEndReason.None)
        {
            parts.Add("end_reason = @er");
            ps["@er"] = (int)filter.EndReason;
        }
        return (parts.Count > 0 ? " WHERE " + string.Join(" AND ", parts) : "", ps);
    }

    /// <summary>
    /// 汇总筛选条件 → WHERE 子句 + 参数字典。
    /// 时间范围按最近一次绑定时刻口径（last_bound_at）；库位码前缀模糊；
    /// SN/结束原因按"该库位存在同时满足这两项条件的产品流水行"筛库位——
    /// 汇总行数字仍是该库位全量聚合（口径与视图定义一致，不能只聚合命中件，
    /// 否则汇总卡数字会和"库位全貌"矛盾）。子查询里视图固定别名 s。
    /// </summary>
    private static (string Where, Dictionary<string, object?> Params) BuildSummaryWhere(SlotTraceFilter filter)
    {
        var parts = new List<string>();
        var ps = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(filter.LocationCode))
        {
            parts.Add("s.location_code LIKE @loc ESCAPE '\\'");
            ps["@loc"] = EscapeLike(filter.LocationCode.Trim()) + "%";
        }
        if (!string.IsNullOrWhiteSpace(filter.From))
        {
            parts.Add("s.last_bound_at >= @from");
            ps["@from"] = filter.From;
        }
        if (!string.IsNullOrWhiteSpace(filter.To))
        {
            parts.Add("s.last_bound_at <= @to");
            ps["@to"] = filter.To;
        }
        bool hasSn = !string.IsNullOrWhiteSpace(filter.ProductSn);
        bool hasReason = filter.EndReason != SlotTraceEndReason.None;
        if (hasSn || hasReason)
        {
            // 同一件产品要同时满足 SN 与结束原因（与明细 BuildWhere 的 AND 同口径），
            // 故两项条件收进同一个 EXISTS，而不是拆成两个互不相干的 EXISTS。
            var sub = new List<string>
            {
                "t.rack = s.rack", "t.level = s.level", "t.location_code = s.location_code",
            };
            if (hasSn)
            {
                sub.Add("t.product_sn LIKE @sn ESCAPE '\\'");
                ps["@sn"] = "%" + EscapeLike(filter.ProductSn!.Trim()) + "%";
            }
            if (hasReason)
            {
                sub.Add("t.end_reason = @er");
                ps["@er"] = (int)filter.EndReason;
            }
            parts.Add("EXISTS (SELECT 1 FROM slot_product_trace t WHERE " +
                      string.Join(" AND ", sub) + ")");
        }
        return (parts.Count > 0 ? " WHERE " + string.Join(" AND ", parts) : "", ps);
    }

    /// <summary>
    /// LIKE 字面量转义（配合 SQL 的 ESCAPE '\'）：反斜杠先转（否则会把后面
    /// 补上的转义符再转一次），再转 % 与 _——保证用户输入的 %/_ 按普通字符查，
    /// 不会把 "SN_1" 当通配符匹配到 "SN-1"。
    /// </summary>
    private static string EscapeLike(string raw) =>
        raw.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>聚合结果转 int（SQLite SUM 空集返回 null）。</summary>
    private static int ToInt(object? v) =>
        v == null || v == DBNull.Value ? 0 : Convert.ToInt32(v);
}
