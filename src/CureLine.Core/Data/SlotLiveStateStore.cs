// =========================================================================
// SlotLiveStateStore：库位在架实时态（唯一真源 = SQLite）
//
// 干什么：存"每个库位（架×层）此刻在架的东西"——一行一库位，重启后据此
//   恢复主界面。字段分两组：
//   ① 绑定组：product_codes（该库位在架产品 SN 清单，JSON 数组）/
//      cure_basis（本库位本轮固化口径）/ resume_prior_minutes
//      （续接件"进入本轮前累计已固化分钟"，JSON 对象 SN→分钟）/
//      bound_at（首次绑定时刻）/ load_confirmed_at（上料确认时刻）。
//   ② 计时组：phase（Curing/Done/Terminated）/ curing_started_at
//      （开计时时刻 = 固化起点）/ planned_minutes（开计时那一刻锁定的时长）/
//      terminated_at（人工终止时刻）。
//   ③ updated_at（最近写入时刻，排查用）。
//
// 为什么从 JSON 搬到 SQLite（V0.0.129，用户现场反馈"关软件后固化时间丢失"）：
//   ① 现场更新软件时整包替换程序目录，config\*.json 会被覆盖/丢失——
//      绑定簿（slotbindings.json）一丢，主界面"已绑 N 件"全空，扫码绑定
//      白做；只有数据库目录（CureLine.db3）是被单独拷贝备份的。
//   ② **开计时时刻必须先于产品绑定落库**。现场流程是"托盘先到位（开计时）
//      → 才扫码绑定"，若开计时只写"产品行"（slot_product_trace），写的时候
//      产品行还不存在 → UPDATE 打空集 → 时刻永久丢失（现场库里
//      curing_started_at 全为空即此故）。本表是**库位维度**，开计时那一刻
//      直接成行，与产品绑没绑无关 → 时刻不再丢。
//   ③ 断电续算开关（CuringPolicy.PersistMinutes + config/curingstate.json）
//      因此成为多余的第二套账——恢复默认恒生效，开关与其落盘件一并删除
//      （见 SlotCuringMachine.AlignFromSnapshot 的恢复源改法）。//
// 与 slot_product_trace 的关系（**互补不替代**，同 SlotBinding/SlotTrace
//   那对关系，只是 JSON→SQLite 的搬家）：
//   · 本表 = **在架实时态**（库位维度，覆盖式；托盘一走就删行）。
//   · slot_product_trace = **历史流水**（产品维度，永不删除）——质量追溯
//     与报表查"这个 SN 固化多久"走它。
//
// 单一真源与合成投影（重要，别写两套账）：
//   本表是"在架态"的唯一真源，**每行由两个内存源合成**——绑定组来自
//   SlotBindingSession（扫码会话），计时组来自 SlotCuringMachine（状态机）。
//   宿主在任何一边变化时都调 SaveSlot(rack, level) 重新合成整行 upsert
//   （两边各取当前内存值）→ 无论两个事件谁先谁后，最终落库内容恒一致。
//   两组都空（托盘已离开）→ DeleteSlot 删行。
//
// 启动恢复与老库迁移：
//   ① 新库：直接读本表 → 灌绑定会话 + 恢复状态机计时。
//   ② **老库迁移**（现场 V0.0.128 及更早的库：本表不存在/为空）：从
//      slot_product_trace 的"未结束行"（end_reason=0 = 仍在架）按架层聚合出
//      产品清单与最早绑定时刻 → 写进本表。老库的 curing_started_at 历史上是
//      空的（根因见上），迁移时**用最早绑定时刻兜底**当固化起点——起点偏
//      晚 = 已固化时长偏短 = 放行偏晚 = 安全侧（宁可多固化不可早放行）。
//      迁移只做一次（app_meta 打标记），避免后续与人工解绑等操作打架。
//
// 线程纪律（铁律 2）：所有公开方法必须在后台线程调用；写操作由本类内部
//   _writeGate 串行（SQLite 写锁是文件级的，与 SlotProductTraceStore 同款口径）。
//
// 怎么改：加库位级字段 = 加列 + EnsureSchema 里补 ALTER TABLE（老库缺列
//   自动补默认值）+ 读写两处赋值，三处一致；加结束相位 = phase 列取值扩展
//   （用 nameof(SlotPhase.Xxx)，与状态机枚举同源）。
//
// 编码口径：库位显示一律走 SlotLocationCode.EncodeInRack（双架各一套
//   A01~J12，与主窗卡片标题、扫码绑定、追溯报表同源，禁止另拼字符串）。
// =========================================================================

