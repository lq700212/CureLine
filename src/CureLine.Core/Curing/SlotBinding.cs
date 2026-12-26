// =========================================================================
// SlotBinding：库位 ↔ 产品条码绑定（扫码工序的数据模型）
//
// 干什么：记录"哪个库位（架×层）当前放了哪些产品"——操作员先扫库位码
//   （A01~J12），再逐个扫产品二维码（**一个库位可以放多个产品**），
//   全部扫完后**再扫一次同一个库位码**=上料结束；托盘离开（取件）时由会话
//   Remove 清掉，下次入库必须重新扫。
// 上料确认（LoadConfirmed）：第一次扫库位码=上料开始，第二次扫同一个
//   库位码=上料结束。库位在"上料未确认"期间**不报光栅报警**——上料时
//   操作员的手和产品会挡住光栅，那是正常动作，不是异常。V0.0.99 起这条闸
//   扩到"完全没扫码"的库位（托盘刚放上、手还没离开就挡光栅）。
// 固化口径（CureBasis / ResumePriorMinutes，V0.0.99）：中途取出再加工的
//   产品放回时选【接着之前固化继续】——它之前已固化 N 分钟，本盘只需再固化
//   （计划 − N）即累计达标。这两个字段把"本库位本轮的口径"与"每件的前段
//   累计时长"落到盘上，重启后不丢（追溯口径要连续）。
// 与计时状态的关系（V0.0.129）：两者现在**同在 SQLite 的 slot_live_state
//   表**（库位维度，一行一库位：绑定组 + 计时组）。绑定=扫码会话的内存态，
//   计时=状态机的内存态，两者由宿主合成一行落库/读回（见 SlotLiveStateStore）。
//   本文件只留数据模型（记录/信封），不再有 JSON 落盘件——避免"两个真源"。
// 怎么改：新增绑定字段（如批次号/工单号）= 记录类加属性 + 会话绑定处赋值，
//   两处一致；旧 JSON 一次性迁移字段（LegacyProductCode）随 JSON 落盘件一并
//   删除（V0.0.129 起无 JSON 绑定簿，无旧格式可迁）。
//
// 编码口径：库位显示一律走 SlotLocationCode.EncodeInRack（按架内站号换算，
//   双架时每台架各自一套 A01~J12），与主窗卡片标题、扫码绑定同源，禁止另拼字符串）。
// =========================================================================

using System.Text.Json.Serialization;
using CureLine.Core.Curing;

namespace CureLine.Core.Curing;

/// <summary>库位本轮固化的口径（同一库位必须统一——混装会导致有的固化不足）。</summary>
public enum SlotCureBasis
{
    /// <summary>未定（库里还没有产品）。</summary>
    Unset = 0,

    /// <summary>全新计时：本盘按计划时长整段固化。</summary>
    Fresh = 1,

    /// <summary>续接累计：本盘只固化"计划 − 前段已固化"，累计正好达计划时长。</summary>
    Resume = 2,
}

/// <summary>单条库位绑定记录（架×层 → 产品条码清单 + 上料确认状态 + 固化口径）。</summary>
public sealed class SlotBindingRecord
{
    /// <summary>全局架号（点表口径 1~N，双架时第二台从 11 起）。</summary>
    public int Rack { get; set; }

    /// <summary>层号（1~3，上中下）。</summary>
    public int Level { get; set; }

    /// <summary>
    /// 该库位在架产品的 SN 清单（一个库位可放多个产品，逐个扫码累加）。
    /// 顺序=扫码顺序（现场对账时"第一个放的是哪个"有用）。
    /// </summary>
    public List<string> ProductCodes { get; set; } = new();

    /// <summary>
    /// 本库位本轮的固化口径（由**第一个**产品定档；后来者口径不同=混装，
    /// 会让同库位产品的固化时长不统一 → 扫码时直接拦截）。
    /// </summary>
    public SlotCureBasis CureBasis { get; set; } = SlotCureBasis.Unset;

    /// <summary>
    /// 续接件的"前段已固化分钟"（键=产品SN → 进入本轮前**累计**已固化分钟；
    /// 值为 0 也算续接口径，故用"键存在"判定，不看值）。
    ///
    /// 干什么：中途取出再加工的产品放回时选【接着之前固化继续】——它之前
    ///   已固化过 N 分钟，本盘只需再固化（计划 − N）即累计达标。这个 N 就是
    ///   本字典的值，落盘后重启不丢（追溯口径要连续）。
    /// 为什么按产品记而不是按库位记一个数：同库位可以有多件续接件，各自带
    ///   的前段时长不同（取件时刻不同），**每件各自的累计**都要达标，所以
    ///   逐件记；库位本轮的计时基准取各件的**最小值**（宁多勿少）。
    /// 口径：全新件与选【完全重新开始固化】的放回件都不进字典。
    /// </summary>
    public Dictionary<string, int> ResumePriorMinutes { get; set; } = new();

    /// <summary>首次绑定时刻（墙钟，现场对账用）。</summary>
    public DateTimeOffset BoundAt { get; set; }

    /// <summary>最近一次变更时刻（追加产品/确认上料都刷新）。</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// 上料是否已确认（第二次扫同一个库位码=上料结束=true）。
    /// false=上料未确认（正在装产品）——此期间该库位不报光栅报警。
    /// </summary>
    public bool LoadConfirmed { get; set; }

    /// <summary>上料确认时刻（null=未确认）。</summary>
    public DateTimeOffset? LoadConfirmedAt { get; set; }

    /// <summary>库位显示码（A01~J12）——计算属性（不落库）。</summary>
    [JsonIgnore]
    public string LocationCode => SlotLocationCode.EncodeInRack(Rack, Level);

    /// <summary>该库位已绑产品件数（0=未绑定）。</summary>
    [JsonIgnore]
    public int ProductCount => ProductCodes.Count;

    /// <summary>
    /// 本库位本轮续接计时基准（分钟）：各续接件前段时长的**最小值**；
    /// 0=不缩短（全新计时口径）。
    ///
    /// 为什么取最小值：同库位一个计时器，计时长度只有一种；基准取最小 →
    /// 库里每件产品的累计固化都 ≥ 计划时长（宁多勿少：固化不足是质量事故，
    /// 多固化只是多花点时间）。
    /// </summary>
    [JsonIgnore]
    public int ResumeBaselineMinutes =>
        ResumePriorMinutes == null || ResumePriorMinutes.Count == 0
            ? 0
            : ResumePriorMinutes.Values.Min();
}

/// <summary>绑定簿信封：全部库位绑定的快照（内存载体 / 数据库读取结果）。</summary>
public sealed class SlotBindingBook
{
    public List<SlotBindingRecord> Bindings { get; set; } = new();
}
