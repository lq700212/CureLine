// =========================================================================
// SlotRuntimeState：仓位运行态快照（状态机 ↔ 宿主的唯一数据契约）
//
// 干什么：状态机（SlotCuringMachine）与宿主（MainViewModel）之间传递
//   "某个库位此刻的固化运行态"的唯一载体。一行一库位，含：
//   · Phase（相位：Idle/WaitingGate/Curing/Done/Terminated）
//   · StartedAt（开计时时刻 = 固化起点；null=未开计时）
//   · TotalMinutes（开计时那一刻锁定的时长；续接件=计划−续接基线）
//   · TerminatedAt（人工终止时刻；仅 Terminated 相位有值）
//
// 为什么独立成类型（而不是直接用 Core/Curing 里的内部类）：
//   ① 状态机的内部运行态（SlotRuntime）是 private 的，且带一堆瞬时字段
//      （光栅遮挡起点、日志聚合窗口…）——那些是"过程量"，不该落库；
//      本类型是"可持久化的最小集"，两边显式对齐。
//   ② 落库侧（SlotLiveStateStore）与恢复侧（AlignFromSnapshot）共用同一
//      类型 → 写进去的和读出来的**结构必然一致**，不会分叉。
//
// 两种用法（同一类型，两条路）：
//   · 运行期：状态机相位变化 → 宿主按此合成 slot_live_state 行落库。
//   · 恢复期：宿主从 slot_live_state 读回 → 交给状态机 AlignFromSnapshot
//     续算（断电期间流逝的时间自然计入固化时长）。
//
// 线程：状态机在锁内构造本类型（不可变 record），跨线程传递安全。
// =========================================================================

namespace CureLine.Core.Curing;

/// <summary>
/// 仓位固化运行态快照（可持久化最小集；不可变 record）。
/// </summary>
/// <param name="Rack">全局架号（点表口径 1~N，双架时第二台从 11 起）。</param>
/// <param name="Level">层号（1~3，上中下）。</param>
/// <param name="Phase">当前相位。</param>
/// <param name="StartedAt">
/// 开计时时刻（固化起点）；null=未开计时（WaitingGate/Idle）。
/// 恢复时按它续算——断电期间流逝的时间自然计入固化时长。
/// </param>
/// <param name="TotalMinutes">
/// 开计时那一刻锁定的时长（分钟）。恢复用记录值而非当前策略
/// （热切策略不干扰在制品）。
/// </param>
/// <param name="TerminatedAt">
/// 人工终止计时的时刻（V0.0.97）；仅 Phase=Terminated 有值。
/// 恢复后据此算实际已固化时长（不足计划时长=提前取走，追溯库要留这个数）。
/// </param>
public sealed record SlotRuntimeState(
    int Rack,
    int Level,
    SlotPhase Phase,
    DateTimeOffset? StartedAt,
    int TotalMinutes,
    DateTimeOffset? TerminatedAt)
{
    /// <summary>
    /// 该库位是否处于"需要落库计时组"的相位。
    /// WaitingGate 不落盘（没开计时，重启后对齐自然重走门控）；
    /// Idle 也不落盘（托盘已走=该库位此刻什么都没在架）。
    /// </summary>
    public bool IsPersistablePhase =>
        Phase is SlotPhase.Curing or SlotPhase.Done or SlotPhase.Terminated;

    /// <summary>本轮已固化秒数（开计时→现在；未开计时=0）。</summary>
    public int CuredSeconds(DateTimeOffset now)
    {
        if (StartedAt is not { } start)
            return 0;
        return Phase switch
        {
            SlotPhase.Done => TotalMinutes * 60,
            SlotPhase.Curing => Math.Max(0, (int)(now - start).TotalSeconds),
            SlotPhase.Terminated when TerminatedAt is { } end =>
                Math.Max(0, (int)(end - start).TotalSeconds),
            _ => 0,
        };
    }
}