using System.Text.Json;
using System.Text.Json.Serialization;
using CureLine.Core.Curing;
using CureLine.Core.Infrastructure;

namespace CureLine.Core.Data;

/// <summary>
/// 库位在架实时态的一行（库位维度：架×层）。
/// 属性名与 SQL 列名一一对应（camelCase ↔ snake_case），便于逐字段核对。
/// </summary>
public sealed class SlotLiveState
{
    /// <summary>全局架号（点表口径 1~N，双架时第二台从 11 起）。</summary>
    public int Rack { get; set; }

    /// <summary>层号（1~3，上中下）。</summary>
    public int Level { get; set; }

    /// <summary>库位显示码（A01~J12，双架各一套）。</summary>
    public string LocationCode { get; set; } = "";

    /// <summary>该库位在架产品 SN 清单（JSON 数组文本；空数组=未绑定）。</summary>
    public string ProductCodes { get; set; } = "[]";

    /// <summary>
    /// 库位本轮固化口径（SlotCureBasis 数值：0未定/1全新/2续接）。
    /// 续接件放回时判"混装"与算续接基线都要它。
    /// </summary>
    public int CureBasis { get; set; }

    /// <summary>
    /// 续接件"进入本轮前累计已固化分钟"（JSON 对象 SN→分钟；空对象=无续接件）。
    /// 键存在即表示续接口径（值为 0 也算续接），与 SlotBindingRecord 同款语义。
    /// </summary>
    public string ResumePriorMinutes { get; set; } = "{}";

    /// <summary>首次绑定时刻（yyyy-MM-dd HH:mm:ss；空=未绑定）。</summary>
    public string BoundAt { get; set; } = "";

    /// <summary>上料确认时刻（二次扫同库位码=上料结束；空=未确认）。</summary>
    public string LoadConfirmedAt { get; set; } = "";

    /// <summary>
    /// 计时相位（""=无计时/WaitingGate 不落库/Curing/Done/Terminated）。
    /// 取值用 nameof(SlotPhase.Xxx)，与状态机枚举同源。
    /// </summary>
    public string Phase { get; set; } = "";

    /// <summary>开计时时刻（yyyy-MM-dd HH:mm:ss；空=尚未开计时）。固化起点。</summary>
    public string CuringStartedAt { get; set; } = "";

    /// <summary>开计时那一刻锁定的时长（分钟；0=未知，按当前策略解析兜底）。</summary>
    public int PlannedMinutes { get; set; }

    /// <summary>
    /// 人工终止计时的时刻（V0.0.97；仅 Phase=Terminated 有值）。
    /// 恢复后据此算实际已固化时长（不足计划时长=提前取走，追溯库要留这个数）。
    /// </summary>
    public string TerminatedAt { get; set; } = "";

    /// <summary>最近写入时刻（yyyy-MM-dd HH:mm:ss）。</summary>
    public string UpdatedAt { get; set; } = "";

    /// <summary>该库位在架产品 SN 清单（解析后的强类型；解析失败回空列表）。</summary>
    [JsonIgnore]
    public List<string> Codes => SlotLiveStateStore.ParseProductCodes(ProductCodes);

