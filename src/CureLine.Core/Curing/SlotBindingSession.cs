// =========================================================================
// SlotBindingSession：扫码绑定会话（扫库位码 → 扫产品码（可多个）→ 再扫库位码=上料结束）
//
// 干什么：把扫码枪扫到的字符串按"上料工序"解释成业务动作，并维护"当前
//   正在等哪一段"的状态：
//     ① 空闲（WaitingLocation）：扫到的必须是库位码（A01~J12），否则报错不前进；
//        扫到库位码 = **开始该库位的上料**（清掉上一轮的产品绑定）。
//     ② 已扫库位（WaitingProduct）：扫到的当作产品条码 → **追加**进该库位的
//        产品清单（一个库位可以放多个产品，逐个扫）；此阶段若扫到
//        · 同一个库位码 → **上料结束**（二次确认，LoadConfirmed=true）；
//        · 另一个库位码 → **拦截**（V0.0.99 防呆）：上一个库的绑定流程还没
//          结束，必须先二次扫它结束——中途换库位会让两边的上料流程同时悬着，
//          操作员自己也说不清刚才那盘扫码算不算数。
//
// 为什么没有"等多久自动放弃"（V0.0.99 用户拍板）：上料结束的唯一信号就是
//   **二次扫同一个库位码**。现场节奏由操作员自己掌握，不引入"扫到一半被
//   超时打断"的新坑；确实要放弃时点【取消】。
//
// 放回再加工产品（V0.0.99，续接固化；V0.0.125 收窄原库位禁回）：
//   中途取出的产品再加工完放回来时，本类负责三件事：
//     ① **原库位本轮未结束才禁止放回原库位**——判据=状态机
//        `originSlotBusyProvider`（宿主注入 IsSlotCuringRunActive：Curing/Done/
//        Terminated=同一盘已开计时且托盘未离开）。同一盘还在固化时把中途取出的
//        产品塞回原库位会与同盘其他产品的固化时长对不上 → 拦截；
//        原库位已离架空闲、或新一轮托盘刚放上（WaitingGate，未开计时）→ 同一
//        产品允许放回同一格位，按"放到新库位"走下面的口径确认（弹窗文案据
//        `SlotReloadPrompt.IsOriginLocation` 改口）。
//        【为什么改】旧口径对原库位"终身禁回"：只要产品在待放回台账里（报警确认
//        取出补扫后登记），放回原库位永远在①被拦、走不到 AddBound；而台账只在
//        AddBound 成功后才清——放回原库位永远到不了 AddBound，形成死锁（现场
//        "拿出后怎么也无法重复放入该库位"的根因，V0.0.125 用户现场实测）。
//     ② 放到库位（含原库位新一轮）、且该库位本轮还没有定档口径时，弹窗问操作员：
//        接着之前固化的时长继续固化（累计达标：之前已固化 8h + 计划 24h → 本盘
//        只需再固化 16h 即放行，累计 = 计划），还是完全重新开始固化；
//     ③ **禁止混装**：同一库位本轮的固化口径（全新 / 续接）由第一个产品
//        定档，后来者口径不同直接拦截——口径不同 = 同库位产品的固化时长
//        不统一，违反现场红线。
//
// 人工解绑（V0.0.125，管理员+ 绑定管理窗调用）：
//   · RemoveProduct：从某库位绑定清单移除一件产品（误扫纠正；在制库位也允许），
//     只清运行期绑定/续接前段字典，剩余产品重算库位口径；
//   · ClearSlot：整盘清空某库位本轮绑定——**在制库位禁止**（只能逐件移除），
//     空闲库位可清空并落盘；
//   两者都不动状态机相位/计时/计划，不删追溯库历史行（历史事实不可抹），
//   每次操作落一行日志（由宿主 log 注入）并经 Changed 通知刷新。
//
// 外部依赖由宿主注入（Core 不碰 UI / DB）：
//   · takeOutLookup：查该产品有没有"中途取出"履历（含原库位与累计已固化分钟）；
//   · resumeDecider：弹窗问操作员要哪个口径；
//   · slotOccupiedProvider：查该库位是否"托盘在架且已进入固化流程"（计时中/
//     已放行待取/已终止）——往这样的库位再添新产品会破坏固化时间统一 → 拦截。
//
// 线程约定：全部方法在 UI 线程调用（扫码事件由服务层封送后进；宿主弹窗也在这
//   一层）。状态机在后台线程读"上料是否做完"（报警抑制闸），故本类所有
//   _map 访问都经 _gate 锁保护（锁很短，读多写少）。
// 怎么改：新增扫码段（如"先扫工单码"）= 在 Handle 前加一段状态 + Phase 枚举
//   绑定落库由 SlotChanged 边沿统一出口（宿主写 SQLite slot_live_state）。
// =========================================================================

using CureLine.Core.Data;

namespace CureLine.Core.Curing;

/// <summary>扫码会话所处阶段（UI 状态点/文案据此切换）。</summary>
public enum SlotBindingPhase
{
    /// <summary>空闲：等待扫库位码。</summary>
    WaitingLocation,

    /// <summary>已扫库位：等待扫产品条码（可扫多个），再扫同库位码=上料结束。</summary>
    WaitingProduct,
}

