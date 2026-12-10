// =========================================================================
// MesPostingProfile：整线过账"配置驱动"映射模型（通用，换项目只改 JSON）
//
// 干什么：把「哪个工站的哪个触发字」→「往哪个 MES 接口的哪个字段填什么值」
//   表达成一份可编辑的 JSON（config\mes_posting.json），程序不写死任何
//   线体/工站/参数项。现场换线、加线、改 PRA_CODE、改地址、改拼接口径，
//   只改这份文件，代码零改动。
//
// 三层结构（自顶向下）：
//   MesPostingProfile  根：开关 / 默认值 / 任务列表
//     └ MesPostingTask 任务：一台机台(StationIndex) + 一个开始触发字(Switch)
//        + 可选结束触发字(SwitchStop) + 一组上报项(Items)
//          └ MesPostingItem 上报项：目标接口(Api) + 目标字段(Field) + 取值(Value)
//
// 为什么这么设计（对 K 列 43 项做过的推演）：
//   ① DMC/条码、数值、时间、判定、批次——本质都是"某个字段 = 某个来源的值"，
//      所以统一成 Item(Field, Value)，不按业务类型写死分支；
//   ② 0027 是"一参一条"，0030/0031/0032 是"一件一盘"，0033 是"一件一条 NG"——
//      由 Engine 按 Api 自动决定组包形态，模型层不关心；
//   ③ 同字段多个 Item 自动按分隔符拼接（BC_NO=blackcover;FPCALH;FPCARH，
//      对应 §9-④ 待确认项：现场改 Defaults.CodeSeparator 或删项即可）。
//
// 怎么改：新增能力 = Item 加 ValueSpec.Source 分支（见 MesPostingEngine 取值处）
//   + 本文件加对应属性 + 默认预置补一条；不要为某个具体项目加专用字段。
// =========================================================================

namespace CureLine.Core.Mes.Posting;

/// <summary>
/// 任务执行归属（见 MesPostingTask.Owner）：现场 6 条网线里 4 条装配线体归程序②，
/// 2 套固化架归程序①（固化程控）；映射表把 6 条都列出来，界面才看得见全貌。
/// </summary>
public static class PostingOwner
{
    public const string CimGateway = "CimGateway";
    public const string CureStation = "CureStation";

    public static string Norm(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "curestation" or "cure" or "固化" or "固化架" or "程序1" or "程序①" => CureStation,
        _ => CimGateway,
    };

    public static bool IsThisApp(string? owner) =>
        Norm(owner) == CimGateway;
}

/// <summary>
/// 取值来源（Item 的值从哪里来）。字符串形式落 JSON，现场手填好读；
/// Engine 用 NormSource 容错（大小写/别名都认，非法值按 Fixed 兜底）。
/// </summary>
public static class PostingValueSource
{
    /// <summary>固定值：Value 字段直接给（如 PLANT、ACTION=I、CHECK_RESULT=0）。</summary>
    public const string Fixed = "Fixed";

    /// <summary>共用参数记忆：Field 指定 RC_NO/PT_NO/EMP_NO/PLANT 等（MesParamStore）。</summary>
    public const string Param = "Param";

    /// <summary>机台 16 位整数寄存器：Address 读值 × Scale，按 Digits 格式化。</summary>
    public const string PlcInt = "PlcInt";

    /// <summary>机台 32 位浮点寄存器（2 个寄存器 IEEE754）：Address 读值 × Scale。</summary>
    public const string PlcReal = "PlcReal";

    /// <summary>机台字符串寄存器：Address + Length（长度按寄存器数，缺省 40）。</summary>
    public const string PlcString = "PlcString";

    /// <summary>上位机计时：OnSwitch 起表、OnSwitchStop 结算，Unit=Second/Minute。</summary>
    public const string Timer = "Timer";

    /// <summary>当前时间：Format 指定格式（缺省取 Defaults.DateTimeFormat）。</summary>
    public const string Now = "Now";