    /// <summary>续接件前段时长字典（解析后的强类型；解析失败回空字典）。</summary>
    [JsonIgnore]
    public Dictionary<string, int> ResumePrior => SlotLiveStateStore.ParseResumePrior(ResumePriorMinutes);

    /// <summary>计时相位（解析后的强类型；空串/未知值回 null）。</summary>
    [JsonIgnore]
    public SlotPhase? PhaseEnum =>
        Enum.TryParse<SlotPhase>(Phase, out var p) ? p : null;

    /// <summary>开计时时刻（解析后的强类型；空=尚未开计时）。</summary>
    [JsonIgnore]
    public DateTimeOffset? StartedAt => SlotLiveStateStore.ParseTime(CuringStartedAt);

    /// <summary>人工终止时刻（解析后的强类型；空=未终止）。</summary>
    [JsonIgnore]
    public DateTimeOffset? Terminated => SlotLiveStateStore.ParseTime(TerminatedAt);
}

/// <summary>
/// 库位在架实时态存取（表 slot_live_state）。
/// 构造注入 SqliteHelper（测试用临时库，不碰现场库）。
/// </summary>
public sealed class SlotLiveStateStore
{
    /// <summary>老库迁移标记（app_meta 键）：做过一次追溯流水→实时态迁移就不再做。</summary>
    public const string MigrationMetaKey = "slot_live_state_migrated_v1";

    /// <summary>
    /// 【V0.0.130】已迁移库的计时起点自愈标记（app_meta 键）：v1 迁移之后首次启动
    /// 对追溯流水里仍在架的库位做一次"起点按最早绑定/开计时取较早者"修正与绑定补齐，
    /// 修掉 V0.0.129 恢复竞态（首轮托盘边沿提前重计 24h 覆盖起点）留下的脏行；
    /// 做完打标记，之后不再重复（避免干扰后续正常"先绑定后到位"的新轮次）。
    /// </summary>
    public const string StartFixMetaKey = "slot_live_state_start_fix_v1";

    private readonly SqliteHelper _db;

    /// <summary>写锁：同进程内写操作串行（SQLite 写锁是文件级的，避免 SQLITE_BUSY）。</summary>
    private readonly object _writeGate = new();

    /// <summary>建表一次性闸（与 SlotProductTraceStore 同款：幂等 + 入口兜底自愈）。</summary>
    private readonly object _schemaGate = new();
    private volatile bool _schemaReady;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>构造（注入数据库句柄）。</summary>
    public SlotLiveStateStore(SqliteHelper db)
    {
        _db = db;
    }

    /// <summary>未建表就补建（所有方法入口调用；已就绪路径只是一次布尔读）。</summary>
    private void EnsurePrepared()
    {
        if (!_schemaReady)
            EnsureSchema();
    }

    /// <summary>
    /// 建表（幂等）。本表 V0.0.129 全新；后续加字段走同款自愈口径
    /// （老库缺列自动 ALTER 补默认值，与 SlotProductTraceStore 一致）。
    /// 顺带建 app_meta（迁移标记用；与 SqliteHelper.EnsureDatabase 同款定义，
    /// 双方都建不冲突）。
    /// </summary>
    public void EnsureSchema()
    {
        lock (_schemaGate)
        {
            if (_schemaReady)
                return;
            lock (_writeGate)
            {
                _db.ExecuteNonQuery(
                    "CREATE TABLE IF NOT EXISTS slot_live_state (" +
                    "rack INTEGER NOT NULL, " +
                    "level INTEGER NOT NULL, " +
                    "location_code TEXT NOT NULL DEFAULT '', " +
                    "product_codes TEXT NOT NULL DEFAULT '[]', " +
                    "cure_basis INTEGER NOT NULL DEFAULT 0, " +
                    "resume_prior_minutes TEXT NOT NULL DEFAULT '{}', " +
                    "bound_at TEXT NOT NULL DEFAULT '', " +
                    "load_confirmed_at TEXT NOT NULL DEFAULT '', " +
                    "phase TEXT NOT NULL DEFAULT '', " +
                    "curing_started_at TEXT NOT NULL DEFAULT '', " +
                    "planned_minutes INTEGER NOT NULL DEFAULT 0, " +
                    "terminated_at TEXT NOT NULL DEFAULT '', " +
                    "updated_at TEXT NOT NULL DEFAULT '', " +
                    "PRIMARY KEY (rack, level))", null);
                _db.ExecuteNonQuery(
                    "CREATE TABLE IF NOT EXISTS app_meta (" +
                    "Key TEXT PRIMARY KEY, Value TEXT)", null);
            }
            _schemaReady = true;
        }
    }