/// <summary>
/// 人工解绑结果（管理员+ 绑定管理窗用；Core 判定，宿主只按结果给提示）。
/// </summary>
public enum SlotUnbindResult
{
    /// <summary>该库位/该产品不在绑定簿里（已被托盘离开清掉或重复操作）。</summary>
    NotFound,

    /// <summary>已解除并落盘（只清运行期绑定，不动状态机，不删追溯历史）。</summary>
    Removed,

    /// <summary>
    /// 在制库位禁止整盘清空（托盘在架且已进入固化流程：等门控/计时中/待取件/已终止）——
    /// 整盘清空会让后续扫码把同盘当新一轮重新绑定，绕过"同库位固化时间统一"红线；
    /// 在制库位只允许逐件移除误扫产品（RemoveProduct）。
    /// </summary>
    BlockedOccupied,
}

/// <summary>一次扫码的处理结果类别（日志/提示语分档，测试断言依据）。</summary>
public enum ScanOutcomeKind
{
    /// <summary>空串/纯空白，直接忽略。</summary>
    Ignored,

    /// <summary>等待库位码阶段扫到非库位码（不是 A01~J12 形态）——保留原位，提示重扫。</summary>
    InvalidLocation,

    /// <summary>库位码被接受，该库位开始上料（上一轮绑定被清掉）。</summary>
    LocationAccepted,

    /// <summary>上一个库位的绑定流程还没结束就扫了别的库位码——拦截并提示先结束上一个。</summary>
    LocationFlowNotFinished,

    /// <summary>该库位托盘在架且已进入固化流程，不允许再往里添新产品——拦截。</summary>
    SlotOccupiedBlocked,

    /// <summary>产品条码已绑定（追加进该库位的产品清单）。</summary>
    ProductBound,

    /// <summary>同一库位重复扫同一 SN——不重复入库，只提示。</summary>
    DuplicateProduct,

    /// <summary>再次扫到同一个库位码——上料结束（二次确认）。</summary>
    LoadConfirmed,

    /// <summary>
    /// 该产品是中途从**本库位**取出的、且原库位本轮固化尚未结束（Curing/Done/Terminated）
    /// ——禁止放回原库位（须换其他空库位；等原库位离架空闲后可放回）。
    /// </summary>
    ReturnToOriginBlocked,

    /// <summary>该库位本轮已定档一种固化口径，本产品口径与之冲突（混装）——拦截。</summary>
    CureBasisConflict,

    /// <summary>
    /// 放回件在"固化时长口径"确认窗点了【取消】——操作员主动放弃，不绑定。
    /// 与红线拦截不同：提示用 3 秒轻浮层即可，不弹"扫码被拦截"窗（V0.0.100）。
    /// </summary>
    ReloadCancelled,
}

/// <summary>扫码处理结果（Message 可直接显示/记日志；架层与产品码供调用方回填 UI）。</summary>
public sealed record ScanOutcome(
    ScanOutcomeKind Kind,
    string Message,
    int Rack = 0,
    int Level = 0,
    string ProductCode = "");

/// <summary>
/// 扫码绑定会话（见文件头注释）。生命周期与主窗一致；
/// <see cref="Changed"/> 在每次阶段/绑定变化后触发（UI 线程）。
/// </summary>
public sealed class SlotBindingSession
{
    /// <summary>状态锁：_map 被 UI 线程写、被状态机后台线程读（报警抑制闸）。</summary>
    private readonly object _gate = new();

    /// <summary>内存绑定表（键=全局架号×层号；与数据库实时态同源）。</summary>
    private readonly Dictionary<(int Rack, int Level), SlotBindingRecord> _map = new();

    /// <summary>取当前时间（测试注入假时钟；缺省真实墙钟）。</summary>
    private readonly Func<DateTimeOffset> _clock;


    /// <summary>会话日志出口（缺省静默——MainViewModel 注入 LocalLogService）。</summary>
    private readonly Action<string>? _log;

    /// <summary>
    /// 查产品的"中途取出"履历（宿主注入；返回 null=该产品当前没有待放回状态，
    /// 按全新件处理）。履历含原库位与累计已固化分钟——放回原库位拦截与续接
    /// 口径确认都要用它。
    /// </summary>
    private readonly Func<string, SlotTakeOutInfo?>? _takeOutLookup;

    /// <summary>
    /// 弹窗问操作员：续接产品放新库位时，固化时长按哪个口径算（宿主注入，
    /// 内部弹窗；返回 Cancel=本次不放这个产品）。
    /// </summary>
    private readonly Func<SlotReloadPrompt, SlotReloadChoice>? _resumeDecider;

    /// <summary>
    /// 查该库位是否"托盘在架且已进入固化流程"（宿主注入=读状态机；null=恒否）。
    /// 干什么用：往这样的库位再添新产品 → 同库位产品的固化起点不同、时间
    /// 不统一 → 拦截；清空整盘绑定同样不许（见 ClearSlot）。
    /// </summary>
    private readonly Func<int, int, bool>? _slotOccupiedProvider;

    /// <summary>
    /// 查该库位本轮固化是否"已开计时且托盘未离开"（Curing/Done/Terminated；
    /// 宿主注入=状态机 IsSlotCuringRunActive；null=恒否=Core 独立/测试缺省）。
    /// 干什么用：放回件"原库位禁回"的判据——只有同一盘还没结束才拦；原库位
    /// 空闲或 WaitingGate（新一轮托盘已放上）时允许放回并走口径确认。
    /// </summary>
    private readonly Func<int, int, bool>? _originSlotBusyProvider;

