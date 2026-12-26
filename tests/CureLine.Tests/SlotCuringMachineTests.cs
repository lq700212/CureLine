// =========================================================================
// SlotCuringMachineTests：仓位状态机全流程（虚拟时钟手动 Pump，确定性验证）
// 流程口径：托盘到位→（门控开则等光栅让空）→黄灯计时→到点绿灯→托盘离开灭灯。
//
// 光栅电平口径说明（V0.0.99 用户现场实测"常闭"后）：本组剧本一律按
// "ON=挡 / OFF=让空"（常开口径）写 SetInput，故 Make() 默认注入
// BlockedOn 极性——**与现场缺省（常闭）无关**，只是让剧本电平保持直观。
// 缺省口径（不注入 provider = 常闭）另有用例单独锁定。
// =========================================================================

using CureLine.Core.Comms;
using CureLine.Core.Curing;
using CureLine.Core.Infrastructure;
using CureLine.Tests.Mocks;

namespace CureLine.Tests;

public class SlotCuringMachineTests
{
    // 虚拟时钟（xUnit 每用例新实例，字段即每用例独立）
    private DateTimeOffset _now = new(2026, 10, 28, 8, 0, 0, TimeSpan.Zero);

    private static IoPointKey Tray(int rack, int level) =>
        new(true, IoPointRole.TrayDetect, rack, level);
    private static IoPointKey GrillL(int rack, int level) =>
        new(true, IoPointRole.RackLightL, rack, level);
    private static IoPointKey GrillR(int rack, int level) =>
        new(true, IoPointRole.RackLightR, rack, level);
    private static IoPointKey Lamp(IoPointRole role, int rack, int level) =>
        new(false, role, rack, level);
    /// <summary>机台总监塔灯键（V0.0.65）：机台级恒 (DO, role, 0, 0)。</summary>
    private static IoPointKey Beacon(IoPointRole role) =>
        new(false, role, 0, 0);

    private (ScriptedPointBus Bus, SlotCuringMachine Machine, List<string> Logs) Make(
        CuringPolicy? policy = null, Func<int, string>? durationText = null,
        Func<GrillAlarmResetMode>? resetModeProvider = null,
        Func<GrillSignalPolarity>? polarityProvider = null,
        Func<bool>? alarmEnabledProvider = null,
        Func<int, int, bool>? loadPendingProvider = null,
        Func<int, int, int>? resumeBaselineProvider = null,
        bool deferLampWrites = false,
        Func<double>? grillAlarmDelayProvider = null)
    {
        var bus = new ScriptedPointBus();
        var logs = new List<string>();
        var machine = new SlotCuringMachine(bus, () => policy,
            clock: () => _now, log: logs.Add, durationText: durationText,
            resetModeProvider: resetModeProvider,
            // 极性缺省注入常开（BlockedOn）：本组剧本按"ON=挡"写电平，
            // 与现场缺省（常闭）无关——见文件头口径说明。
            grillPolarityProvider: polarityProvider ?? (() => GrillSignalPolarity.BlockedOn),
            grillAlarmEnabledProvider: alarmEnabledProvider,
            loadPendingProvider: loadPendingProvider,
            resumeBaselineProvider: resumeBaselineProvider,
            deferLampWrites: deferLampWrites,
            // 【V0.0.127】报警延时（秒）：不注入=0=立即报警（老行为，既有断言零改动）。
            grillAlarmDelayProvider: grillAlarmDelayProvider);
        // 宿主转发边沿（生产由 MainViewModel 做——machine 不直接订阅总线）
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        return (bus, machine, logs);
    }

    private static bool Wrote(List<(IoPointKey Key, bool State)> writes,
        IoPointKey key, bool state) =>
        writes.Any(w => w.Key == key && w.State == state);

    // ---------- 光栅极性缺省（V0.0.99 用户现场实测"常闭"） ----------