    /// <summary>
    /// 写整行（**全列 upsert**）：宿主把"绑定组（来自扫码会话）+ 计时组
    /// （来自状态机）"合成一行后调本方法——一次写完，两组永远一致，
    /// 不会出现"绑定写了一半、计时是旧的"这种两套账。
    ///
    /// 幂等：同内容重复写无副作用（UPSERT 覆盖同值）。
    /// </summary>
    public void SaveSlot(SlotLiveState state)
    {
        EnsurePrepared();
        lock (_writeGate)
        {
            _db.ExecuteNonQuery(
                "INSERT INTO slot_live_state " +
                "(rack, level, location_code, product_codes, cure_basis, " +
                "resume_prior_minutes, bound_at, load_confirmed_at, phase, " +
                "curing_started_at, planned_minutes, terminated_at, updated_at) " +
                "VALUES (@rack, @level, @loc, @codes, @basis, @prior, @bound, " +
                "@confirmed, @phase, @started, @minutes, @terminated, @now) " +
                "ON CONFLICT(rack, level) DO UPDATE SET " +
                "location_code = excluded.location_code, " +
                "product_codes = excluded.product_codes, " +
                "cure_basis = excluded.cure_basis, " +
                "resume_prior_minutes = excluded.resume_prior_minutes, " +
                "bound_at = excluded.bound_at, " +
                "load_confirmed_at = excluded.load_confirmed_at, " +
                "phase = excluded.phase, " +
                "curing_started_at = excluded.curing_started_at, " +
                "planned_minutes = excluded.planned_minutes, " +
                "terminated_at = excluded.terminated_at, " +
                "updated_at = excluded.updated_at",
                new Dictionary<string, object?>
                {
                    ["@rack"] = state.Rack,
                    ["@level"] = state.Level,
                    ["@loc"] = SlotLocationCode.EncodeInRack(state.Rack, state.Level),
                    ["@codes"] = string.IsNullOrEmpty(state.ProductCodes)
                        ? "[]" : state.ProductCodes,
                    ["@basis"] = state.CureBasis,
                    ["@prior"] = string.IsNullOrEmpty(state.ResumePriorMinutes)
                        ? "{}" : state.ResumePriorMinutes,
                    ["@bound"] = state.BoundAt ?? "",
                    ["@confirmed"] = state.LoadConfirmedAt ?? "",
                    ["@phase"] = state.Phase ?? "",
                    ["@started"] = state.CuringStartedAt ?? "",
                    ["@minutes"] = state.PlannedMinutes < 0 ? 0 : state.PlannedMinutes,
                    ["@terminated"] = state.TerminatedAt ?? "",
                    ["@now"] = FormatTime(DateTimeOffset.Now),
                });
        }
    }

    /// <summary>
    /// 删某库位行（托盘离开 = 该库位此刻在架的东西全没了：绑定与计时一起走）。
    /// 幂等：行不存在返回 false（不算失败）。
    /// </summary>
    public bool DeleteSlot(int rack, int level)
    {
        EnsurePrepared();
        lock (_writeGate)
        {
            int rows = _db.ExecuteNonQuery(
                "DELETE FROM slot_live_state WHERE rack = @rack AND level = @level",
                new Dictionary<string, object?>
                {
                    ["@rack"] = rack,
                    ["@level"] = level,
                });
            return rows > 0;
        }
    }