    /// <summary>规范化来源名（容错现场手填；未知按 Fixed）。</summary>
    public static string Norm(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "fixed" or "常量" or "固定" => Fixed,
        "param" or "参数" => Param,
        "plcint" or "plc_int" or "整数" => PlcInt,
        "plcreal" or "plc_real" or "浮点" or "real" => PlcReal,
        "plcstring" or "plc_string" or "字符串" or "string" => PlcString,
        "timer" or "计时" => Timer,
        "now" or "时间" or "当前时间" => Now,
        _ => Fixed,
    };
}

/// <summary>触发时机（Item 在任务的哪个边沿执行）。</summary>
public static class PostingWhen
{
    /// <summary>开始触发字命中（进站、开始计时、开始采集）。</summary>
    public const string OnSwitch = "OnSwitch";

    /// <summary>结束触发字命中（出站、计时结算、采集收尾）。</summary>
    public const string OnSwitchStop = "OnSwitchStop";

    /// <summary>判定为 NG 时（CHECK_RESULT=1）额外发的不良明细（0033）。</summary>
    public const string OnNg = "OnNg";

    /// <summary>每个时机都带（如 0030 的 BC_NO 进站/出站都要报）。</summary>
    public const string Always = "Always";

    public static string Norm(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "onswitch" or "start" or "开始" or "进站" => OnSwitch,
        "onswitchstop" or "stop" or "结束" or "出站" => OnSwitchStop,
        "onng" or "ng" or "不良" => OnNg,
        "always" or "all" or "总是" or "全部" => Always,
        _ => OnSwitch,
    };

    /// <summary>本时机是否执行该 When 的项（Always 对所有时机生效；OnNg 只对 NG）。</summary>
    public static bool Applies(string itemWhen, string tickingWhen) =>
        itemWhen == Always || itemWhen == tickingWhen;
}

/// <summary>
/// 取值描述：一个上报字段的值从哪来、怎么换算。
/// 只放"通用能力"字段，不为某个项目加专用项——新数据源应该加 Source 分支。
/// </summary>
public sealed class PostingValueSpec
{
    /// <summary>来源（PostingValueSource 之一；缺省 Fixed）。</summary>
    public string Source { get; set; } = PostingValueSource.Fixed;

    /// <summary>固定值（Source=Fixed 时用）。例 "3100"、"I"、"0"。</summary>
    public string Value { get; set; } = "";

    /// <summary>共用参数字段名（Source=Param 时用）。例 "RC_NO"/"EMP_NO"/"PLANT"。</summary>
    public string Field { get; set; } = "";

    /// <summary>机台寄存器地址（Source=Plc* 时用）。例 "R13120"、"D30010"。</summary>
    public string Address { get; set; } = "";

    /// <summary>字符串寄存器长度（Source=PlcString 时用，寄存器字数；缺省 40=80 字节）。</summary>
    public int Length { get; set; } = 40;

    /// <summary>换算系数（Source=PlcInt/PlcReal）：显示值 = 原值 × Scale。缺省 1。</summary>
    public double Scale { get; set; } = 1;

    /// <summary>保留小数位（0=整数不带小数点；用于 PRA_Value 文本化口径）。</summary>
    public int Digits { get; set; } = 0;

    /// <summary>计时单位（Source=Timer）：Second=秒 / Minute=分钟。缺省 Second。</summary>
    public string Unit { get; set; } = "Second";

    /// <summary>时间格式（Source=Now）：留空取 Defaults.DateTimeFormat。</summary>
    public string Format { get; set; } = "";
}

/// <summary>
/// 一个上报项：把 Value 填到「Api 接口的 Field 字段」。
/// 0027 用 PraCode 区分参数；0033 用字段名区分明细列（BOARD_SN/ERR_NO/SCR_ACTUAL…）。
/// </summary>
public sealed class MesPostingItem
{
    /// <summary>中文项名（日志与追溯用，可不填）。例 "涂胶时长"。</summary>
    public string Key { get; set; } = "";