    [Fact]
    public void DefaultPolarity_IsBlockedOff_SiteNormallyClosed()
    {
        // 不注入极性 provider → 走状态机缺省：**常闭**（被挡=OFF、让空=ON）。
        // 现场实测口径（V0.0.99 用户拍板），门控/报警/复位全部按此解释。
        var bus = new ScriptedPointBus();
        var machine = new SlotCuringMachine(bus,
            () => new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            clock: () => _now, log: _ => { });
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            bus.Writes.Clear();

            // 常闭：ON=让空、OFF=被挡 → 拉低即"人手伸入" → 红灯报警
            bus.SetInput(GrillL(1, 1), true);    // 先给"让空"电平（制造一次真实边沿）
            bus.Writes.Clear();
            bus.SetInput(GrillL(1, 1), false);   // OFF=被挡 → 报警边沿
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
        }
    }

    // ---------- 续接固化（V0.0.99 累计达标口径） ----------

    [Fact]
    public void ResumeBaseline_ShortensThisRound_CumulativeReachesPlan()
    {
        // 之前已固化 480 分钟（8h）+ 计划 1440 分钟（24h）→ 本盘只固化
        // 960 分钟（16h），累计正好 1440 = 计划时长（达标放行）。
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 1440 },
            resumeBaselineProvider: (rack, level) => rack == 1 && level == 1 ? 480 : 0);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);

            var st = machine.GetStatus(1, 1)!;
            Assert.Equal(SlotPhase.Curing, st.Phase);
            Assert.Equal(960, st.TotalMinutes);      // 本次时长 = 计划 − 前段
            Assert.Contains(logs, m => m.Contains("续接"));
        }
    }

    [Fact]
    public void ResumeBaseline_None_KeepsFullPlan()
    {
        // 无续接件（全新库位）：本次时长 = 计划（不缩短）
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 1440 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(1440, machine.GetStatus(1, 1)!.TotalMinutes);
        }
    }

    [Fact(DisplayName = "原库位禁回判据：WaitingGate 不算同一盘未结束，Curing/Done 才算")]
    public void IsSlotCuringRunActive_OnlyAfterCuringStarted()
    {
        // V0.0.125：放回件"原库位禁回"只用本判据（Curing/Done/Terminated）——
        // 正常放回时托盘已先放到原库位（WaitingGate），不能误判成同一盘未结束；
        // 而 IsSlotOccupied 仍含 WaitingGate（用于"在制库位不加新产品/不整盘清空"）。
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60, GrillGate = true };
        var (bus, machine, _) = Make(policy);
        using (machine)
        {
            // 空闲：都不算
            Assert.False(machine.IsSlotOccupied(1, 1));
            Assert.False(machine.IsSlotCuringRunActive(1, 1));

            // 托盘刚放上等光栅让空（WaitingGate，未开计时）：占用=true、同一盘未结束=false
            // 先把左光栅置为被挡（常开剧本 ON=挡），托盘到位才停在 WaitingGate。
            bus.SetInput(GrillL(1, 1), true);
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);
            Assert.True(machine.IsSlotOccupied(1, 1));
            Assert.False(machine.IsSlotCuringRunActive(1, 1));

            // 光栅让空开计时（Curing）：同一盘未结束=true
            bus.SetInput(GrillL(1, 1), false);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.True(machine.IsSlotCuringRunActive(1, 1));

            // 到点放行（Done，托盘待取）：仍算同一盘未结束
            machine.Pump(_now.AddMinutes(61));
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
            Assert.True(machine.IsSlotCuringRunActive(1, 1));

            // 托盘离开回空闲：同一盘已结束
            bus.SetInput(Tray(1, 1), false);
            Assert.Null(machine.GetStatus(1, 1));       // Idle 相位快照回 null
            Assert.False(machine.IsSlotOccupied(1, 1));
            Assert.False(machine.IsSlotCuringRunActive(1, 1));
        }
    }

    // ---------- 基本流程 ----------

    [Fact]
    public void TrayOn_GateOff_StartsCuringWritesYellow()
    {
        var (bus, machine, logs) = Make();
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);

            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("架1层1 开始固化计时"));
        }
    }

    // ---------- 机台总监塔灯（V0.0.65 全机聚合；V0.0.67 口径：红 > 绿 > 黄——
    //            没有来料在固化=黄灯待料，有来料固化/等门控=绿灯运转中） ----------

    [Fact]
    public void MachineBeacon_CrossSlots_RedPriorityThenGreenThenYellow()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            // t0：1-1 开计时 → 塔灯绿（运转中；黄灭防残留；红/蜂不进“常态绿”态）
            bus.SetInput(Tray(1, 1), true);
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconGreen), true));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconYellow), false));
            Assert.DoesNotContain(bus.Writes,
                w => w.Key == Beacon(IoPointRole.BeaconRed) && w.State); // 红未亮（常态绿态不写红亮）

            // t1：2-3 再开计时 → 全机仍绿，塔灯零新写（聚合去重=稳态零网络写）
            bus.Writes.Clear();
            bus.SetInput(Tray(2, 3), true);
            Assert.DoesNotContain(bus.Writes,
                w => !w.Key.IsInput && IoPointRoleInfo.IsMachineLevel(w.Key.Role));

            // t2：1-1 光栅被挡 → 报警压过一切：塔灯红 + 蜂鸣长鸣（绿让位红）
            bus.Writes.Clear();
            bus.SetInput(GrillL(1, 1), true);
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconRed), true));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconGreen), false));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.Buzzer), true));

            // t3：光栅让空复位（2-3 仍在计时）→ 塔灯回绿：红灭/蜂停/绿复亮
            bus.Writes.Clear();
            bus.SetInput(GrillL(1, 1), false);
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconRed), false));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.Buzzer), false));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconGreen), true));

            // t4：两仓都到点放行（Done 不算在固化）→ 全机回黄=待料（用户口径，Pump 尾聚合兜住）
            bus.Writes.Clear();
            _now += TimeSpan.FromMinutes(60);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(2, 3)!.Phase);
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconYellow), true));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconGreen), false));

            // t5：逐仓取件回空闲 → 塔灯黄保持（聚合去重零写）
            bus.Writes.Clear();
            bus.SetInput(Tray(1, 1), false);
            bus.SetInput(Tray(2, 3), false);
            Assert.DoesNotContain(bus.Writes,
                w => !w.Key.IsInput && IoPointRoleInfo.IsMachineLevel(w.Key.Role));

            // t6：稳态巡回继续零写（Pump 尾塔灯聚合恒幂等）
            machine.Pump(_now.AddMinutes(1));
            Assert.DoesNotContain(bus.Writes,
                w => !w.Key.IsInput && IoPointRoleInfo.IsMachineLevel(w.Key.Role));
        }
    }

    [Fact]
    public void MachineBeacon_WaitingGateCountsAsBusy_ThenStarts()
    {
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60, GrillGate = true };
        var (bus, machine, _) = Make(policy);
        using (machine)
        {
            // 门控开 + 人手在架（光栅挡）→ 托盘到位只进等门控（还没开计时）
            bus.SetInput(GrillL(1, 1), true);
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);
            // 等门控也算"在固化任务中"→ 塔灯绿（运转中，全机有未完成固化位即绿）
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconGreen), true));

            // 光栅让空 → 立即开计时；相位换但聚合未变 → 塔灯绿保持零写
            bus.Writes.Clear();
            bus.SetInput(GrillL(1, 1), false);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.DoesNotContain(bus.Writes,
                w => !w.Key.IsInput && IoPointRoleInfo.IsMachineLevel(w.Key.Role));
        }
    }

    [Fact]
    public void MachineBeacon_EmptySlots_YellowOnFirstPump()
    {
        var (bus, machine, _) = Make();
        using (machine)
        {
            // 刚启动零事件：全机空闲（没有来料在固化）→ 首次 Pump 塔灯黄常亮=待料
            //（用户口径 V0.0.67；绿不亮、蜂不响、红不亮）
            machine.Pump(_now);
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconYellow), true));
            Assert.False(Wrote(bus.Writes, Beacon(IoPointRole.BeaconGreen), true));
            Assert.False(Wrote(bus.Writes, Beacon(IoPointRole.Buzzer), true));
            Assert.False(Wrote(bus.Writes, Beacon(IoPointRole.BeaconRed), true));
        }
    }

    // ---------- 日志时长文本（durationText 注入跟随显示单位，V0.0.61） ----------

    [Fact]
    public void Logs_Default_KeepsMinutesFormat()
    {
        var (bus, machine, logs) = Make();   // policy=null → 兜底 FallbackMinutes=1440（24 小时）
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            // 缺省“X 分钟”老口径逐字锁定（没注入 durationText 时历史观感不变）
            Assert.Contains(logs, m => m.Contains("开始固化计时 1440 分钟（黄灯）"));
        }
    }

    [Fact]
    public void Logs_DurationTextInjected_AllDurationTextsFollow()
    {
        // 宿主注入的时长文本（生产=DurationUnit.LogText 跟随显示单位；此处纯函数代言）
        // 显式给 120 分钟策略，专测注入链（不依赖策略缺失兜底值）
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 120 },
            durationText: m => $"{m / 60}小时");
        using (machine)
        {
            bus.SetInput(Tray(2, 3), true);
            Assert.Contains(logs, m => m.Contains("开始固化计时 2小时（黄灯）"));

            machine.Pump(_now.AddMinutes(120));
            Assert.Contains(logs, m => m.Contains("固化到点放行（绿灯，共 2小时）"));
        }
    }

    [Fact]
    public void PumpAfterDuration_WritesGreenAndLogs()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(2, 3), true);
            bus.Writes.Clear();

            _now += TimeSpan.FromMinutes(59);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(2, 3)!.Phase); // 差 1 分钟不放行

            _now += TimeSpan.FromMinutes(1);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(2, 3)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 2, 3), false));
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampGreen, 2, 3), true));
            Assert.Contains(logs, m => m.Contains("固化到点放行"));
        }
    }

    [Fact]
    public void TrayOffDuringCuring_ClearsLampsAndLogs()
    {
        var (bus, machine, logs) = Make();
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);   // 开计时（黄灯已写）
            bus.Writes.Clear();
            bus.SetInput(Tray(1, 1), false);  // 计时中取件

            Assert.Null(machine.GetStatus(1, 1)); // 回空闲（GetStatus 对空闲回 null）
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), false));
            // 绿灯从未点亮（开计时时的"防残留绿灯"写与灭灯写都被去重拦掉——
            // 稳态零冗余网络写正是去重语义），断言"没写过 true"而非"写过 false"
            Assert.DoesNotContain(bus.Writes,
                w => w.Key == Lamp(IoPointRole.LampGreen, 1, 1) && w.State);
            Assert.Contains(logs, m => m.Contains("计时中取件，计时作废"));
        }
    }

    [Fact]
    public void TrayOffWhenDone_ClearsGreenAndLogs()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 10 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(10);
            machine.Pump(_now);               // 放行（绿灯）
            bus.Writes.Clear();
            bus.SetInput(Tray(1, 1), false);  // 取件

            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampGreen, 1, 1), false));
            Assert.Contains(logs, m => m.Contains("取件完成"));
        }
    }

    [Fact]
    public void DuplicateTrayEdge_DoesNotResetTimer()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(30);
            machine.Pump(_now);
            bus.SetInput(Tray(1, 1), true);   // 传感器抖动重复到位边沿

            _now += TimeSpan.FromMinutes(30); // 累计 60：若被重置则才 30 分，不该放行
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
        }
    }

    [Fact]
    public void PumpIdempotent_NoDuplicateWrites()
    {
        var (bus, machine, _) = Make();
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);   // 黄灯写一次
            machine.Pump(_now);
            machine.Pump(_now);

            Assert.Single(bus.Writes, w => w.Key == Lamp(IoPointRole.LampYellow, 1, 1));
        }
    }

    // ---------- 光栅门控 ----------

    [Fact]
    public void GateOn_WaitsWhenGrillBlocked_ThenGrillEdgeStarts()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GrillGate = true });
        using (machine)
        {
            bus.SetInput(GrillL(1, 1), true);  // 人手在架内（左光栅亮）
            bus.SetInput(Tray(1, 1), true);    // 托盘到位

            var status = machine.GetStatus(1, 1)!;
            Assert.Equal(SlotPhase.WaitingGate, status.Phase);
            Assert.False(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("等光栅让空"));

            bus.SetInput(GrillL(1, 1), false); // 人手离开（右光栅没绑=null 视为让空）
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
        }
    }

    [Fact]
    public void GateOn_WaitingSlot_PumpFallbackStarts()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GrillGate = true });
        using (machine)
        {
            bus.SetInput(GrillL(1, 1), true);
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);

            // 光栅让空边沿错过（如断连期间）——快照已灭，Pump 兜底推进
            bus.SetSnapshotSilently(GrillL(1, 1), false);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
        }
    }

    [Fact]
    public void GateOn_NoGrillBound_StartsImmediately()
    {
        // 没绑光栅的仓位门控自动放行（快照取不到=视为让空，不卡流程）
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GrillGate = true });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
        }
    }

    // ---------- 计时中光栅报警（V0.0.63 客户口径：计时不变，报警复位） ----------

    [Fact]
    public void GrillDuringCuring_RaisesAlarm_TimerUntouched()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(30);
            machine.Pump(_now);               // 半程
            bus.Writes.Clear();

            bus.SetInput(GrillL(1, 1), true); // 计时中人手伸入
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase); // 相位不动（不停表）
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));      // 报警红灯
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), false));  // 黄灯让位
            Assert.Contains(logs, m => m.Contains("报警"));

            bus.Writes.Clear();
            bus.SetInput(GrillL(1, 1), true); // 冗余重复边沿：AlarmGrill 状态去重不出声
            Assert.Empty(bus.Writes);
        }
    }

    [Fact]
    public void GrillClearAfterAlarm_ResetsLampsAndKeepsPlannedEnd()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);    // t0 开计时
            _now += TimeSpan.FromMinutes(10);
            machine.Pump(_now);                // t0+10
            bus.SetInput(GrillL(1, 1), true);  // 报警（人手伸入）
            bus.SetInput(GrillL(1, 1), false); // 复位（人手离开）
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));     // 红灯灭
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));   // 黄灯复亮
            Assert.Contains(logs, m => m.Contains("报警复位"));

            _now += TimeSpan.FromMinutes(50);  // 仍按原计划 t0+60 到点
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase); // 报亮/复位均未动表
        }
    }

    [Fact]
    public void GrillAlarmWhenExpires_DoneTurnsGreenAndClearsRed()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);  // 人手一直在架内（计时照走）
            bus.Writes.Clear();

            _now += TimeSpan.FromMinutes(60);
            machine.Pump(_now);                // 报警中到点：绿灯放行，红灯让位

            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampGreen, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("报警随放行解除"));
        }
    }

    [Fact]
    public void GrillAlarmWhenTrayLeaves_IdleClearsRed()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);  // 报警
            bus.Writes.Clear();

            bus.SetInput(Tray(1, 1), false);   // 人没走直接端走托盘：计时作废，红灯随取件灭
            Assert.Null(machine.GetStatus(1, 1)); // 回空闲
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));
            Assert.Contains(logs, m => m.Contains("计时中取件，计时作废"));
        }
    }

    [Fact]
    public void GrillOnInWaitingOrDone_NoAlarm()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 10, GrillGate = true });
        using (machine)
        {
            bus.SetInput(GrillL(1, 1), true);  // 人手先在架内
            bus.SetInput(Tray(1, 1), true);    // 到位 → 门控等待（本来就在等，不算中途报警）
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampRed, 1, 1) && w.State);

            bus.SetInput(GrillL(1, 1), false); // 让空 → 开计时
            _now += TimeSpan.FromMinutes(10);
            machine.Pump(_now);                // 放行 → Done
            bus.Writes.Clear();
            bus.SetInput(GrillL(1, 1), true);  // 取件伸入（Done 是正常取件动作，不报警）
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampRed, 1, 1) && w.State);
        }
    }

    // ---------- 报警总开关（V0.0.90 用户拍板"关闭则不报警，默认开启"）：
    //            provider false=整条报警链静默（被挡吞掉/已挂的解除），
    //            重开与关闭都以每拍兜底/宿主广播双保险收敛；测试不传
    //            provider=null 恒开启=既有行为（既有用例即是回归）。 ----------

    [Fact]
    public void AlarmSwitchOff_BlockedDuringCuring_NoAlarmAtAll()
    {
        bool on = false;
        var (bus, machine, logs) = Make(alarmEnabledProvider: () => on);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);            // 开计时（黄灯）
            bus.Writes.Clear();
            bus.SetInput(GrillL(1, 1), true);          // 被挡边沿 → 吞掉（零报警）
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampRed, 1, 1) && w.State);
            Assert.DoesNotContain(bus.Writes, w => w.Key == Beacon(IoPointRole.BeaconRed) && w.State);
            Assert.DoesNotContain(bus.Writes, w => w.Key == Beacon(IoPointRole.Buzzer) && w.State);
            Assert.Empty(bus.Writes);                  // 完全静默=零网络写（滑块关闭即整链停）
        }
    }

    [Fact]
    public void AlarmSwitchOff_ExistingAlarm_ClearedImmediately()
    {
        bool on = true;
        var (bus, machine, logs) = Make(alarmEnabledProvider: () => on);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);          // 报警进态（红灯+塔灯红+蜂鸣）
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);

            on = false;                                // 用户在策略窗切【关】
            machine.ApplyAlarmSwitch();                // 宿主广播链立即收敛（不等心跳）
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconRed), false));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.Buzzer), false));
            Assert.Contains(logs, m => m.Contains("报警总开关已关闭"));
        }
    }

    [Fact]
    public void AlarmSwitchOff_PumpFallbackClearsExistingAlarm()
    {
        bool on = true;
        var (bus, machine, logs) = Make(alarmEnabledProvider: () => on);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);          // 报警进态
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);

            on = false;
            machine.Pump(_now);                        // 漏接广播也由每拍兜底当拍解除
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));
            Assert.Contains(logs, m => m.Contains("报警总开关已关闭"));
        }
    }

    [Fact]
    public void AlarmSwitchReopen_BlockedWhileSilent_AlarmCatchesUpOnPump()
    {
        bool on = false;
        var (bus, machine, logs) = Make(alarmEnabledProvider: () => on);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);          // 关闭期间被挡（吞掉，无报警）
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);

            on = true;
            machine.Pump(_now);                        // 重开 → 下一拍按快照补报（不等边沿）
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconRed), true));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.Buzzer), true));
            Assert.Contains(logs, m => m.Contains("光栅被挡"));
        }
    }

    // ---------- 光栅信号极性（V0.0.72：BlockedOn=遮挡 ON（缺省）/
    //            BlockedOff=遮挡 OFF（现场实测常闭光栅）——门控、报警、
    //            复位、重启复核全部经同一解释口，provider 每拍现取） ----------

    [Fact]
    public void PolarityBlockedOff_Gate_OffMeansBlocked_OnStarts()
    {
        // 现场口径"被挡=OFF"：门控等待时 OFF=挡（不推进），ON=让空才开计时。
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60, GrillGate = true },
            polarityProvider: () => GrillSignalPolarity.BlockedOff);
        using (machine)
        {
            // 上电基线：人手在架内（被挡=OFF）——托盘到位应入门控等待
            bus.SetSnapshotSilently(GrillL(1, 1), false);
            bus.SetSnapshotSilently(GrillR(1, 1), false);
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);

            bus.SetInput(GrillL(1, 1), true);    // ON=让空，另一侧仍挡 → 仍在等
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);

            bus.SetInput(GrillR(1, 1), true);    // 双侧让空 → 开计时
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.Contains(logs, m => m.Contains("开始固化计时"));
        }
    }

    [Fact]
    public void PolarityBlockedOff_Curing_OffEdgeAlarms_OnEdgeAutoResets()
    {
        // 计时中：OFF 边沿=被挡 → 红灯报警；ON 边沿=让空 → 自动复位（缺省 Auto）。
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            polarityProvider: () => GrillSignalPolarity.BlockedOff);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);      // 门控关，直接开计时
            bus.SetInput(GrillL(1, 1), false);   // OFF=被挡
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("光栅被挡"));
            bus.Writes.Clear();

            bus.SetInput(GrillL(1, 1), true);    // ON=让空 → 自动复位
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("报警复位"));
        }
    }

    [Fact]
    public void PolarityBlockedOff_Align_SnapshotOffIsBlocked()
    {
        // 重启对齐复核与 GrillSideText 同源：OFF=挡 → 恢复即报警（不能说反）。
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            polarityProvider: () => GrillSignalPolarity.BlockedOff);
        using (machine)
        {
            bus.SetSnapshotSilently(Tray(1, 1), true);
            bus.SetSnapshotSilently(GrillL(1, 1), false);   // 人手仍在（被挡=OFF）
            machine.AlignFromSnapshot();

            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("光栅被挡"));
        }
    }

    [Fact]
    public void Polarity_HotSwitch_NextPumpUsesNewInterpretation()
    {
        // provider 每拍现取：BlockedOn 下 ON=挡（报警）；切 BlockedOff 后
        // raw ON 变成"让空"，自动档下一拍兜底即复位——无需重建状态机。
        var polarity = new Boxed<GrillSignalPolarity>(GrillSignalPolarity.BlockedOn);
        var (bus, machine, _) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            polarityProvider: () => polarity.Value);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);   // BlockedOn：ON=挡 → 报警
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);

            polarity.Value = GrillSignalPolarity.BlockedOff;
            machine.Pump(_now.AddSeconds(1));
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);
        }
    }

    // ---------- 报警复位模式（V0.0.69：Auto=现行为让空即复位 / Manual=
    //            人工确认解除；队列边界：人工档让空不复位、Pump 兜底也不复位，
    //            唯一解除口=ManualResetGrillAlarm；到点放行/取件不见滞留） ----------

    [Fact]
    public void ManualMode_GrillClearEdges_PumpFallback_KeepsAlarm()
    {
        // 人工档双保险都不自动解除：让空边沿不复位（日志"待确认"），快照兜底
        // （SetSnapshotSilently+Pump，边沿错过的路径）同样不复位。
        var mode = new Boxed<GrillAlarmResetMode>(GrillAlarmResetMode.Manual);
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            resetModeProvider: () => mode.Value);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);  // 报警（红灯）
            bus.Writes.Clear();

            bus.SetInput(GrillL(1, 1), false); // 让空边沿：人工档不复位
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);   // 报警态保持
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampRed, 1, 1) && !w.State);
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampYellow, 1, 1) && w.State);
            Assert.Contains(logs, m => m.Contains("人工复位模式待确认"));

            // Pump 快照兜底路径：人工档也不自动复位（else 门槛在 Auto）
            machine.Pump(_now.AddSeconds(1));
            Assert.True(machine.GetStatus(1, 1)!.AlarmGrill);

            // 自动档瞬间切回（不重建状态机，provider 热切语义）：下一拍兜底回归自动
            mode.Value = GrillAlarmResetMode.Auto;
            machine.Pump(_now.AddSeconds(1));
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);  // 自动档让空即复位
        }
    }

    [Fact]
    public void ManualReset_ClearsAlarm_TimingUnaffected()
    {
        // 唯一解除口：人工确认→红灭黄复亮+蜂停（塔灯回绿），计时不动，原计划到点放行。
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            resetModeProvider: () => GrillAlarmResetMode.Manual);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);   // 报警
            bus.SetInput(GrillL(1, 1), false);  // 让空不复位（人工档）
            bus.Writes.Clear();

            Assert.True(machine.ManualResetGrillAlarm(1, 1));
            Assert.False(machine.GetStatus(1, 1)!.AlarmGrill);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.Buzzer), false)); // 蜂鸣停
            Assert.True(Wrote(bus.Writes, Beacon(IoPointRole.BeaconGreen), true)); // 回转绿
            Assert.Contains(logs, m => m.Contains("人工复位确认"));

            // 计时不动：开计时那一刻锁定的 60 分钟原样走完 → (1,1) 正常 Done
            bus.Writes.Clear();
            _now += TimeSpan.FromMinutes(60);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampGreen, 1, 1), true));
        }
    }

    [Fact]
    public void ManualReset_NotInAlarm_ReturnsFalse()
    {
        // 幂等安全：非报警态/未知仓位一律 false（重复点按钮无害）。
        var (bus, machine, _) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            resetModeProvider: () => GrillAlarmResetMode.Manual);
        using (machine)
        {
            Assert.False(machine.ManualResetGrillAlarm(1, 1)); // 未知仓位
            bus.SetInput(Tray(1, 1), true);                    // 计时中未报警
            Assert.False(machine.ManualResetGrillAlarm(1, 1)); // 非报警态（幂等 no-op）
            bus.SetInput(GrillL(1, 1), true);                  // 报警
            Assert.True(machine.ManualResetGrillAlarm(1, 1));  // 解除
            Assert.False(machine.ManualResetGrillAlarm(1, 1)); // 已解除→幂等 false
        }
    }

    [Fact]
    public void GetAlarmSlots_SortedByLevelThenRack()
    {
        // 弹窗清单编排的取数契约：报警清单按层→架升序（Level 主键，同层架升序）。
        var (bus, machine, _) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            resetModeProvider: () => GrillAlarmResetMode.Manual);
        using (machine)
        {
            bus.SetInput(Tray(1, 2), true); bus.SetInput(GrillL(1, 2), true);
            bus.SetInput(Tray(2, 1), true); bus.SetInput(GrillL(2, 1), true);
            bus.SetInput(Tray(1, 1), true); bus.SetInput(GrillL(1, 1), true);
            bus.SetInput(Tray(2, 2), true); bus.SetInput(GrillL(2, 2), true);

            var alarms = machine.GetAlarmSlots().Select(a => (a.Rack, a.Level)).ToList();
            // 排序契约（Coordinator 弹窗同源）：层号主序 → 同层架号升序
            Assert.Equal([(1, 1), (2, 1), (1, 2), (2, 2)], alarms);
        }
    }

    [Fact]
    public void AlignGrillBlocked_RestartsCuringWithAlarm()
    {
        // 重启对齐路径（StartCuring 复核）：托盘在架 + 人手还在（光栅挡）→ 开计时即报警
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetSnapshotSilently(Tray(1, 1), true);
            bus.SetSnapshotSilently(GrillL(1, 1), true);
            machine.AlignFromSnapshot();

            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("报警"));
        }
    }

    [Fact]
    public void GrillClearAfterAlarm_ResetsOnlyWhenBothSidesClear()
    {
        // 双光栅组合口径：一侧让空另一侧仍挡=人手还在架区，不复位；
        // 全让空才复位（与门控放行同源 GrillClear 检查）。
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);  // 左挡 → 报警
            bus.SetInput(GrillR(1, 1), true);  // 右也挡（已报警态短路，无新写）
            bus.Writes.Clear();

            bus.SetInput(GrillL(1, 1), false); // 左让空、右仍挡 → 不复位
            Assert.DoesNotContain(bus.Writes,
                w => w.Key == Lamp(IoPointRole.LampRed, 1, 1) && w.State == false);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);

            bus.SetInput(GrillR(1, 1), false); // 双侧让空 → 复位
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
        }
    }

    [Fact]
    public void GrillClearAlarm_SnapshotFallbackResetsWhenEdgeMissed()
    {
        // 快照兜底复位（V0.0.64）：真机让空边沿可能错过（让空与其他变化同拍/
        // 掉线期间）——用 SetSnapshotSilently 模拟"快照已双让空但无 OFF 边沿"，
        // Pump 心跳必须按快照复位，红灯不再挂到到点/取件。复位不动计时。
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);  // 报警（人手伸入）
            bus.SetInput(GrillR(1, 1), true);
            bus.Writes.Clear();

            bus.SetSnapshotSilently(GrillL(1, 1), false); // 快照直改：边沿错过的让空
            bus.SetSnapshotSilently(GrillR(1, 1), false);
            machine.Pump(_now);                // 心跳兜底 → 复位

            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase); // 相位不动
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));  // 红灯灭
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true)); // 黄灯复亮
            Assert.Contains(logs, m => m.Contains("报警复位"));
        }
    }

    [Fact]
    public void SteadyCuringPump_ZeroNetworkWrites()
    {
        // 稳态零网络写（铁律 4 的状态机侧锁定）：Curing 稳态（含红灯补灭记账）
        // 去重后，心跳 Pump 不再产生任何灯写——防未来有人把补写改成每拍必写。
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);    // 开计时（记录黄 true/绿 false）
            machine.Pump(_now);                // 首拍：红灯补灭等记账巡回
            bus.Writes.Clear();

            machine.Pump(_now);                // 次拍起：稳态零网络写
            Assert.Empty(bus.Writes);
        }
    }

    // ---------- 自愈 ----------

    [Fact]
    public void WriteFailure_RetriedNextPump()
    {
        var (bus, machine, _) = Make();
        using (machine)
        {
            bus.WriteSucceeds = false;
            bus.SetInput(Tray(1, 1), true);   // 黄灯写失败（不记账）
            Assert.Empty(bus.Writes);

            bus.WriteSucceeds = true;
            machine.Pump(_now);               // 心跳补写
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
        }
    }

    [Fact]
    public void UnboundLamp_WriteFails_NoCrash()
    {
        // 总线一直写失败（点未绑定/断连）：状态机照常推进，不炸不卡
        var (bus, machine, _) = Make();
        using (machine)
        {
            bus.WriteSucceeds = false;
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(1440);   // 兜底时长 1440 分钟（24 小时）到点
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
        }
    }

    [Fact]
    public void AlignSnapshot_TrayPresent_RestartsCuring()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetSnapshotSilently(Tray(3, 2), true); // 重启场景：只给快照（无边沿）
            machine.AlignFromSnapshot();

            Assert.Equal(SlotPhase.Curing, machine.GetStatus(3, 2)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 3, 2), true));
            Assert.Contains(logs, m => m.Contains("重启对齐"));

            // 幂等：重复对齐不动已在流程中的仓位
            _now += TimeSpan.FromMinutes(10);
            machine.AlignFromSnapshot();
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(3, 2)!.Phase);
        }
    }

    // ---------- 策略热切换 ----------

    [Fact]
    public void PolicyHotSwap_RunningSlotKeepsOldMinutes()
    {
        // 可变策略源：模拟"策略窗激活新策略"的热切换
        var bus = new ScriptedPointBus();
        var provider = new Boxed<CuringPolicy?>(new CuringPolicy { Name = "A", GlobalMinutes = 60 });
        var machine = new SlotCuringMachine(bus, () => provider.Value, clock: () => _now);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e); // 宿主转发
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);   // 按 A（60 分）开计时
            provider.Value = new CuringPolicy { Name = "B", GlobalMinutes = 1 }; // 热切 B

            _now += TimeSpan.FromMinutes(1);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase); // 在制品不受新策略影响

            _now += TimeSpan.FromMinutes(59);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);   // 仍按 A 的 60 分走完
        }
    }

    [Fact]
    public void PolicyHotChange_ExtendsInFlightCuring()
    {
        // 宿主收口（策略窗保存后 ApplyPolicyHotChange）：在制单向上调——
        // 旧锁定 60 分已过 30 分，热更后新解析 1440 分生效（不放行、锁定值上调）
        var bus = new ScriptedPointBus();
        var logs = new List<string>();
        var provider = new Boxed<CuringPolicy?>(new CuringPolicy { Name = "A", GlobalMinutes = 60 });
        var machine = new SlotCuringMachine(bus, () => provider.Value,
            clock: () => _now, log: logs.Add);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e); // 宿主转发
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);   // 按 60 分锁定开计时
            _now += TimeSpan.FromMinutes(30);
            machine.Pump(_now);

            provider.Value = new CuringPolicy { Name = "B", GlobalMinutes = 1440 }; // 24 小时
            machine.ApplyPolicyHotChange();
            Assert.Contains(logs, m => m.Contains("策略热更"));

            _now += TimeSpan.FromMinutes(30); // 旧锁定时长到点时刻——被延长顶掉，不放行
            machine.Pump(_now);
            var st = machine.GetStatus(1, 1)!;
            Assert.Equal(SlotPhase.Curing, st.Phase);
            Assert.Equal(1440, st.TotalMinutes);  // 锁定值已上调
            Assert.Equal(1380, st.RemainMinutes); // 剩 1440-30=1380

            _now += TimeSpan.FromMinutes(1380);   // 新时长到点才放行
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
        }
    }

    [Fact]
    public void PolicyHotChange_Shorten_Ignored()
    {
        // 工艺红线：在制调小一律不动（调小立即生效=把没固化满的货提前放行）
        var bus = new ScriptedPointBus();
        var provider = new Boxed<CuringPolicy?>(new CuringPolicy { Name = "A", GlobalMinutes = 60 });
        var machine = new SlotCuringMachine(bus, () => provider.Value, clock: () => _now);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(30);
            machine.Pump(_now);

            provider.Value = new CuringPolicy { Name = "B", GlobalMinutes = 5 }; // 调小
            machine.ApplyPolicyHotChange();   // 静默忽略（无延长日志，零动作）

            _now += TimeSpan.FromMinutes(5);  // 调小后的"到点"时刻——必须不放行
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.Equal(60, machine.GetStatus(1, 1)!.TotalMinutes); // 仍锁定 60

            _now += TimeSpan.FromMinutes(25); // 旧 60 分走完才放行
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
        }
    }

    [Fact]
    public void PolicyHotChange_PersistsExtendedMinutes()
    {
        // 延长后抛 RuntimeChanged 边沿（宿主据此把延长后的时长写库）：
        // 断电恢复按延长后的时长续算（不回退旧值）
        var bus = new ScriptedPointBus();
        var provider = new Boxed<CuringPolicy?>(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        var persisted = new List<(int Rack, int Level)>();
        var machine = new SlotCuringMachine(bus, () => provider.Value, clock: () => _now);
        machine.RuntimeChanged += (rack, level) => persisted.Add((rack, level));
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        using (machine)
        {
            bus.SetInput(Tray(2, 1), true);   // 开计时 60 分
            persisted.Clear();
            provider.Value = new CuringPolicy { Name = "T2", GlobalMinutes = 1440 };
            machine.ApplyPolicyHotChange();

            Assert.Equal(1440, machine.GetStatus(2, 1)!.TotalMinutes);  // 时长已延长
            Assert.Contains((2, 1), persisted);                          // 边沿抛给宿主写库
        }
    }

    [Fact]
    public void PolicyHotChange_NonCuringSlots_Unaffected()
    {
        // 边界：Done（已放行）与 WaitingGate（没开计时）不做在制热更——
        // Gate 开计时那一刻会重新按当前策略解析（热更后开计时自然是新时长）
        var bus = new ScriptedPointBus();
        var provider = new Boxed<CuringPolicy?>(new CuringPolicy { Name = "A", GlobalMinutes = 60 });
        var machine = new SlotCuringMachine(bus, () => provider.Value, clock: () => _now);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);          // 1-1：60 分到点放行（Done）
            _now += TimeSpan.FromMinutes(60);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);

            provider.Value = new CuringPolicy { Name = "B", GlobalMinutes = 60, GrillGate = true };
            // 常闭口径（不注入极性 provider → 状态机缺省）：OFF=被挡。
            bus.SetInput(GrillL(3, 1), false);       // 3-1：先挡光栅（托盘边沿时才会进门控等待）
            bus.SetInput(Tray(3, 1), true);
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(3, 1)!.Phase);

            provider.Value = new CuringPolicy { Name = "C", GlobalMinutes = 1440, GrillGate = true };
            machine.ApplyPolicyHotChange();          // Done/Gate 都不动
            Assert.Equal(60, machine.GetStatus(1, 1)!.TotalMinutes);  // Done 保持旧锁定

            bus.SetInput(GrillL(3, 1), true);        // 光栅让空（常闭：ON=让空）→ 开计时现取新策略 1440
            machine.Pump(_now);
            var opened = machine.GetStatus(3, 1)!;
            Assert.Equal(SlotPhase.Curing, opened.Phase);
            Assert.Equal(1440, opened.TotalMinutes);
        }
    }

    // ---------- 计时状态持久化 / 重启恢复（V0.0.129：宿主驱动，DB 为唯一真源） ----------

    /// <summary>
    /// 持久化用例的公共装配：状态机 + 捕获 RuntimeChanged 边沿（宿主写库的替身）。
    /// 恢复源由 restoreProvider 注入（宿主从数据库读回的替身）。
    /// </summary>
    private (ScriptedPointBus Bus, SlotCuringMachine Machine, List<string> Logs,
        List<(int Rack, int Level)> Persisted) MakePersisted(
        CuringPolicy? policy = null,
        IReadOnlyDictionary<(int, int), SlotRuntimeState>? restore = null)
    {
        var bus = new ScriptedPointBus();
        var logs = new List<string>();
        var persisted = new List<(int Rack, int Level)>();
        var p = policy ?? new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var machine = new SlotCuringMachine(bus, () => p, clock: () => _now, log: logs.Add,
            restoreProvider: () => restore);
        machine.RuntimeChanged += (rack, level) => persisted.Add((rack, level));
        bus.PointChanged += (_, e) => machine.OnPointChanged(e); // 宿主转发
        return (bus, machine, logs, persisted);
    }

    [Fact(DisplayName = "状态变化抛RuntimeChanged边沿（宿主据此写库）")]
    public void Persist_StartAndDone_RaisesRuntimeChanged()
    {
        var (bus, machine, _, persisted) = MakePersisted(
            new CuringPolicy { Name = "T", GlobalMinutes = 10 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true); // 开计时 → 抛边沿
            Assert.Contains((1, 1), persisted);

            persisted.Clear();
            _now += TimeSpan.FromMinutes(10);
            machine.Pump(_now);             // 到点放行 → 再抛边沿
            Assert.Contains((1, 1), persisted);
        }
    }

    [Fact(DisplayName = "重启恢复_按注入记录续算剩余分钟")]
    public void Persist_Restart_RestoresRemainingMinutes()
    {
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var (bus, machine1, _, _) = MakePersisted(policy);
        using (machine1)
        {
            bus.SetInput(Tray(1, 1), true);   // 8:00 开计时（StartedAt=8:00, 60 分）
        }
        _now += TimeSpan.FromMinutes(30);     // 8:30：模拟断电 30 分钟（时间流逝）

        // "重启"：全新状态机（内存全丢），对齐时按宿主注入的恢复记录续算
        var restore = new Dictionary<(int, int), SlotRuntimeState>
        {
            [(1, 1)] = new SlotRuntimeState(1, 1, SlotPhase.Curing,
                _now.AddMinutes(-30), 60, null),
        };
        var machine2 = new SlotCuringMachine(bus, () => policy, clock: () => _now,
            restoreProvider: () => restore);
        using (machine2)
        {
            machine2.AlignFromSnapshot();
            var status = machine2.GetStatus(1, 1)!;
            Assert.Equal(SlotPhase.Curing, status.Phase);
            Assert.Equal(30, status.RemainMinutes); // 断电 30 分钟已计入，剩 30
        }
    }

    [Fact(DisplayName = "重启恢复_已到点保持放行绿灯")]
    public void Persist_DoneRestart_RestoresGreen()
    {
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 10 };
        var (bus, machine1, _, _) = MakePersisted(policy);
        using (machine1)
        {
            bus.SetInput(Tray(2, 1), true);
            _now += TimeSpan.FromMinutes(10);
            machine1.Pump(_now);              // 到点放行
        }
        bus.Writes.Clear();

        var restore = new Dictionary<(int, int), SlotRuntimeState>
        {
            [(2, 1)] = new SlotRuntimeState(2, 1, SlotPhase.Done,
                _now.AddMinutes(-10), 10, null),
        };
        var machine2 = new SlotCuringMachine(bus, () => policy, clock: () => _now,
            restoreProvider: () => restore);
        using (machine2)
        {
            machine2.AlignFromSnapshot();     // 重启恢复：托盘还在架 → 保持放行
            Assert.Equal(SlotPhase.Done, machine2.GetStatus(2, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampGreen, 2, 1), true)); // 绿灯重写
        }
    }

    [Fact(DisplayName = "无恢复源_按重新计时处理（不放行没固化够的货）")]
    public void Persist_NoRestoreSource_Recounts()
    {
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var (bus, machine1, logs, _) = MakePersisted(policy);
        using (machine1)
        {
            bus.SetInput(Tray(1, 1), true);
        }
        _now += TimeSpan.FromMinutes(50);

        // 宿主未注入恢复源（首次启动/库里无该库位行）→ 重计
        var machine2 = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add);
        using (machine2)
        {
            machine2.AlignFromSnapshot();
            Assert.Contains(logs, m => m.Contains("重新开始计时"));
            Assert.Equal(60, machine2.GetStatus(1, 1)!.RemainMinutes); // 重新计满 60 分
        }
    }

    [Fact(DisplayName = "恢复记录脏数据_丢弃走重新计时")]
    public void Persist_InvalidRestoreRecord_FallsBackToRecount()
    {
        var bus = new ScriptedPointBus();
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var logs = new List<string>();
        // 脏记录：锁定时长 ≤0 → 视为无效
        var restore = new Dictionary<(int, int), SlotRuntimeState>
        {
            [(1, 1)] = new SlotRuntimeState(1, 1, SlotPhase.Curing, _now, 0, null),
        };
        bus.SetSnapshotSilently(Tray(1, 1), true); // 预置托盘在架

        var machine = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add,
            restoreProvider: () => restore);
        using (machine)
        {
            machine.AlignFromSnapshot();
            Assert.Contains(logs, m => m.Contains("重新开始计时")); // 兜底重计，不卡流程
        }
    }

    [Fact(DisplayName = "恢复数据未就绪_本次对齐整体延后（不清零已固化时长）")]
    public void Persist_RestoreNotReady_DefersAlign()
    {
        // 竞态闸：总线连接可能早于数据库读取完成——此刻 provider 返回 null，
        // 状态机必须**什么都不做**（不能"重新计时"把已固化时长清零）。
        var bus = new ScriptedPointBus();
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var logs = new List<string>();
        bus.SetSnapshotSilently(Tray(1, 1), true); // 托盘在架

        var machine = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add,
            restoreProvider: () => null);   // 恢复数据尚未就绪
        using (machine)
        {
            machine.AlignFromSnapshot();

            // 关键：仓位仍为空（未重新计时），等宿主读完库后再对齐
            Assert.Null(machine.GetStatus(1, 1));
            Assert.Contains(logs, m => m.Contains("尚未就绪"));
            Assert.DoesNotContain(logs, m => m.Contains("重新开始计时"));
        }
    }

    [Fact(DisplayName = "恢复未就绪_首轮托盘边沿不得重计（等对齐按记录续算）")]
    public void Persist_PointEdgeWhileRestorePending_DoesNotRecount()
    {
        // V0.0.130 现场根因回归：ConnectionChanged(true) 触发对齐时恢复数据未就绪
        // （延后），同一轮 PollOnce 紧跟的"托盘在架"边沿绝不能走 OnTrayArrived 重计。
        var bus = new ScriptedPointBus();
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var logs = new List<string>();
        Dictionary<(int, int), SlotRuntimeState>? source = null; // 恢复数据尚未就绪
        var machine = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add,
            restoreProvider: () => source);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e); // 宿主转发
        using (machine)
        {
            machine.AlignFromSnapshot();          // 未就绪 → 整体延后
            bus.SetInput(Tray(1, 1), true);       // 同一拍紧跟的首轮托盘在架边沿
            Assert.Null(machine.GetStatus(1, 1)); // 不得按"新到位"开计时
            Assert.DoesNotContain(logs, m => m.Contains("重新开始计时"));
            Assert.DoesNotContain(logs, m => m.Contains("开始固化计时"));

            // 宿主读完库：恢复记录就绪（30 分钟前开计时，共 60 分）→ 宿主重试对齐
            source = new Dictionary<(int, int), SlotRuntimeState>
            {
                [(1, 1)] = new SlotRuntimeState(1, 1, SlotPhase.Curing,
                    _now.AddMinutes(-30), 60, null),
            };
            machine.AlignFromSnapshot();
            var status = machine.GetStatus(1, 1)!;
            Assert.Equal(SlotPhase.Curing, status.Phase);
            Assert.Equal(30, status.RemainMinutes); // 续算：断电 30 分钟已计入
            Assert.Contains(logs, m => m.Contains("重启恢复"));
        }
    }

    [Fact(DisplayName = "恢复已就绪但快照尚无托盘_首次托盘边沿按恢复记录续算")]
    public void Persist_RestoreReady_FirstTrayEdgeRestoresFromRecord()
    {
        // 恢复数据已就绪，但启动对齐时快照里还没有托盘（总线未连上 / 部分耦合器
        // 离线 → 永远不触发 ConnectionChanged(true)）——首次托盘边沿按记录续算，
        // 不能从满时长重新计时。
        var bus = new ScriptedPointBus();
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var logs = new List<string>();
        var source = new Dictionary<(int, int), SlotRuntimeState>
        {
            [(1, 1)] = new SlotRuntimeState(1, 1, SlotPhase.Curing,
                _now.AddMinutes(-20), 60, null),
        };
        var machine = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add,
            restoreProvider: () => source);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        using (machine)
        {
            machine.AlignFromSnapshot();          // 快照里没有托盘 → 不处理任何仓位
            Assert.Null(machine.GetStatus(1, 1));

            bus.SetInput(Tray(1, 1), true);       // 首次看到托盘在架
            var status = machine.GetStatus(1, 1)!;
            Assert.Equal(SlotPhase.Curing, status.Phase);
            Assert.Equal(40, status.RemainMinutes); // 续算：已固化 20 分钟
            Assert.DoesNotContain(logs, m => m.Contains("重新开始计时"));
        }
    }

    [Fact(DisplayName = "恢复记录消费后离开再到位_走新计时不复活旧记录")]
    public void Persist_AfterRestoredTrayLeft_NewTrayStartsFresh()
    {
        var bus = new ScriptedPointBus();
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var logs = new List<string>();
        var source = new Dictionary<(int, int), SlotRuntimeState>
        {
            [(1, 1)] = new SlotRuntimeState(1, 1, SlotPhase.Curing,
                _now.AddMinutes(-20), 60, null),
        };
        var machine = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add,
            restoreProvider: () => source);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        using (machine)
        {
            machine.AlignFromSnapshot();
            bus.SetInput(Tray(1, 1), true);       // 首次边沿 → 按恢复记录续算（剩 40）
            Assert.Equal(40, machine.GetStatus(1, 1)!.RemainMinutes);

            bus.SetInput(Tray(1, 1), false);      // 托盘离开（恢复态结束）
            Assert.Null(machine.GetStatus(1, 1));

            bus.SetInput(Tray(1, 1), true);       // 新托盘到位（源里旧记录仍在，不得复活）
            Assert.Equal(60, machine.GetStatus(1, 1)!.RemainMinutes); // 新计时满 60 分
        }
    }

    [Fact(DisplayName = "重启恢复_光栅仍被挡时重新报警")]
    public void RestoreRecord_GrillStillBlocked_ReraisesAlarm()
    {
        // 恢复路径复核：重启恢复计时 + 人手仍在架内 → 重新报警
        var bus = new ScriptedPointBus();
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var logs = new List<string>();
        // 常闭口径（V0.0.99 用户现场实测为缺省）：OFF=被挡 ——本例不注入
        // 极性 provider，走状态机缺省，故用电平 false 表示"人手还在架内"。
        bus.SetSnapshotSilently(Tray(1, 1), true);   // 重启时托盘还在架
        bus.SetSnapshotSilently(GrillL(1, 1), false); // 重启时人手还在架内
        var restore = new Dictionary<(int, int), SlotRuntimeState>
        {
            [(1, 1)] = new SlotRuntimeState(1, 1, SlotPhase.Curing,
                _now.AddMinutes(-10), 60, null),
        };
        var machine = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add,
            restoreProvider: () => restore);
        using (machine)
        {
            machine.AlignFromSnapshot();

            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("报警"));
        }
    }


    [Fact(DisplayName = "蜂鸣器报警监听_报警触发与解除的写入结果进日志")]
    public void BuzzerWrite_AlarmAndReset_LogsWriteResult()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);    // 开计时
            bus.SetInput(GrillL(1, 1), true);  // 常开极性：ON=被挡 → 报警（红灯 + 蜂鸣长鸣）
            Assert.Contains(logs, m => m.Contains("机台蜂鸣器") && m.Contains("报警长鸣 ON")
                && m.Contains("写入成功") && m.Contains("报警已真实触发"));

            bus.SetInput(GrillL(1, 1), false); // 让空 → 自动复位（蜂鸣停）
            Assert.Contains(logs, m => m.Contains("机台蜂鸣器") && m.Contains("报警解除 OFF")
                && m.Contains("写入成功"));
        }
    }

    [Fact(DisplayName = "蜂鸣器报警监听_写入失败进日志且连续补写不刷屏")]
    public void BuzzerWrite_Failure_LogsOnceNotSpam()
    {
        var bus = new ScriptedPointBus { WriteSucceeds = false };
        var policy = new CuringPolicy { Name = "T", GlobalMinutes = 60 };
        var logs = new List<string>();
        var machine = new SlotCuringMachine(bus, () => policy, clock: () => _now, log: logs.Add,
            grillPolarityProvider: () => GrillSignalPolarity.BlockedOn);
        bus.PointChanged += (_, e) => machine.OnPointChanged(e);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true); // 被挡 → 报警，但写入全部失败
            Assert.Contains(logs, m => m.Contains("机台蜂鸣器") && m.Contains("报警长鸣 ON 写入失败"));

            int failCount = logs.Count(m => m.Contains("报警长鸣 ON 写入失败"));
            Assert.Equal(1, failCount);
            for (int i = 0; i < 5; i++)
            {
                _now = _now.AddSeconds(1);
                machine.Pump(_now); // 失败不记账 → 每拍重试，但日志不得重复刷屏
            }
            Assert.Equal(failCount, logs.Count(m => m.Contains("报警长鸣 ON 写入失败")));
        }
    }

    /// <summary>可变策略源（热切换测试用的小盒子）。</summary>
    private sealed class Boxed<T>
    {
        public Boxed(T value) => Value = value;
        public T Value { get; set; }
    }

    // ---------- 过账挂点事件（P3.2 后半：真实边沿发 / 重启对齐不发） ----------

    [Fact]
    public void TrayArrivedEvent_FiresOnRealEdge_NotOnRestartAlign()
    {
        var (bus, machine, _) = Make();
        var arrived = new List<(int Rack, int Level)>();
        machine.TrayArrived += (r, l) => arrived.Add((r, l));
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true); // 真实边沿
            Assert.Single(arrived);
            Assert.Equal((1, 1), arrived[0]);

            // 重启对齐：托盘在架但状态机空闲（模拟断电重启）——不发进站
            var bus2 = new ScriptedPointBus();
            bus2.SetSnapshotSilently(Tray(2, 2), true);
            var machine2 = new SlotCuringMachine(bus2, () => (CuringPolicy?)null,
                clock: () => _now, log: _ => { });
            machine2.TrayArrived += (r, l) => arrived.Add((r, l));
            using (machine2)
            {
                machine2.AlignFromSnapshot();
                Assert.Single(arrived); // 对齐不发——防 MES 重复过账
            }
        }
    }

    [Fact]
    public void CuringStartedEvent_FiresOnGateRelease()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GrillGate = true });
        var started = new List<(int Rack, int Level)>();
        machine.CuringStarted += (r, l) => started.Add((r, l));
        using (machine)
        {
            bus.SetInput(GrillL(1, 1), true);  // 先占住光栅（人手在架内）
            bus.SetInput(Tray(1, 1), true);    // 到位 → 等放行
            Assert.Empty(started);             // 还没开计时
            bus.SetInput(GrillL(1, 1), false); // 光栅让空 → 开计时
            Assert.Single(started);
        }
    }

    [Fact]
    public void TrayLeftEvent_CarriesPhaseAndCuredSeconds()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        var lefts = new List<(int Rack, int Level, SlotPhase Phase, int Seconds)>();
        machine.TrayLeft += (r, l, p, s) => lefts.Add((r, l, p, s));
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(30);
            bus.SetInput(Tray(1, 1), false); // 计时中取件：实际经过 30 分钟
            Assert.Single(lefts);
            Assert.Equal((1, 1, SlotPhase.Curing, 1800), lefts[0]);

            // 到点放行后取件：带计划时长（60 分钟 = 3600 秒）
            bus.SetInput(Tray(2, 1), true);
            _now += TimeSpan.FromMinutes(60);
            machine.Pump(_now);              // 到点放行
            bus.SetInput(Tray(2, 1), false); // 取件
            Assert.Equal(2, lefts.Count);
            Assert.Equal((2, 1, SlotPhase.Done, 3600), lefts[1]);
        }
    }

    // ---------- 上料抑制（V0.0.97：正在上料的库位不报光栅报警） ----------
    // 上料时操作员的手和产品会挡住光栅，报了是误报；上料结束（二次扫同库位码）
    // 后光栅被挡才是真报警。

    [Fact(DisplayName = "上料抑制：该库位正在上料时光栅被挡不报警（红灯不亮/清单空）")]
    public void LoadPending_GrillBlocked_NoAlarm()
    {
        var (bus, machine, logs) = Make(loadPendingProvider: (r, l) => true);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);        // 托盘到位 → 开计时
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);

            bus.SetInput(GrillL(1, 1), true);      // 光栅被挡（手在架内放产品）
            Assert.Empty(machine.GetAlarmSlots());                       // 不报警
            Assert.DoesNotContain(bus.Writes,
                w => w.Key == Lamp(IoPointRole.LampRed, 1, 1) && w.State); // 红灯不亮
            Assert.DoesNotContain(logs, m => m.Contains("光栅被挡"));      // 零报警日志
        }
    }

    [Fact(DisplayName = "上料抑制解除：下一拍按快照补报（不漏报）")]
    public void LoadPending_Released_ThenAlarmRaised()
    {
        bool pending = true;
        var (bus, machine, logs) = Make(loadPendingProvider: (r, l) => pending);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);      // 上料中：被挡不报
            Assert.Empty(machine.GetAlarmSlots());

            pending = false;                       // 上料确认（二次扫库位码）
            machine.Pump(_now);                    // 下一拍：按快照补报
            Assert.Single(machine.GetAlarmSlots());
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
        }
    }

    [Fact(DisplayName = "上料抑制只作用于本库位：别的库位照常报警")]
    public void LoadPending_OnlyAffectsTargetSlot()
    {
        var (bus, machine, logs) = Make(loadPendingProvider: (rack, level) => rack == 1);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(Tray(2, 1), true);
            bus.SetInput(GrillL(1, 1), true);      // 1-1 上料中 → 不报
            bus.SetInput(GrillL(2, 1), true);      // 2-1 正常固化 → 报
            Assert.Single(machine.GetAlarmSlots());
            Assert.Equal(2, machine.GetAlarmSlots()[0].Rack);
        }
    }

    // ---------- 报警终止（V0.0.97：报警确认后人工停表） ----------

    [Fact(DisplayName = "终止计时：整个库位停表（黄灯灭/不放绿灯），返回实际固化秒数")]
    public void TerminateCuring_StopsTimerAndReportsCuredSeconds()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(25);
            machine.Pump(_now);

            Assert.True(machine.TerminateCuring(1, 1, out int curedSeconds));
            Assert.Equal(25 * 60, curedSeconds);
            var status = machine.GetStatus(1, 1)!;
            Assert.Equal(SlotPhase.Terminated, status.Phase);
            Assert.True(status.Terminated);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), false));
            Assert.DoesNotContain(bus.Writes,
                w => w.Key == Lamp(IoPointRole.LampGreen, 1, 1) && w.State);

            // 终止后不再等到点放行（计时真的停了）
            _now += TimeSpan.FromMinutes(60);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Terminated, machine.GetStatus(1, 1)!.Phase);
        }
    }

    [Fact(DisplayName = "终止计时：托盘离开按实际固化时长记账（不足计划时长）")]
    public void TerminateCuring_TrayLeft_ReportsActualCuredSeconds()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        var lefts = new List<(int Rack, int Level, SlotPhase Phase, int Seconds)>();
        using (machine)
        {
            machine.TrayLeft += (r, l, p, s) => lefts.Add((r, l, p, s));
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromMinutes(30);
            machine.Pump(_now);
            machine.TerminateCuring(1, 1, out _);

            bus.SetInput(Tray(1, 1), false);   // 取件
            Assert.Single(lefts);
            Assert.Equal((1, 1, SlotPhase.Terminated, 1800), lefts[0]);
        }
    }

    [Fact(DisplayName = "终止计时：不在计时中的仓位返回 false（幂等安全）")]
    public void TerminateCuring_NotCuring_ReturnsFalse()
    {
        var (bus, machine, logs) = Make();
        using (machine)
        {
            Assert.False(machine.TerminateCuring(1, 1, out _));   // 空位
            bus.SetInput(Tray(1, 1), true);
            machine.TerminateCuring(1, 1, out _);
            Assert.False(machine.TerminateCuring(1, 1, out _));   // 已终止：重复调用 no-op
        }
    }

    [Fact(DisplayName = "取出前已固化秒数：按相位取值（计时中/已放行/已终止）")]
    public void GetCuredSeconds_ByPhase()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            Assert.Equal(0, machine.GetCuredSeconds(1, 1));       // 空位
            bus.SetInput(Tray(1, 1), true);
            _now += TimeSpan.FromSeconds(25);
            Assert.Equal(25, machine.GetCuredSeconds(1, 1));      // Curing：开计时至今

            // Done：到点放行后按本轮锁定时长（60 分 = 3600 秒）
            _now += TimeSpan.FromMinutes(60);
            machine.Pump(_now);
            Assert.Equal(SlotPhase.Done, machine.GetStatus(1, 1)!.Phase);
            Assert.Equal(3600, machine.GetCuredSeconds(1, 1));

            // Terminated：开计时→终止时刻（停表后不再随当前时钟增长）
            bus.SetInput(Tray(2, 1), true);
            _now += TimeSpan.FromSeconds(42);
            Assert.True(machine.TerminateCuring(2, 1, out int termSeconds));
            Assert.Equal(42, termSeconds);
            _now += TimeSpan.FromMinutes(10);
            Assert.Equal(42, machine.GetCuredSeconds(2, 1));
        }
    }

    [Fact(DisplayName = "取出前已固化秒数：等门控未开计时为 0")]
    public void GetCuredSeconds_WaitingGate_IsZero()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60, GrillGate = true });
        using (machine)
        {
            bus.SetInput(GrillL(1, 1), true);   // 被挡（本组剧本常开极性：ON=挡）
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);
            Assert.Equal(0, machine.GetCuredSeconds(1, 1));
        }
    }

    // ---------- 报警产生边沿（V0.0.97：追溯库打"经历过报警"标记） ----------

    [Fact(DisplayName = "报警产生边沿：只在真正亮起时抛一次")]
    public void GrillAlarmRaised_FiresOnceOnAlarm()
    {
        var (bus, machine, logs) = Make();
        var raised = new List<(int Rack, int Level)>();
        using (machine)
        {
            machine.GrillAlarmRaised += (r, l) => raised.Add((r, l));
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);
            Assert.Equal(new[] { (1, 1) }, raised.ToArray());

            bus.SetInput(GrillR(1, 1), true);   // 另一侧也被挡：仍在报警态，不重复抛
            Assert.Single(raised);
        }
    }

    // ---------- 灯写账本清口（V0.0.106 原语化接入：换总线/断连对齐后强制重写） ----------
    // 背景：灯写账本换库 DedupEffectSink（同值跳过/失败补写语义不变），并补上
    // 原实现没有的清账口——耦合器断电重启后灯实际全灭而账本仍记"已写"，
    // Attach（换总线）与 AlignFromSnapshot（断连恢复/重启对齐）时清账强制
    // 下轮 Pump 全量补写一轮，稳态去重随后恢复零网络写。

    [Fact(DisplayName = "换总线清账：Attach 后稳态灯被强制重写一轮")]
    public void Attach_ClearsLampBook_ForcesRewrite()
    {
        var (bus, machine, logs) = Make();
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);           // 开计时（黄灯写入账本）
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);

            bus.Writes.Clear();
            machine.Pump(_now);                       // 稳态心跳：同值跳过零网络写
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampYellow, 1, 1));

            var newBus = new ScriptedPointBus();
            machine.Attach(newBus);                   // 换总线：旧账作废
            machine.Pump(_now);                       // 清账后心跳：黄灯强制重写
            Assert.True(Wrote(newBus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true),
                "换总线后账本已清，下轮 Pump 应对已记账灯全量补写");
            Assert.True(Wrote(newBus.Writes, Lamp(IoPointRole.LampRed, 1, 1), false));

            newBus.Writes.Clear();
            machine.Pump(_now);                       // 补写一轮后账本重记：去重恢复零网络写
            Assert.DoesNotContain(newBus.Writes, w => w.Key == Lamp(IoPointRole.LampYellow, 1, 1));
        }
    }

    [Fact(DisplayName = "断连对齐清账：AlignFromSnapshot 后稳态灯被强制重写一轮")]
    public void AlignFromSnapshot_ClearsLampBook_ForcesRewrite()
    {
        var (bus, machine, logs) = Make();
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);

            bus.Writes.Clear();
            machine.Pump(_now);
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampYellow, 1, 1));

            machine.AlignFromSnapshot();              // 断连恢复/重启对齐：清账（耦合器可能断电重启过）
            machine.Pump(_now);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true),
                "对齐清账后下轮 Pump 应对已记账灯全量补写");

            bus.Writes.Clear();
            machine.Pump(_now);                       // 去重恢复
            Assert.DoesNotContain(bus.Writes, w => w.Key == Lamp(IoPointRole.LampYellow, 1, 1));
        }
    }

    [Fact(DisplayName = "换总线后灯写落新总线：旧总线不再收到写")]
    public void Attach_WritesGoToNewBus()
    {
        var (bus, machine, logs) = Make();
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            var newBus = new ScriptedPointBus();
            bus.Writes.Clear();                       // 只验 Attach 之后旧总线零新增写
            machine.Attach(newBus);
            machine.Pump(_now);
            Assert.True(Wrote(newBus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
            Assert.Empty(bus.Writes);
        }
    }

    // ---------- 锁瘦身·延迟灯写（V0.0.109，deferLampWrites=true 生产高档） ----------
    // 语义契约：defer 模式对外行为与同步直写完全一致（灯照样写、失败照样补），
    // 差别只在"真写发生在方法尾锁外"——对测试不可见（挂点收口是同步的）。
    // 本组锁定：①端到端链路 ②写失败清账补写 ③失败后期望已变只补终值
    // （防旧值乱序覆盖新值）④Attach 清账补写浪潮 ⑤稳态去重零写保持。

    [Fact(DisplayName = "defer 档：到位开计时黄灯经延迟队列写出（对外行为不变）")]
    public void DeferMode_EdgeWritesLampViaDeferredQueue()
    {
        var (bus, machine, logs) = Make(deferLampWrites: true);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
            // 边沿尾已同步收口（FlushDeferredIo）——灯写经队列落总线，行为与直写一致
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
        }
    }

    [Fact(DisplayName = "defer 档：写失败清账，下一拍 Pump 补写成功")]
    public void DeferMode_WriteFail_ClearedBook_RetriedOnNextPump()
    {
        var (bus, machine, logs) = Make(deferLampWrites: true);
        using (machine)
        {
            bus.WriteSucceeds = false;                 // 模拟断连/总线故障
            bus.SetInput(Tray(1, 1), true);            // 黄灯入队→drain 写失败→Invalidate 清账
            Assert.False(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));

            bus.WriteSucceeds = true;                  // 恢复
            _now = _now.AddSeconds(1);
            machine.Pump(_now);                        // 账本空 → EnsureLamp 重入队 → 补写成功
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
        }
    }

    [Fact(DisplayName = "defer 档：写失败后期望已变（取件灭灯），补写只落终值不落旧值")]
    public void DeferMode_WriteFail_ThenTrayLeft_OnlyFinalValueWritten()
    {
        var (bus, machine, logs) = Make(deferLampWrites: true);
        using (machine)
        {
            bus.WriteSucceeds = false;
            bus.SetInput(Tray(1, 1), true);            // 黄 true 入队，写失败清账
            bus.SetInput(Tray(1, 1), false);           // 取件：黄 false 入队（latest-wins 覆盖）
            bus.WriteSucceeds = true;
            _now = _now.AddSeconds(1);
            machine.Pump(_now);                        // Idle 补写：黄/绿 false
            // 关键断言：黄灯的 true（失败旧值）从未落总线——清账后按现值补写，
            // 防旧值乱序覆盖新值的回归
            Assert.DoesNotContain(bus.Writes,
                w => w.Key == Lamp(IoPointRole.LampYellow, 1, 1) && w.State == true);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), false));
        }
    }

    [Fact(DisplayName = "defer 档：Attach 清账后的全量补写浪潮经队列落总线")]
    public void DeferMode_AttachClearBook_FullRewriteViaQueue()
    {
        var (bus, machine, logs) = Make(deferLampWrites: true);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);            // 黄灯已写记账
            bus.Writes.Clear();
            machine.Attach(bus);                       // 清账（灯态未知，全量补写一轮）
            machine.Pump(_now);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampYellow, 1, 1), true));
        }
    }

    [Fact(DisplayName = "defer 档：稳态去重零网络写保持（账本同值不入队）")]
    public void DeferMode_SteadyState_DedupStillZeroWrite()
    {
        var (bus, machine, logs) = Make(deferLampWrites: true);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);            // 开计时，黄灯已写记账
            _now = _now.AddSeconds(1);
            machine.Pump(_now);                        // 首轮兜底：红灯补灭首写记账（账本齐）
            bus.Writes.Clear();
            for (int i = 0; i < 5; i++)
            {
                _now = _now.AddSeconds(1);
                machine.Pump(_now);                    // 同值 → 库去重短路，不入队不写
            }
            Assert.Empty(bus.Writes);
        }
    }

    // ---------- 光栅报警延时 + 光栅信号监控（V0.0.127，现场误报反馈） ----------

    [Fact(DisplayName = "光栅报警延时：被挡未达阈值不报警，到期才亮红灯")]
    public void GrillAlarmDelay_NotDueYet_NoAlarm_ThenAlarmsWhenDue()
    {
        // 阈值 2 秒：被挡 1 秒不报（托盘/料车掠过不算异常），
        // 持续到 2 秒以上才亮红灯（真有人在架区）。
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            grillAlarmDelayProvider: () => 2.0);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);   // 托盘到位 → 计时中
            bus.SetInput(GrillL(1, 1), true);  // ON=挡（本组剧本按常开口径写电平）
            Assert.False(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));

            _now = _now.AddSeconds(1);
            machine.Pump(_now);
            Assert.False(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));

            _now = _now.AddSeconds(1.5);
            machine.Pump(_now);
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
            Assert.Contains(logs, m => m.Contains("光栅被挡"));
        }
    }

    [Fact(DisplayName = "光栅报警延时：短暂遮挡让空不报警，日志写明遮挡时长与忽略")]
    public void GrillAlarmDelay_ShortBlockThenClear_NoAlarm_LogsIgnored()
    {
        var (bus, machine, logs) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60 },
            grillAlarmDelayProvider: () => 2.0);
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);            // 被挡
            _now = _now.AddMilliseconds(400);
            bus.SetInput(GrillL(1, 1), false);           // 让空（ON=挡 → OFF=让空）
            Assert.False(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
            // 现场排障关键行：遮挡多久、为什么没报。
            Assert.Contains(logs, m => m.Contains("未达报警延时阈值") && m.Contains("忽略"));
        }
    }

    [Fact(DisplayName = "光栅信号监控：每次信号变化记原始 ON/OFF 与挡空解释")]
    public void GrillSignalMonitor_LogsRawLevelOnEachChange()
    {
        var (bus, machine, logs) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);   // ON=挡（常开剧本）
            Assert.Contains(logs, m => m.Contains("光栅信号变化")
                && m.Contains("左侧") && m.Contains("原始=ON"));
        }
    }

    [Fact(DisplayName = "光栅报警延时 0=立即报警（老行为，Core 缺省不变）")]
    public void GrillAlarmDelay_Zero_AlarmsImmediately()
    {
        var (bus, machine, _) = Make(new CuringPolicy { Name = "T", GlobalMinutes = 60 });
        using (machine)
        {
            bus.SetInput(Tray(1, 1), true);
            bus.SetInput(GrillL(1, 1), true);   // 被挡即报（不注入延时 provider=0）
            Assert.True(Wrote(bus.Writes, Lamp(IoPointRole.LampRed, 1, 1), true));
        }
    }

    [Fact(DisplayName = "光栅报警延时只管报警：门控让空即开计时不受延时影响")]
    public void GrillAlarmDelay_DoesNotSlowGateRelease()
    {
        var (bus, machine, _) = Make(
            new CuringPolicy { Name = "T", GlobalMinutes = 60, GrillGate = true },
            grillAlarmDelayProvider: () => 5.0);
        using (machine)
        {
            bus.SetInput(GrillL(1, 1), true);   // 先挡（ON=挡）
            bus.SetInput(Tray(1, 1), true);      // 托盘到位 → 等门控
            Assert.Equal(SlotPhase.WaitingGate, machine.GetStatus(1, 1)!.Phase);
            bus.SetInput(GrillL(1, 1), false);  // 让空 → 立即开计时（门控不等延时）
            Assert.Equal(SlotPhase.Curing, machine.GetStatus(1, 1)!.Phase);
        }
    }
}