    /// <summary>读全表（启动恢复用；空表=首次启动/全部离架）。</summary>
    public List<SlotLiveState> LoadAll()
    {
        EnsurePrepared();
        var rows = new List<SlotLiveState>();
        var table = _db.ExecuteDataTable(
            "SELECT rack, level, location_code, product_codes, cure_basis, " +
            "resume_prior_minutes, bound_at, load_confirmed_at, phase, " +
            "curing_started_at, planned_minutes, terminated_at, updated_at " +
            "FROM slot_live_state ORDER BY rack, level", null);
        foreach (System.Data.DataRow r in table.Rows)
            rows.Add(ReadRow(r));
        return rows;
    }

    /// <summary>读某库位行（没有返回 null）。</summary>
    public SlotLiveState? LoadSlot(int rack, int level)
    {
        EnsurePrepared();
        var row = _db.ExecuteDataRow(
            "SELECT rack, level, location_code, product_codes, cure_basis, " +
            "resume_prior_minutes, bound_at, load_confirmed_at, phase, " +
            "curing_started_at, planned_minutes, terminated_at, updated_at " +
            "FROM slot_live_state WHERE rack = @rack AND level = @level",
            new Dictionary<string, object?>
            {
                ["@rack"] = rack,
                ["@level"] = level,
            });
        return row == null ? null : ReadRow(row);
    }

    /// <summary>
    /// 本表总行数（迁移判据：0=空库/全新 → 走老库迁移）。
    /// </summary>
    public int Count()
    {
        EnsurePrepared();
        object? v = _db.ExecuteScalar("SELECT COUNT(1) FROM slot_live_state", null);
        return v == null ? 0 : Convert.ToInt32(v);
    }

    /// <summary>
    /// 老库迁移是否已做过（app_meta 标记）。
    ///
    /// 为什么需要标记：迁移源是"追溯流水里 end_reason=0 的在架行"，而**人工
    /// 解绑**只清运行时绑定、不改追溯历史行（V0.0.125 口径）——那些解绑掉的
    /// 行会一直停在 end_reason=0。若每次启动都无脑迁移，解绑的产品会在重启
    /// 后"复活"成绑定。故迁移**一生只做一次**，之后 slot_live_state 是唯一真源。
    /// </summary>
    public bool IsMigrated()
    {
        EnsurePrepared();
        return _db.GetMeta(MigrationMetaKey) == "1";
    }

    /// <summary>标记老库迁移已做完（之后不再迁移）。</summary>
    public void MarkMigrated()
    {
        EnsurePrepared();
        _db.SetMeta(MigrationMetaKey, "1");
    }

    /// <summary>【V0.0.130】已迁移库的计时起点自愈是否做过（app_meta 标记）。</summary>
    public bool IsStartFixed()
    {
        EnsurePrepared();
        return _db.GetMeta(StartFixMetaKey) == "1";
    }

    /// <summary>【V0.0.130】标记已迁移库的计时起点自愈已做完（之后不再做）。</summary>
    public void MarkStartFixed()
    {
        EnsurePrepared();
        _db.SetMeta(StartFixMetaKey, "1");
    }