    /// <summary>目标接口：API0027/0028/0030/0031/0032/0033（大小写不敏感，内部规范为大写）。</summary>
    public string Api { get; set; } = "API0027";

    /// <summary>触发时机（PostingWhen 之一）。缺省 OnSwitch。</summary>
    public string When { get; set; } = PostingWhen.OnSwitch;

    /// <summary>参数编号（仅 API0027/0028 用；由生技给编号表，现场填）。</summary>
    public string PraCode { get; set; } = "";

    /// <summary>
    /// 目标字段名（0030/0031/0032/0033 用）：如 BC_NO / CHECK_RESULT / ACTION /
    /// BOARD_SN / ERR_NO。0027 不需要（参数由 PraCode 表达）。
    /// </summary>
    public string Field { get; set; } = "";

    /// <summary>取值来源与换算。</summary>
    public PostingValueSpec Value { get; set; } = new();
}

/// <summary>
/// 一个过账任务 = 一台机台上的一个工站（或一个工序）的一次上报。
/// 开始触发字命中 → 执行 When=OnSwitch 的项；结束触发字命中 → 执行 OnSwitchStop
/// 的项；判定 NG → 追加执行 OnNg 的项（只对 0033 有意义）。
/// </summary>
public sealed class MesPostingTask
{
    /// <summary>任务唯一标识（校验用；建议 "线-OP-工序"，如 "A-OP10-UV"）。</summary>
    public string Id { get; set; } = "";

    /// <summary>中文任务名（日志/界面用）。</summary>
    public string Name { get; set; } = "";

    /// <summary>物理机台槽位 0..7（对应 [setting] StationUse/StationIp 的第 N+1 台）。</summary>
    public int StationIndex { get; set; } = -1;

    /// <summary>开始触发字地址（PLC 置 1 请求上报；Engine 处理后清 0）。空=不启用主触发。</summary>
    public string Switch { get; set; } = "";

    /// <summary>结束触发字地址（可选；计时结算/出站用）。空=无结束动作。</summary>
    public string SwitchStop { get; set; } = "";

    /// <summary>机台编号（空=取 Defaults/共用参数）。</summary>
    public string MacNo { get; set; } = "";

    /// <summary>机台位置号（空=取 Defaults/共用参数）。</summary>
    public string MacLocNo { get; set; } = "";

    /// <summary>途程单号（空=取 Defaults/共用参数 RC_NO）。</summary>
    public string RcNo { get; set; } = "";

    /// <summary>制程代码（空=取 Defaults/共用参数 PT_NO）。</summary>
    public string PtNo { get; set; } = "";

    /// <summary>线别（0033 LINE_NO；空=取 Defaults）。例 "A"/"B"/"C"/"ASM"。</summary>
    public string LineNo { get; set; } = "";

    /// <summary>
    /// 线体显示名（界面用，如 "Offline-A" / "固化架(A线)"）。
    /// 一个线体可以拆成多个任务（多个 OP），按本字段分组展示。
    /// </summary>
    public string LineName { get; set; } = "";

    /// <summary>
    /// 执行归属（V0.0.115）：
    ///   CimGateway（缺省）= 本程序（程序②）执行；
    ///   CureStation = 固化程控（程序①）执行，本程序**只展示不执行**
    ///     （现场 6 条网线里两套固化架归固化程控，映射表也要列出来才看得见全貌）。
    /// 引擎只调度本程序归属的任务，其余按"只读展示"处理。
    /// </summary>
    public string Owner { get; set; } = PostingOwner.CimGateway;

    /// <summary>上报项清单。</summary>
    public List<MesPostingItem> Items { get; set; } = new();

    /// <summary>是否可直接被引擎调度（有触发字且有项）。派生值，不落 JSON。</summary>
    [Newtonsoft.Json.JsonIgnore]
    public bool IsRunnable =>
        StationIndex is >= 0 and < 8 &&
        (!string.IsNullOrWhiteSpace(Switch) || !string.IsNullOrWhiteSpace(SwitchStop)) &&
        Items.Count > 0;
}