    /// <summary>本次会话变化通知（阶段切换/绑定增删后；UI 线程）。</summary>
    public event Action? Changed;

    /// <summary>
    /// 某库位绑定内容变化的边沿（参数=架、层）。宿主据此把该库位的绑定
    /// 组与状态机计时组合成一行写 SQLite（slot_live_state）——V0.0.129 起
    /// 绑定真源在数据库，本类不再自己写任何文件。
    ///
    /// 为什么抛边沿不抛全量：全量要宿主再实现一遍遍历与合成（两套口径），
    /// 边沿 + 宿主回读 = 单一合成点。绑定组与计时组分列写，互不覆盖。
    ///
    /// 【红线】UI 线程触发（扫码事件经封送后进来）——宿主处理器**禁止**
    /// 同步回调会话公共方法（重入死锁），只做轻量投递（写库放后台任务）。
    /// </summary>
    public event Action<int, int>? SlotChanged;

    /// <summary>
    /// 产品绑定边沿（新增一件产品；参数=架、层、SN、续接前段已固化分钟）。
    /// 宿主据此写追溯库（一个 SN 一行流水）——本类只管内存事实，落库由宿主做
    /// （Core 不碰 DB）。
    /// </summary>
    public event Action<int, int, string, int>? ProductBound;

    /// <summary>
    /// 上料确认边沿（二次扫同库位码=上料结束；参数=架、层）。宿主据此给
    /// 追溯库盖"上料确认时刻"，并把该库位从"报警抑制"名单里放出来。
    /// </summary>
    public event Action<int, int>? LoadConfirmed;

    /// <summary>当前阶段。</summary>
    public SlotBindingPhase Phase { get; private set; } = SlotBindingPhase.WaitingLocation;

    /// <summary>当前待绑产品码的库位架号（Phase=WaitingProduct 时有效，否则 0）。</summary>
    public int PendingRack { get; private set; }

    /// <summary>当前待绑产品码的库位层号（Phase=WaitingProduct 时有效，否则 0）。</summary>
    public int PendingLevel { get; private set; }

    /// <summary>当前待绑库位显示码（"A01"；空闲时为空串）。</summary>
    public string PendingLocationCode => Phase == SlotBindingPhase.WaitingProduct
        ? SlotLocationCode.EncodeInRack(PendingRack, PendingLevel)
        : "";

    /// <summary>UI 指引文案（统计条扫码胶囊直接显示）。</summary>
    public string Prompt => Phase == SlotBindingPhase.WaitingProduct
        ? $"{PendingLocationCode} 待扫产品码（扫完再扫一次库位码结束上料）"
        : "请扫库位码";

    /// <summary>已绑定的库位数（诊断/状态卡用；一个库位可有多个产品）。</summary>
    public int Count { get { lock (_gate) return _map.Count; } }

    /// <summary>已绑定的产品总件数（跨库位合计；诊断用）。</summary>
    public int TotalProductCount { get { lock (_gate) return _map.Values.Sum(r => r.ProductCodes.Count); } }

    /// <summary>
    /// 构造会话（**空会话**）。
    ///
    /// 为什么构造不吃绑定簿：V0.0.129 起绑定真源在 SQLite，DB 读取必须后台
    /// 线程（铁律 2），而本类的方法都在 UI 线程——启动时先建空会话，DB
    /// 读完后调 <see cref="RestoreFrom"/> 灌入。
    /// </summary>
    /// <param name="clock">时间源（测试注入假时钟；缺省 DateTimeOffset.Now）。</param>
    /// <param name="log">日志委托（缺省静默）。</param>
    /// <param name="takeOutLookup">
    /// 查产品的中途取出履历（缺省 null=一律当全新件处理——Core 独立可用，
    /// 现场由宿主注入追溯库台账）。
    /// </param>
    /// <param name="resumeDecider">
    /// 续接口径确认弹窗（缺省 null=不放续接件，等同"取消"）。
    /// </param>
    /// <param name="slotOccupiedProvider">
    /// 查库位是否托盘在架且已进入固化流程（缺省 null=恒否）。
    /// </param>
    /// <param name="originSlotBusyProvider">
    /// 查原库位本轮固化是否已开计时且托盘未离开（缺省 null=恒否——Core 独立/
    /// 测试缺省下允许放回原库位并走口径确认；现场由宿主注入状态机
    /// IsSlotCuringRunActive，只在同一盘未结束时拦原库位）。
    /// </param>
    public SlotBindingSession(
        Func<DateTimeOffset>? clock = null,
        Action<string>? log = null,
        Func<string, SlotTakeOutInfo?>? takeOutLookup = null,
        Func<SlotReloadPrompt, SlotReloadChoice>? resumeDecider = null,
        Func<int, int, bool>? slotOccupiedProvider = null,
        Func<int, int, bool>? originSlotBusyProvider = null)
    {
        _clock = clock ?? (() => DateTimeOffset.Now);

        _log = log;
        _takeOutLookup = takeOutLookup;
        _resumeDecider = resumeDecider;
        _slotOccupiedProvider = slotOccupiedProvider;
        _originSlotBusyProvider = originSlotBusyProvider;
    }