    /// <summary>读一行 → 强类型（两处查询共用，避免字段映射分叉）。</summary>
    private static SlotLiveState ReadRow(System.Data.DataRow r) => new()
    {
        Rack = Convert.ToInt32(r["rack"]),
        Level = Convert.ToInt32(r["level"]),
        LocationCode = r["location_code"]?.ToString() ?? "",
        ProductCodes = r["product_codes"]?.ToString() ?? "[]",
        CureBasis = Convert.ToInt32(r["cure_basis"]),
        ResumePriorMinutes = r["resume_prior_minutes"]?.ToString() ?? "{}",
        BoundAt = r["bound_at"]?.ToString() ?? "",
        LoadConfirmedAt = r["load_confirmed_at"]?.ToString() ?? "",
        Phase = r["phase"]?.ToString() ?? "",
        CuringStartedAt = r["curing_started_at"]?.ToString() ?? "",
        PlannedMinutes = Convert.ToInt32(r["planned_minutes"]),
        TerminatedAt = r["terminated_at"]?.ToString() ?? "",
        UpdatedAt = r["updated_at"]?.ToString() ?? "",
    };

    // ---------------- 老库迁移（V0.0.129：追溯流水 → 在架实时态） ----------------

    /// <summary>
    /// 从 slot_product_trace 的**未结束行**（end_reason=0 = 仍在架）按架层
    /// 聚合出在架实时态（老库迁移用；新库不调）。
    ///
    /// 为什么需要：现场 V0.0.128 及更早的版本里，在架态散落在"产品行"上，
    /// 而开计时时刻因为"先托盘后扫码"的顺序永久丢失（curing_started_at 全空）。
    /// 本方法把能捞的**全部**信息捞回来：
    ///   · 产品清单 = 该架层未结束行的 product_sn（按 id 升序 = 扫码顺序）；
    ///   · 绑定时刻 = 该架层最早的 bound_at；
    ///   · 上料确认时刻 = 该架层首个非空 load_confirmed_at（确认是一次动作）；
    ///   · 固化起点 = **最早 bound_at 兜底**（老库没有真实开计时时刻——
    ///     起点偏晚 = 已固化时长偏短 = 放行偏晚 = 安全侧，宁可多固化不可早
    ///     放行）。新数据有真实 curing_started_at，不走这条路。
    ///   · 续接前段 = 该架层各行 prior_cured_minutes（>0 的记入续接字典）。
    ///   · 计划时长 = 由调用方按当前策略解析（老库 planned_minutes 也是 0）。
    ///
    /// 前提：slot_product_trace 表已存在（调用方先 EnsureSchema）。
    /// </summary>
    public List<SlotLiveState> BuildFromTrace(Func<int, int, int>? resolveMinutes)
    {
        EnsurePrepared();
        var rows = new List<SlotLiveState>();
        List<System.Data.DataRow> source;
        try
        {
            source = _db.ExecuteDataTable(
                "SELECT rack, level, location_code, product_sn, bound_at, " +
                "COALESCE(load_confirmed_at,'') AS load_confirmed_at, " +
                "COALESCE(curing_started_at,'') AS curing_started_at, " +
                "prior_cured_minutes " +
                "FROM slot_product_trace WHERE end_reason = 0 ORDER BY id", null).Rows
                .Cast<System.Data.DataRow>().ToList();
        }
        catch
        {
            // 追溯流水表还不存在（首次启动/尚未建表）→ 无可迁移内容，不是错误。
            return rows;
        }
        // 按架层聚合（首次见到该架层时建行，后续行并入）。
        var map = new Dictionary<(int Rack, int Level), SlotLiveState>();
        var codes = new Dictionary<(int Rack, int Level), List<string>>();
        var order = new List<(int Rack, int Level)>();

        foreach (System.Data.DataRow r in source)
        {
            int rack = Convert.ToInt32(r["rack"]);
            int level = Convert.ToInt32(r["level"]);
            string sn = (r["product_sn"]?.ToString() ?? "").Trim();
            if (sn.Length == 0)
                continue;
            string boundAt = r["bound_at"]?.ToString() ?? "";
            string confirmedAt = r["load_confirmed_at"]?.ToString() ?? "";
            string startedAt = r["curing_started_at"]?.ToString() ?? "";
            int prior = Convert.ToInt32(r["prior_cured_minutes"]);
            var key = (rack, level);

            if (!map.TryGetValue(key, out var state))
            {
                state = new SlotLiveState
                {
                    Rack = rack,
                    Level = level,
                    LocationCode = r["location_code"]?.ToString()
                        ?? SlotLocationCode.EncodeInRack(rack, level),
                };
                map[key] = state;
                codes[key] = new List<string>();
                order.Add(key);
            }

            codes[key].Add(sn);
            // 绑定时刻取最早（该架位第一件入架时刻 = 本轮起点候选）。
            if (boundAt.Length > 0 &&
                (state.BoundAt.Length == 0 || string.CompareOrdinal(boundAt, state.BoundAt) < 0))
                state.BoundAt = boundAt;
            // 上料确认时刻取首个非空（确认是一次动作，库位级）。
            if (state.LoadConfirmedAt.Length == 0 && confirmedAt.Length > 0)
                state.LoadConfirmedAt = confirmedAt;
            // 真实开计时时刻（老库通常为空；为空则下面兜底用 BoundAt）。
            if (state.CuringStartedAt.Length == 0 && startedAt.Length > 0)
                state.CuringStartedAt = startedAt;
            if (prior > 0)
            {
                var priorMap = state.ResumePrior;
                priorMap[sn] = prior;
                state.ResumePriorMinutes = JsonSerializer.Serialize(priorMap, JsonOptions);
                // 有续接件 → 库位口径为续接（与 SlotBindingSession 的口径规则一致）。
                state.CureBasis = (int)SlotCureBasis.Resume;
            }
            else if (state.CureBasis == 0)
            {
                state.CureBasis = (int)SlotCureBasis.Fresh;
            }
        }

        foreach (var key in order)
        {
            var state = map[key];
            state.ProductCodes = JsonSerializer.Serialize(codes[key], JsonOptions);
            // 固化起点兜底：老库无真实开计时时刻 → 用最早绑定时刻（安全侧）。
            if (state.CuringStartedAt.Length == 0)
            {
                state.CuringStartedAt = state.BoundAt;
                state.Phase = state.BoundAt.Length > 0 ? nameof(SlotPhase.Curing) : "";
            }
            else
            {
                state.Phase = nameof(SlotPhase.Curing);
            }
            if (state.Phase == nameof(SlotPhase.Curing))
            {
                // 计划时长：老库 planned_minutes 也是 0 → 按当前策略解析。
                int minutes = resolveMinutes?.Invoke(state.Rack, state.Level) ?? 0;
                state.PlannedMinutes = minutes > 0 ? minutes : 0;
            }
            rows.Add(state);
        }
        return rows;
    }