/// <summary>
/// 默认值：多个任务共用的静态口径（PLANT、途程/制程、时间格式、条码分隔符）。
/// 任务级配置非空时优先，空则回落这里，再空则回落 MesParamStore 记忆值。
/// </summary>
public sealed class MesPostingDefaults
{
    /// <summary>厂别（API 必填）：苏州 3100 / 马二 6500 / 马三 6000。</summary>
    public string Plant { get; set; } = "";

    /// <summary>途程单号。</summary>
    public string RcNo { get; set; } = "";

    /// <summary>制程代码。</summary>
    public string PtNo { get; set; } = "";

    /// <summary>操作人工号。</summary>
    public string EmpNo { get; set; } = "";

    /// <summary>线别（仅 0033 用）。</summary>
    public string LineNo { get; set; } = "";

    /// <summary>班别 D/N（仅 0033 用）。</summary>
    public string Shift { get; set; } = "";

    /// <summary>时间格式（Now 来源缺 Format 时用；也是 Collect_Datetime 口径）。</summary>
    public string DateTimeFormat { get; set; } = "yyyy-MM-dd HH:mm:ss.fff";

    /// <summary>同字段多值拼接分隔符（BC_NO=blackcover;FPCALH;FPCARH 的 ";"）。</summary>
    public string CodeSeparator { get; set; } = ";";

    /// <summary>
    /// 判定 NG 时是否抑制 0030/0031/0032（只发 0033 不良明细）。
    /// false（缺省）= 仍报进出站（板进出照样要记账，CHECK_RESULT=1 表达 NG）；
    /// true = 按需求文档"NG 只走 0033、不再发 0030"的严格口径（现场可改）。
    /// </summary>
    public bool NgSuppressBoard { get; set; }
}

/// <summary>整线过账映射表根对象（config\mes_posting.json）。</summary>
public sealed class MesPostingProfile
{
    /// <summary>配置版本（仅记录，便于现场对版本）。</summary>
    public string Version { get; set; } = "1";

    /// <summary>总开关：false=引擎不轮询（只保留文件，现场随时开）。</summary>
    public bool Enabled { get; set; }

    /// <summary>轮询周期 ms（读触发字的间隔；50~5000 钳制，缺省 200）。</summary>
    public int CycleMs { get; set; } = 200;

    /// <summary>默认值。</summary>
    public MesPostingDefaults Defaults { get; set; } = new();

    /// <summary>任务清单（线体/工站动态增删都在这里；台数不设上限）。</summary>
    public List<MesPostingTask> Tasks { get; set; } = new();

    /// <summary>规范化：Api 转大写、When/Source 归一、去空任务、CycleMs 钳制。</summary>
    public void Normalize()
    {
        CycleMs = Math.Clamp(CycleMs, 50, 5000);
        Defaults ??= new MesPostingDefaults();
        Tasks ??= new List<MesPostingTask>();
        foreach (var t in Tasks)
        {
            t.Id = (t.Id ?? "").Trim();
            t.Switch = (t.Switch ?? "").Trim();
            t.SwitchStop = (t.SwitchStop ?? "").Trim();
            t.LineName = (t.LineName ?? "").Trim();
            t.Owner = PostingOwner.Norm(t.Owner);
            t.Items ??= new List<MesPostingItem>();
            foreach (var it in t.Items)
            {
                it.Api = (it.Api ?? "").Trim().ToUpperInvariant();
                it.When = PostingWhen.Norm(it.When);
                it.Field = (it.Field ?? "").Trim();
                it.PraCode = (it.PraCode ?? "").Trim();
                it.Value ??= new PostingValueSpec();
                it.Value.Source = PostingValueSource.Norm(it.Value.Source);
                it.Value.Address = (it.Value.Address ?? "").Trim();
                if (it.Value.Length <= 0)
                    it.Value.Length = 40;
                if (it.Value.Scale == 0)
                    it.Value.Scale = 1;
            }
            t.Items.RemoveAll(it => string.IsNullOrWhiteSpace(it.Field) &&
                                    string.IsNullOrWhiteSpace(it.PraCode) &&
                                    it.Value.Source == PostingValueSource.Fixed &&
                                    string.IsNullOrEmpty(it.Value.Value));
        }
    }
}