    /// <summary>
    /// 恢复绑定（启动时从 SQLite 读回在架绑定用；V0.0.129）。
    ///
    /// 合并语义（不是覆盖）：**已在会话里的库位不覆盖**——恢复与操作员
    /// 扫码可能撞车（恢复途中操作员已扫了同一库位），以会话里更新的为准，
    /// 避免恢复把操作员刚扫的绑定覆盖掉。
    ///
    /// 只恢复有产品清单的记录（空绑定=没绑产品，恢复它没有意义）。
    /// </summary>
    public void RestoreFrom(SlotBindingBook book)
    {
        int restored = 0;
        lock (_gate)
        {
            foreach (var record in book.Bindings)
            {
                if (record.Rack < 1 || record.Level < 1)
                    continue;
                if (record.ProductCodes == null || record.ProductCodes.Count == 0)
                    continue;
                if (_map.ContainsKey((record.Rack, record.Level)))
                    continue;   // 已有更新的绑定 → 不覆盖
                var copy = Clone(record);
                copy.ProductCodes.RemoveAll(string.IsNullOrWhiteSpace);
                copy.ResumePriorMinutes ??= new Dictionary<string, int>();
                if (copy.ResumePriorMinutes.Count > 0)
                    copy.CureBasis = SlotCureBasis.Resume;
                else if (copy.CureBasis == SlotCureBasis.Resume)
                    copy.CureBasis = SlotCureBasis.Fresh;
                _map[(record.Rack, record.Level)] = copy;
                restored++;
            }
        }
        if (restored > 0)
        {
            _log?.Invoke($"库位绑定恢复：自数据库恢复 {restored} 个库位在架绑定");
            Changed?.Invoke();
        }
    }

    /// <summary>取某库位的绑定（没有返回 null）。</summary>
    public SlotBindingRecord? Get(int rack, int level)
    {
        lock (_gate)
            return _map.TryGetValue((rack, level), out var record) ? record : null;
    }

    /// <summary>某库位已绑产品件数（0=未绑定；主窗卡片显示用）。</summary>
    public int ProductCount(int rack, int level)
    {
        lock (_gate)
            return _map.TryGetValue((rack, level), out var record) ? record.ProductCodes.Count : 0;
    }

    /// <summary>某库位已绑产品 SN 清单（空=未绑定；追溯/弹窗用）。</summary>
    public IReadOnlyList<string> GetProducts(int rack, int level)
    {
        lock (_gate)
            return _map.TryGetValue((rack, level), out var record)
                ? record.ProductCodes.ToList()
                : Array.Empty<string>();
    }

    /// <summary>
    /// 该库位上料是否已确认（第二次扫同一个库位码=上料结束）。
    /// 从未扫过库位码的库位=false（未上料，也没确认）。
    /// </summary>
    public bool IsLoadConfirmed(int rack, int level)
    {
        lock (_gate)
            return _map.TryGetValue((rack, level), out var record) && record.LoadConfirmed;
    }

    /// <summary>
    /// 该库位上料是否**尚未完成**（没扫过库位码、或扫了还没二次确认）。
    ///
    /// 干什么用：光栅报警抑制闸——上料期间操作员的手和产品会挡住光栅，那是
    /// 正常动作，不是异常。所以"上料没做完"的库位，光栅被挡**不报警**
    /// （V0.0.97 起；V0.0.99 扩到"完全没扫码"的库位——现场托盘放上、
    /// 手还没离开就挡光栅，此时连库位码都还没扫）。
    ///
    /// 与"已绑了多少产品"无关：只看上料确认这一步走没走完。
    /// </summary>
    public bool IsLoadUnconfirmed(int rack, int level) => !IsLoadConfirmed(rack, level);

    /// <summary>
    /// 该库位本轮"续接基线"（分钟）：库里续接件"进入本轮前累计已固化时长"
    /// 的最小值——库位本次计时 = 计划时长 − 该基线（累计达标口径）。
    ///
    /// 为什么取最小值：同库位产品各自的累计都要达到计划时长，本次时长按
    /// "最省的那个"作基准 → 谁都不会固化不足（宁多勿少：固化不足是质量
    /// 事故，多固化只是多花点时间）。全新件库位返回 0。
    /// </summary>
    public int GetResumeBaselineMinutes(int rack, int level)
    {
        lock (_gate)
        {
            if (!_map.TryGetValue((rack, level), out var record))
                return 0;
            return record.ResumeBaselineMinutes;
        }
    }

    /// <summary>
    /// 某产品在某库位本轮的"续接前段已固化分钟"（0=该产品按全新件计时）。
    /// 追溯库写"累计固化时长"时用（累计 = 前段 + 本轮实际）。
    /// </summary>
    public int GetProductPriorMinutes(int rack, int level, string productSn)
    {
        lock (_gate)
        {
            if (!_map.TryGetValue((rack, level), out var record) || record.ResumePriorMinutes == null)
                return 0;
            return record.ResumePriorMinutes.TryGetValue(productSn, out int prior) ? prior : 0;
        }
    }