    // ---------------- JSON 文本 ⇄ 强类型 ----------------

    /// <summary>产品 SN 清单 JSON 文本 → 列表（解析失败回空列表，绝不抛）。</summary>
    public static List<string> ParseProductCodes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new List<string>();
        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json, JsonOptions);
            if (list == null)
                return new List<string>();
            list.RemoveAll(string.IsNullOrWhiteSpace);
            return list;
        }
        catch
        {
            return new List<string>();   // 手改坏的文件/库不崩流程
        }
    }

    /// <summary>续接前段分钟 JSON 文本 → 字典（解析失败回空字典，绝不抛）。</summary>
    public static Dictionary<string, int> ParseResumePrior(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, int>();
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, int>>(json, JsonOptions);
            return dict ?? new Dictionary<string, int>();
        }
        catch
        {
            return new Dictionary<string, int>();
        }
    }

    /// <summary>时间格式（与 slot_product_trace 一致：yyyy-MM-dd HH:mm:ss，字典序=时间序）。</summary>
    public static string FormatTime(DateTimeOffset? at) =>
        at.HasValue ? at.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "";

    /// <summary>时间文本 → 时间点（解析不了回 null——调用方按"无此时刻"处理）。</summary>
    public static DateTimeOffset? ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return DateTimeOffset.TryParse(text, out var at) ? at : null;
    }
}