/// <summary>
/// 配置校验器：把"配错了但程序不会崩"的隐患在加载时挑出来（写进日志/界面），
/// 引擎只调度通过基本校验的任务——坏任务跳过而不是静默不发。
/// 返回的每条 issue 都是给人看的中文，可直接显示在配置页/日志窗。
/// </summary>
public static class MesPostingProfileValidator
{
    public static List<string> Validate(MesPostingProfile? p)
    {
        var issues = new List<string>();
        if (p == null)
        {
            issues.Add("映射表为空（config\\mes_posting.json 解析失败）");
            return issues;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var switches = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var t in p.Tasks)
        {
            string tag = string.IsNullOrWhiteSpace(t.Id) ? "(未命名任务)" : t.Id;
            bool owned = PostingOwner.IsThisApp(t.Owner);

            if (string.IsNullOrWhiteSpace(t.Id))
                issues.Add($"任务缺少 Id：{tag}");
            else if (!ids.Add(t.Id))
                issues.Add($"任务 Id 重复：{t.Id}");

            if (t.StationIndex is < 0 or > 7)
                issues.Add($"{tag}：StationIndex 必须在 0~7（当前 {t.StationIndex}）");

            // 归固化程控（程序①）的任务只做展示：它的 IO 是固化架点表、不经本程序
            // 的 Modbus 通道，触发字/地址/接口校验一律不适用（别误报一堆）。
            if (!owned)
                continue;

            if (string.IsNullOrWhiteSpace(t.Switch) && string.IsNullOrWhiteSpace(t.SwitchStop))
                issues.Add($"{tag}：开始/结束触发字都为空，任务不会被执行");

            foreach (var (addr, kind) in new[]
                     {
                         (t.Switch, "开始"), (t.SwitchStop, "结束"),
                     })
            {
                if (string.IsNullOrWhiteSpace(addr))
                    continue;
                if (switches.TryGetValue(addr, out string? owner))
                    issues.Add($"触发字冲突：{addr} 同时被 {owner} 与 {tag} 使用（{kind}触发）");
                else
                    switches[addr] = tag;
            }

            if (t.Items.Count == 0)
                issues.Add($"{tag}：没有任何上报项");

            foreach (var it in t.Items)
            {
                string itemTag = $"{tag}/{it.Key}".TrimEnd('/');
                if (string.IsNullOrEmpty(it.Api) || !MesConfig.ApiCodes.Contains(it.Api))
                    issues.Add($"{itemTag}：Api 非法（{it.Api}），应为 API0027/0028/0030/0031/0032/0033");

                if (it.Api is "API0027" or "API0028")
                {
                    if (string.IsNullOrWhiteSpace(it.PraCode))
                        issues.Add($"{itemTag}：{it.Api} 必须配 PraCode（生技编号表）");
                }
                else if (string.IsNullOrWhiteSpace(it.Field))
                {
                    issues.Add($"{itemTag}：{it.Api} 必须配 Field（如 BC_NO/CHECK_RESULT）");
                }

                switch (it.Value.Source)
                {
                    case PostingValueSource.PlcInt:
                    case PostingValueSource.PlcReal:
                    case PostingValueSource.PlcString:
                        if (string.IsNullOrWhiteSpace(it.Value.Address))
                            issues.Add($"{itemTag}：来源 {it.Value.Source} 必须配 Address");
                        break;
                    case PostingValueSource.Param:
                        if (string.IsNullOrWhiteSpace(it.Value.Field))
                            issues.Add($"{itemTag}：来源 Param 必须配 Field");
                        break;
                }
            }
        }
        return issues;
    }
}