    /// <summary>当前绑定簿快照（按架层升序；落库/诊断用）。</summary>
    public SlotBindingBook Snapshot()
    {
        lock (_gate)
        {
            return new SlotBindingBook
            {
                Bindings = _map.Values
                    .OrderBy(b => b.Rack).ThenBy(b => b.Level)
                    .Select(Clone)
                    .ToList(),
            };
        }
    }

    /// <summary>
    /// 处理一条扫码文本（扫码枪原样输出，方法内部 Trim）。
    /// 返回结果供调用方决定提示方式；任何输入都不会抛异常。
    /// </summary>
    public ScanOutcome Handle(string? rawCode)
    {
        string code = (rawCode ?? "").Trim();
        if (code.Length == 0)
            return new ScanOutcome(ScanOutcomeKind.Ignored, "空扫码已忽略");

        bool isLocation = SlotLocationCode.TryDecode(code, out int rack, out int level);

        if (Phase == SlotBindingPhase.WaitingLocation)
        {
            if (!isLocation)
            {
                _log?.Invoke($"扫码：'{code}' 不是库位码（应为 A01~J12），请重扫库位码");
                return new ScanOutcome(ScanOutcomeKind.InvalidLocation,
                    $"'{code}' 不是库位码（应为 A01~J12）");
            }
            return AcceptLocation(rack, level);
        }

        // ---- 等产品码阶段 ----
        if (isLocation)
        {
            // 扫到库位码：同一个 = 上料结束（二次确认）；不同的 = 拦截
            // （上一个绑定流程还没结束——必须先把它结束，见文件头"防呆"）。
            if (rack == PendingRack && level == PendingLevel)
                return ConfirmLoad();

            string pending = PendingLocationCode;
            _log?.Invoke($"扫码：库位 {pending} 的绑定还没结束，扫 {code} 已拦截（先二次扫 {pending} 完成绑定）");
            return new ScanOutcome(ScanOutcomeKind.LocationFlowNotFinished,
                $"{pending} 绑定未结束，请再扫一次 {pending} 结束绑定",
                PendingRack, PendingLevel);
        }

        return BindProduct(code);
    }

    /// <summary>
    /// 取消当前扫码（UI【取消】按钮）：等产品码阶段回空闲并提示。
    /// 返回 true=确实取消了待绑状态；false=本来就在等库位码（按钮应隐藏）。
    /// </summary>
    public bool Cancel()
    {
        if (Phase != SlotBindingPhase.WaitingProduct)
            return false;
        string code = PendingLocationCode;
        ResetPending();
        _log?.Invoke($"扫码已取消：库位 {code} 结束待绑，回到『请扫库位码』");
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// 清除某库位绑定（托盘离开/取件时调：产品已拿走，绑定随之作废）。
    /// 返回 true=确有条目被删（调用方记一行边沿日志）。
    /// </summary>
    public bool Remove(int rack, int level)
    {
        lock (_gate)
        {
            if (!_map.Remove((rack, level)))
                return false;
        }
        if (Phase == SlotBindingPhase.WaitingProduct &&
            PendingRack == rack && PendingLevel == level)
        {
            ResetPending();   // 正在等这个库位的产品码，托盘走了→不用再等了
        }
        SlotChanged?.Invoke(rack, level);   // 绑定组变化（宿主写库）
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// 该库位当前是否被状态机占用（托盘在架且已进入固化流程：WaitingGate/Curing/
    /// Done/Terminated）——绑定管理窗显示"在制"与禁用"清空整盘"的依据；
    /// 清空/在制兜底判定仍在 ClearSlot 内（UI 置灰之外的第二道防线）。
    /// </summary>
    public bool IsSlotOccupiedByMachine(int rack, int level) =>
        _slotOccupiedProvider?.Invoke(rack, level) == true;

    /// <summary>
    /// 【人工解绑·产品级】从某库位绑定清单移除一件产品（管理员+ 绑定管理窗用；
    /// 误扫纠正/现场解绑）。
    ///
    /// 干什么：只清运行期绑定（内存 + 数据库 slot_live_state 绑定组），不动状态机
    /// 相位/计时/计划，不删追溯库历史行；在制库位也允许逐件移除误扫件（工艺
    /// 红线针对"整盘清空"与"往在制库位加料"，逐件撤销误绑不改变计时）。
    /// 处理细节：
    ///   · 清掉该产品在 ResumePriorMinutes 里的前段时长键；
    ///   · 重算库位本轮口径——剩余续接件还在则 Resume，否则（还有全新件）Fresh
    ///     （因为续接件与全新件不能混装，原 Fresh/Resume 由首个产品定档）；
    ///   · 移除后清单空了 → 删整条记录（库位回到未绑定）；
    ///   · 若会话正在等该库位扫产品码且记录被删空 → 回"请扫库位码"（ResetPending）。
    /// 返回 Removed=已解除；NotFound=库位/产品不在绑定簿里。
    /// </summary>
    public SlotUnbindResult RemoveProduct(int rack, int level, string? productSn)
    {
        string sn = (productSn ?? "").Trim();
        if (sn.Length == 0)
            return SlotUnbindResult.NotFound;
        bool removedAll = false;
        lock (_gate)
        {
            if (!_map.TryGetValue((rack, level), out var record) ||
                !record.ProductCodes.Remove(sn))
                return SlotUnbindResult.NotFound;
            record.ResumePriorMinutes?.Remove(sn);
            record.CureBasis = RecomputeBasis(record);
            record.UpdatedAt = _clock();
            if (record.ProductCodes.Count == 0)
            {
                _map.Remove((rack, level));
                removedAll = true;
            }
        }
        if (removedAll && Phase == SlotBindingPhase.WaitingProduct &&
            PendingRack == rack && PendingLevel == level)
            ResetPending();
        SlotChanged?.Invoke(rack, level);   // 上料确认时刻变化（宿主写库）
        string location = SlotLocationCode.EncodeInRack(rack, level);
        _log?.Invoke($"解绑：库位 {location} 移除产品 {sn}（只解除扫码绑定，不改固化计时与计划）");
        Changed?.Invoke();
        return SlotUnbindResult.Removed;
    }

    /// <summary>
    /// 【人工解绑·整盘】清空某库位本轮全部绑定（管理员+ 绑定管理窗用）。
    ///
    /// 红线：在制库位（托盘在架且已进入固化流程，IsSlotOccupiedByMachine=true）
    /// **禁止整盘清空**——整盘清空会让后续扫码把同一盘货当新一轮重新绑定，绕过
    /// "同一库位固化时间统一"的工艺红线；在制库位只能用 RemoveProduct 逐件移除
    /// 误扫产品。空闲库位（已离架/空位）可清空并落盘。
    /// 只清运行期绑定，不动状态机，不删追溯库历史行。
    /// </summary>
    public SlotUnbindResult ClearSlot(int rack, int level)
    {
        string location = SlotLocationCode.EncodeInRack(rack, level);
        bool hasRecord;
        lock (_gate)
            hasRecord = _map.ContainsKey((rack, level));
        if (!hasRecord)
            return SlotUnbindResult.NotFound;

        if (IsSlotOccupiedByMachine(rack, level))
        {
            _log?.Invoke($"解绑：库位 {location} 正在固化流程中，禁止整盘清空（只能逐件移除误扫产品）");
            return SlotUnbindResult.BlockedOccupied;
        }

        bool pendingSame;
        lock (_gate)
        {
            if (!_map.Remove((rack, level)))
                return SlotUnbindResult.NotFound;
            pendingSame = Phase == SlotBindingPhase.WaitingProduct &&
                          PendingRack == rack && PendingLevel == level;
        }
        if (pendingSame)
            ResetPending();
        SlotChanged?.Invoke(rack, level);   // 托盘离开=该库位在架绑定清空（宿主写库）
        _log?.Invoke($"解绑：库位 {location} 整盘绑定已清空（只解除扫码绑定，不改固化计时与计划）");
        Changed?.Invoke();
        return SlotUnbindResult.Removed;
    }

    /// <summary>
    /// 按剩余产品重算库位本轮固化口径（RemoveProduct 调，锁内用）：
    /// 续接字典还有键=Resume；否则还有产品=Fresh；空库位=Unset。
    /// </summary>
    private static SlotCureBasis RecomputeBasis(SlotBindingRecord record)
    {
        if (record.ResumePriorMinutes is { Count: > 0 })
            return SlotCureBasis.Resume;
        return record.ProductCodes.Count > 0 ? SlotCureBasis.Fresh : SlotCureBasis.Unset;
    }

    // ---------------- 内部 ----------------

    /// <summary>
    /// 接受库位码 = 开始该库位的上料：清除该库位上一轮的产品绑定（客户口径：
    /// 扫库位即清旧产品信息）→ 进入等产品码。
    /// </summary>
    private ScanOutcome AcceptLocation(int rack, int level)
    {
        string code = SlotLocationCode.EncodeInRack(rack, level);

        // 库位托盘在架且已进入固化流程（计时中/已放行待取/已终止）→ 不许再往
        // 里添新产品：同一库位产品的固化起点必须一致，往在制品里加货会让固化
        // 时长不统一（现场红线）。
        // 注：托盘刚放上、还没扫码（绑定记录为空）不算占用——那是正常上料流程。
        if (_slotOccupiedProvider?.Invoke(rack, level) == true && ProductCount(rack, level) > 0)
        {
            _log?.Invoke($"扫码：库位 {code} 正在固化，禁止再往该库位添加产品");
            return new ScanOutcome(ScanOutcomeKind.SlotOccupiedBlocked,
                $"{code} 正在固化，不能再往这个库位加产品（同一库位的固化时间必须统一）",
                rack, level);
        }

        bool hadOld;
        lock (_gate)
        {
            hadOld = _map.Remove((rack, level));
            var record = new SlotBindingRecord
            {
                Rack = rack,
                Level = level,
                BoundAt = _clock(),
                UpdatedAt = _clock(),
                LoadConfirmed = false,
            };
            _map[(rack, level)] = record;
        }
        if (hadOld)
            SlotChanged?.Invoke(rack, level);   // 旧绑定已清——该库位绑定变了


        PendingRack = rack;
        PendingLevel = level;
        Phase = SlotBindingPhase.WaitingProduct;
        Changed?.Invoke();

        string tail = hadOld ? "（旧绑定已清除）" : "";
        _log?.Invoke($"扫码：库位已扫 {code}{tail}，请扫产品码（可扫多个，扫完再扫一次库位码结束上料）");
        return new ScanOutcome(ScanOutcomeKind.LocationAccepted,
            $"{code} 待扫产品码{tail}", rack, level);
    }

    /// <summary>
    /// 绑定产品码（**追加**进该库位产品清单，一个库位可放多个产品）→ 落盘。
    ///
    /// 放回件（V0.0.99，V0.0.125 收窄原库位禁回适用范围）三道闸：
    ///   ① 取出的原库位 == 当前库位 **且原库位本轮固化尚未结束**（originSlotBusyProvider
    ///      true=已开计时且托盘未离开）→ 拦截；原库位已空闲离架/新一轮 WaitingGate
    ///      时放行，按"放到新库位"走②（弹窗文案据 IsOriginLocation 改口）；
    ///   ② 有取出履历、且该库位本轮还没有定档续接 → 问操作员口径（续接 / 全新重开）；
    ///   ③ 口径与库位本轮已定档的不一致 → 拦截（禁混装）。
    /// </summary>
    private ScanOutcome BindProduct(string productCode)
    {
        int rack = PendingRack;
        int level = PendingLevel;
        string location = SlotLocationCode.EncodeInRack(rack, level);

        // 库位本轮口径（口径由第一个产品定档）
        SlotCureBasis slotBasis;
        lock (_gate)
        {
            if (!_map.TryGetValue((rack, level), out var record))
            {
                record = new SlotBindingRecord
                {
                    Rack = rack,
                    Level = level,
                    BoundAt = _clock(),
                };
                _map[(rack, level)] = record;
            }
            if (record.ProductCodes.Contains(productCode))
            {
                _log?.Invoke($"扫码：库位 {location} 的产品 {productCode} 已绑定过，忽略重复");
                return new ScanOutcome(ScanOutcomeKind.DuplicateProduct,
                    $"{location} 的 {productCode} 已绑定过", rack, level, productCode);
            }
            slotBasis = record.CureBasis;
        }

        var takeOut = _takeOutLookup?.Invoke(productCode);

        // ---- ① 原库位本轮还没结束（同一盘已开计时且托盘未离开）→ 拦截 ----
        // 判据刻意用 originSlotBusyProvider（Curing/Done/Terminated）而不是
        // slotOccupiedProvider（含 WaitingGate）：正常放回时托盘已先放到原库位上，
        // 状态机处 WaitingGate；用占用判据会把新一轮错判成同一盘未结束而永远拦回。
        // 原库位空闲/新一轮 → 放行进入②，按口径确认弹窗绑定；绑定成功后追溯库
        // AddBound 会清掉该 SN 的待放回台账（原"终身禁回"在此处造成死锁，已修）。
        if (takeOut != null && takeOut.Rack == rack && takeOut.Level == level
            && _originSlotBusyProvider?.Invoke(rack, level) == true)
        {
            _log?.Invoke($"扫码：产品 {productCode} 是从本库位中途取出的，原库位本轮固化尚未结束，禁止放回原库位");
            return new ScanOutcome(ScanOutcomeKind.ReturnToOriginBlocked,
                $"{productCode} 是从本库位中途取出的，原库位本轮固化尚未结束，不能放回本库位，请放到其他空库位",
                rack, level, productCode);
        }

        int priorMinutes = 0;   // 本产品"进入本轮前累计已固化分钟"（0=全新件）
        SlotCureBasis basis = SlotCureBasis.Fresh;

        if (takeOut != null)
        {
            // ---- ② 放新库位 → 问操作员固化时长口径（续接 / 全新重开） ----
            // 库里已有产品时**也要问**：放回件的前段固化时长要不要作废，关系到
            // 这件货够不够固化够——不能不问就替操作员决定（默认当全新 = 前段
            // 作废 = 可能固化不足）。问完再按 ③ 判混装。
            // 例外：库位口径已定档为"续接"时不再问——口径由首个产品定档，后来
            // 者必须跟着（此时本件也按续接处理）。
            var prompt = new SlotReloadPrompt
            {
                ProductSn = productCode,
                LocationCode = location,
                Rack = rack,
                Level = level,
                PreviousLocationCode = takeOut.LocationCode,
                PriorMinutes = takeOut.CuredMinutes,
            };
            SlotCureBasis wanted;
            if (slotBasis == SlotCureBasis.Resume)
            {
                // 库里已按续接计时 → 本件也按续接（口径一致，不再打扰操作员）
                wanted = SlotCureBasis.Resume;
                priorMinutes = takeOut.CuredMinutes;
            }
            else
            {
                var choice = _resumeDecider?.Invoke(prompt) ?? SlotReloadChoice.Cancel;
                if (choice == SlotReloadChoice.Cancel)
                {
                    _log?.Invoke($"扫码：产品 {productCode} 的放回流程已取消（未绑定）");
                    // 主动取消≠红线拦截：单独归类，宿主给轻提示不弹拦截窗（V0.0.100）。
                    return new ScanOutcome(ScanOutcomeKind.ReloadCancelled,
                        $"已取消放入 {productCode}", rack, level, productCode);
                }
                if (choice == SlotReloadChoice.Resume)
                {
                    wanted = SlotCureBasis.Resume;
                    priorMinutes = takeOut.CuredMinutes;   // 续接累计达标
                }
                else
                {
                    wanted = SlotCureBasis.Fresh;              // 完全重新开始（前段作废）
                }
            }

            // ---- ③ 禁混装：口径与库位已定档的不一致 → 拦截 ----
            if (slotBasis != SlotCureBasis.Unset && wanted != slotBasis)
            {
                string wantText = wanted == SlotCureBasis.Resume ? "续接累计" : "全新计时";
                string slotText = slotBasis == SlotCureBasis.Resume ? "续接累计" : "全新计时";
                _log?.Invoke($"扫码：库位 {location} 本轮按{slotText}计时，{productCode} 按{wantText}放入属混装，拦截");
                return new ScanOutcome(ScanOutcomeKind.CureBasisConflict,
                    $"{location} 本轮按{slotText}固化，{productCode} 不能按{wantText}放入（同一库位固化时间必须统一）",
                    rack, level, productCode);
            }
            basis = wanted;
        }
        else
        {
            // 全新件：库里已按续接计时 → 混装拦截
            if (slotBasis == SlotCureBasis.Resume)
            {
                _log?.Invoke($"扫码：库位 {location} 本轮按续接累计计时，全新产品 {productCode} 不能放入（禁混装）");
                return new ScanOutcome(ScanOutcomeKind.CureBasisConflict,
                    $"{location} 本轮按续接累计固化，不能放入全新产品 {productCode}（同一库位固化时间必须统一）",
                    rack, level, productCode);
            }
            basis = SlotCureBasis.Fresh;
        }

        int count;
        lock (_gate)
        {
            if (!_map.TryGetValue((rack, level), out var record))
            {
                record = new SlotBindingRecord { Rack = rack, Level = level, BoundAt = _clock() };
                _map[(rack, level)] = record;
            }
            record.ProductCodes.Add(productCode);
            if (basis == SlotCureBasis.Resume)
            {
                // 续接件登记前段时长（键存在即表示续接口径，含"前段 0 分钟"）
                if (record.ResumePriorMinutes == null)
                    record.ResumePriorMinutes = new Dictionary<string, int>();
                record.ResumePriorMinutes[productCode] = priorMinutes;
            }
            if (record.CureBasis == SlotCureBasis.Unset)
                record.CureBasis = basis;   // 口径由第一个产品定档
            record.UpdatedAt = _clock();
            count = record.ProductCodes.Count;
        }

        SlotChanged?.Invoke(rack, level);   // 逐件解绑（宿主写库）
        _log?.Invoke($"扫码绑定：库位 {location} ← 产品 {productCode}" +
            (basis == SlotCureBasis.Resume ? $"（续接：之前已固化 {priorMinutes} 分钟）" : "") +
            $"（本库位 {count} 件）");
        Changed?.Invoke();
        ProductBound?.Invoke(rack, level, productCode, priorMinutes);
        return new ScanOutcome(ScanOutcomeKind.ProductBound,
            $"已绑定 {location} ← {productCode}（本库位 {count} 件）",
            rack, level, productCode);
    }

    /// <summary>
    /// 再次扫到同一个库位码 = 上料结束（二次确认）：给该库位盖"已确认"标志，
    /// 回"请扫库位码"，并抛 LoadConfirmed 边沿（宿主据此解除该库位的报警抑制）。
    /// </summary>
    private ScanOutcome ConfirmLoad()
    {
        int rack = PendingRack;
        int level = PendingLevel;
        string location = SlotLocationCode.EncodeInRack(rack, level);

        int count;
        lock (_gate)
        {
            if (!_map.TryGetValue((rack, level), out var record))
            {
                record = new SlotBindingRecord { Rack = rack, Level = level, BoundAt = _clock() };
                _map[(rack, level)] = record;
            }
            record.LoadConfirmed = true;
            record.LoadConfirmedAt = _clock();
            record.UpdatedAt = _clock();
            count = record.ProductCodes.Count;
        }
        SlotChanged?.Invoke(rack, level);   // 整盘清空（宿主写库）
        ResetPending();
        _log?.Invoke($"扫码确认：库位 {location} 上料结束（{count} 件产品）");
        Changed?.Invoke();
        LoadConfirmed?.Invoke(rack, level);
        return new ScanOutcome(ScanOutcomeKind.LoadConfirmed,
            $"{location} 上料结束（{count} 件产品）", rack, level);
    }

    /// <summary>回到等库位码（清待绑目标）。</summary>
    private void ResetPending()
    {
        Phase = SlotBindingPhase.WaitingLocation;
        PendingRack = 0;
        PendingLevel = 0;
    }

    /// <summary>
    /// 克隆记录——落库时传副本（调用方/序列化与内存对象解耦，
    /// 防外部改动内存记录绕过落库边沿造成库上/内存不一致）。
    /// </summary>
    private static SlotBindingRecord Clone(SlotBindingRecord source) => new()
    {
        Rack = source.Rack,
        Level = source.Level,
        ProductCodes = source.ProductCodes.ToList(),
        CureBasis = source.CureBasis,
        ResumePriorMinutes = source.ResumePriorMinutes == null
            ? new Dictionary<string, int>()
            : new Dictionary<string, int>(source.ResumePriorMinutes),
        BoundAt = source.BoundAt,
        UpdatedAt = source.UpdatedAt,
        LoadConfirmed = source.LoadConfirmed,
        LoadConfirmedAt = source.LoadConfirmedAt,
    };
}
