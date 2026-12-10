// =========================================================================
// MesPostingPreset：整线过账映射表"出厂预置"（Audi cover module 12-10 版）
//
// 干什么：按客户工艺表 **K 列（MES 数据管理 12/10）** 逐行落成数据结构。
//   数据来源 = docs/Audi cover module 组装线 12-10.xls（原始表格，唯一真源），
//   不是二手整理稿——工站/OP 号/上报项一律照 K 列，不自行推断。
//
// 现场 6 条网线（用户 2026-12-10 明确）：
//   ① Offline-A  ② Offline-B  ③ Offline-C  ④ Assembly line  —— 4 条装配线体
//   ⑤ 固化架(A 线)  ⑥ 固化架(C 线)                     —— 2 套固化架
//   前 4 条归程序② CimGateway 执行；后 2 条归程序① CureStation 执行。
//   映射表把 6 条**全部列出**（Owner 区分），界面才看得见全貌；引擎只跑本程序的。
//
// 三条现场纪律（预置必须遵守）：
//   ① Enabled=false：出厂不自动发报文；现场确认地址/PRA_CODE/PLANT 后改 true；
//   ② 所有 PLC 地址是"示例占位"（R50000 段，避开 [MES] 现有 R12000~R19900），
//      电气终版地址表到位后**只改 json 的 Address**（或在「过账映射」窗里改）；
//   ③ PRA_CODE 是示意编号，生技编号表到位后只改 PraCode。
//
// 怎么改：换项目 = 改落盘的 json；新增线体 = 加一个 Task（StationIndex 复用 0~7）。
// =========================================================================

namespace CureLine.Core.Mes.Posting;

public static class MesPostingPreset
{
    // ---- 触发字示例地址（R50000 段，避开 [MES] 现有 R12000~R19900）----
    private const string SwAOp10 = "R50001", SpAOp10 = "R50002";
    private const string SwBOp10 = "R50011", SpBOp10 = "R50012";
    private const string SwBOp20 = "R50021", SpBOp20 = "R50022";
    private const string SwBOp30 = "R50031", SpBOp30 = "R50032";
    private const string SwCOp20 = "R50041", SpCOp20 = "R50042";
    private const string SwAsmOp10 = "R50051", SpAsmOp10 = "R50052";
    private const string SwAsmOp30 = "R50071", SpAsmOp30 = "R50072";
    private const string SwAsmOp40 = "R50081", SpAsmOp40 = "R50082";
    private const string SwRackAOp20 = "R50091", SpRackAOp20 = "R50092";
    private const string SwRackAOp30 = "R50101", SpRackAOp30 = "R50102";
    private const string SwRackCOp30 = "R50111", SpRackCOp30 = "R50112";
    private const string SwRackCOp40 = "R50121", SpRackCOp40 = "R50122";

    /// <summary>本项目预置：6 条网线（4 装配线体 + 2 固化架）。</summary>
    public static MesPostingProfile BuildProjectPreset()
    {
        var p = new MesPostingProfile
        {
            Version = "2",
            Enabled = false,
            CycleMs = 200,
        };

        p.Defaults = new MesPostingDefaults
        {
            Plant = "",        // 必填：苏州 3100 / 马二 6500 / 马三 6000
            RcNo = "",
            PtNo = "",
            EmpNo = "",
            LineNo = "",
            Shift = "",
            DateTimeFormat = "yyyy-MM-dd HH:mm:ss.fff",
            CodeSeparator = ";",
            NgSuppressBoard = false,
        };

        p.Tasks.AddRange(new[]
        {
            // ===== ① Offline-A（程序②执行） =====
            BuildOfflineAOp10(),
            // ===== ⑤ 固化架(A线)（程序①执行，只展示） =====
            BuildRackAOp20(),
            BuildRackAOp30(),

            // ===== ② Offline-B（程序②执行） =====
            BuildOfflineBOp10(),
            BuildOfflineBOp20(),
            BuildOfflineBOp30(),

            // ===== ③ Offline-C（程序②执行） =====
            BuildOfflineCOp20(),
            // ===== ⑥ 固化架(C线)（程序①执行，只展示） =====
            BuildRackCOp30(),
            BuildRackCOp40(),

            // ===== ④ Assembly line（程序②执行；OP20 K 列为空，不建任务） =====
            BuildAssemblyOp10(),
            BuildAssemblyOp30(),
            BuildAssemblyOp40(),
        });

        p.Normalize();
        return p;
    }

    // ===================== ① Offline-A（K 列：OP10 步骤3/5/6；OP20/OP30 归固化架） =====================

    /// <summary>A-OP10：扫黑盖 DMC → UV 涂胶 → UV 固化（K 列步骤 3/5/6）。</summary>
    private static MesPostingTask BuildOfflineAOp10() => new()
    {
        Id = "A-OP10",
        Name = "Offline-A OP10 涂胶+UV固化",
        LineName = "Offline-A",
        LineNo = "A",
        Owner = PostingOwner.CimGateway,
        StationIndex = 0,
        Switch = SwAOp10,
        SwitchStop = SpAOp10,
        MacLocNo = "OP10",
        Items = BoardItems("R51010")
            .Concat(new[]
            {
                Item("UV胶来料批次", "API0032", PostingWhen.OnSwitchStop, "BC_NO", PlcStr("R51060", 40)),
                Item("涂胶时长", "API0027", PostingWhen.OnSwitchStop, "UV_GLUE_TIME", Timer("Second")),
                Item("出胶量", "API0027", PostingWhen.OnSwitchStop, "UV_GLUE_QTY", Plc("R51062", 0.01, 2)),
                Item("UV灯能量百分比", "API0027", PostingWhen.OnSwitchStop, "UV_ENERGY", Plc("R51064", 0.1, 1)),
                Item("照射时长", "API0027", PostingWhen.OnSwitchStop, "UV_IRR_TIME", Timer("Second")),
            })
            .ToList(),
    };

    // ===================== ⑤ 固化架(A线)：A-OP20 / A-OP30（程序①执行，只展示） =====================

    /// <summary>A-OP20：0.5H 临时固化（K 列空，无 MES 上报项，仅固化工艺）。</summary>
    private static MesPostingTask BuildRackAOp20() => new()
    {
        Id = "RA-OP20",
        Name = "固化架(A线) OP20 0.5H临时固化",
        LineName = "固化架(A线)",
        LineNo = "A",
        Owner = PostingOwner.CureStation,
        StationIndex = 4,
        Switch = SwRackAOp20,
        MacLocNo = "OP20",
        // K 列为空：0.5H 固化不上报 MES，只做固化计时与状态灯（程序①流程）；
        // 这里保留空任务让界面能看到"这条线这个工站"存在。
    };

    /// <summary>A-OP30：24H 完全固化（K 列：black cover DMC 参考 W68）。</summary>
    private static MesPostingTask BuildRackAOp30() => new()
    {
        Id = "RA-OP30",
        Name = "固化架(A线) OP30 24H完全固化",
        LineName = "固化架(A线)",
        LineNo = "A",
        Owner = PostingOwner.CureStation,
        StationIndex = 4,
        Switch = SwRackAOp30,
        MacLocNo = "OP30",
        Items =
        {
            // 板级 DMC 由固化架扫码绑定（程序① SlotBindingSession）填充，这里只声明口径。
            Item("black cover DMC（固化架扫码）", "API0030", PostingWhen.Always, "BC_NO",
                new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "" }),
            Item("进站", "API0030", PostingWhen.OnSwitch, "ACTION", Fixed("I")),
            Item("出站", "API0030", PostingWhen.OnSwitchStop, "ACTION", Fixed("O")),
            Item("固化时长", "API0027", PostingWhen.OnSwitchStop, "CURE_TIME", Timer("Minute")),
        },
    };

    // ===================== ② Offline-B（K 列：OP10/OP20/OP30） =====================

    /// <summary>
    /// B-OP10：扫黑盖 + 扫 FPCA LH（步骤4）+ 复压（步骤6）+ 扫 FPCA RH（步骤9）+ 复压（步骤11）。
    /// 三个 DMC 同 Field=BC_NO，引擎按 CodeSeparator 拼 "黑盖;LH;RH"（§9-④ 待确认）。
    /// </summary>
    private static MesPostingTask BuildOfflineBOp10() => new()
    {
        Id = "B-OP10",
        Name = "Offline-B OP10 两端贴合",
        LineName = "Offline-B",
        LineNo = "B",
        Owner = PostingOwner.CimGateway,
        StationIndex = 1,
        Switch = SwBOp10,
        SwitchStop = SpBOp10,
        MacLocNo = "OP10",
        Items = BoardItems("R51110", "R51150", "R51190")
            .Concat(new[]
            {
                Item("压力值LH", "API0027", PostingWhen.OnSwitchStop, "FP_LH_PRESS", Plc("R51230", 0.1, 1)),
                Item("保压时间LH", "API0027", PostingWhen.OnSwitchStop, "FP_LH_HOLD", Timer("Second")),
                Item("压力值RH", "API0027", PostingWhen.OnSwitchStop, "FP_RH_PRESS", Plc("R51232", 0.1, 1)),
                Item("保压时间RH", "API0027", PostingWhen.OnSwitchStop, "FP_RH_HOLD", Timer("Second")),
            })
            .ToList(),
    };

    /// <summary>B-OP20：扫黑盖 → CCD 油脂检测（步骤4，OK/NG）。NG 追加 0033。</summary>
    private static MesPostingTask BuildOfflineBOp20() => new()
    {
        Id = "B-OP20",
        Name = "Offline-B OP20 CCD油脂检测",
        LineName = "Offline-B",
        LineNo = "B",
        Owner = PostingOwner.CimGateway,
        StationIndex = 1,
        Switch = SwBOp20,
        SwitchStop = SpBOp20,
        MacLocNo = "OP20",
        Items = BoardItemsWithCheck("R51310", "R51390")
            .Concat(NgItems("R51310", "R51390", "CCD_GREASE"))
            .ToList(),
    };

    /// <summary>B-OP30：扫黑盖 → LC 涂胶（步骤4）+ UV 固化（步骤5）。</summary>
    private static MesPostingTask BuildOfflineBOp30() => new()
    {
        Id = "B-OP30",
        Name = "Offline-B OP30 LC涂胶+UV固化",
        LineName = "Offline-B",
        LineNo = "B",
        Owner = PostingOwner.CimGateway,
        StationIndex = 1,
        Switch = SwBOp30,
        SwitchStop = SpBOp30,
        MacLocNo = "OP30",
        Items = BoardItems("R51410")
            .Concat(new[]
            {
                Item("UV胶来料批次", "API0032", PostingWhen.OnSwitchStop, "BC_NO", PlcStr("R51460", 40)),
                Item("涂胶时长", "API0027", PostingWhen.OnSwitchStop, "UV_GLUE_TIME", Timer("Second")),
                Item("出胶量", "API0027", PostingWhen.OnSwitchStop, "UV_GLUE_QTY", Plc("R51462", 0.01, 2)),
                Item("UV灯能量百分比", "API0027", PostingWhen.OnSwitchStop, "UV_ENERGY", Plc("R51464", 0.1, 1)),
                Item("照射时长", "API0027", PostingWhen.OnSwitchStop, "UV_IRR_TIME", Timer("Second")),
            })
            .ToList(),
    };

    // ===================== ③ Offline-C（K 列：OP20 步骤2/4/5；OP30/OP40 归固化架） =====================

    /// <summary>C-OP20：扫黑盖 → 端面涂胶（步骤4）+ UV 固化（步骤5）。C-OP10 K 列全空。</summary>
    private static MesPostingTask BuildOfflineCOp20() => new()
    {
        Id = "C-OP20",
        Name = "Offline-C OP20 端面涂胶+UV固化",
        LineName = "Offline-C",
        LineNo = "C",
        Owner = PostingOwner.CimGateway,
        StationIndex = 2,
        Switch = SwCOp20,
        SwitchStop = SpCOp20,
        MacLocNo = "OP20",
        Items = BoardItems("R51510")
            .Concat(new[]
            {
                Item("UV胶来料批次", "API0032", PostingWhen.OnSwitchStop, "BC_NO", PlcStr("R51560", 40)),
                Item("涂胶时长", "API0027", PostingWhen.OnSwitchStop, "UV_GLUE_TIME", Timer("Second")),
                Item("出胶量", "API0027", PostingWhen.OnSwitchStop, "UV_GLUE_QTY", Plc("R51562", 0.01, 2)),
                Item("UV灯能量百分比", "API0027", PostingWhen.OnSwitchStop, "UV_ENERGY", Plc("R51564", 0.1, 1)),
                Item("照射时长", "API0027", PostingWhen.OnSwitchStop, "UV_IRR_TIME", Timer("Second")),
            })
            .ToList(),
    };

    // ===================== ⑥ 固化架(C线)：C-OP30 / C-OP40（程序①执行，只展示） =====================

    /// <summary>C-OP30：0.5H 预固化定位（K 列空，无 MES 上报项）。</summary>
    private static MesPostingTask BuildRackCOp30() => new()
    {
        Id = "RC-OP30",
        Name = "固化架(C线) OP30 0.5H预固化",
        LineName = "固化架(C线)",
        LineNo = "C",
        Owner = PostingOwner.CureStation,
        StationIndex = 5,
        Switch = SwRackCOp30,
        MacLocNo = "OP30",
    };

    /// <summary>C-OP40：24H 完全固化（K 列：black cover DMC 参考 W68）。</summary>
    private static MesPostingTask BuildRackCOp40() => new()
    {
        Id = "RC-OP40",
        Name = "固化架(C线) OP40 24H完全固化",
        LineName = "固化架(C线)",
        LineNo = "C",
        Owner = PostingOwner.CureStation,
        StationIndex = 5,
        Switch = SwRackCOp40,
        MacLocNo = "OP40",
        Items =
        {
            Item("black cover DMC（固化架扫码）", "API0030", PostingWhen.Always, "BC_NO",
                new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "" }),
            Item("进站", "API0030", PostingWhen.OnSwitch, "ACTION", Fixed("I")),
            Item("出站", "API0030", PostingWhen.OnSwitchStop, "ACTION", Fixed("O")),
            Item("固化时长", "API0027", PostingWhen.OnSwitchStop, "CURE_TIME", Timer("Minute")),
        },
    };

    // ===================== ④ Assembly line（K 列：OP10/OP30/OP40；OP20 无上报项） =====================

    /// <summary>ASM-OP10：扫黑盖 → 螺丝紧固 LH（步骤4）/ RH（步骤7）扭矩。</summary>
    private static MesPostingTask BuildAssemblyOp10() => new()
    {
        Id = "ASM-OP10",
        Name = "Assembly OP10 螺丝紧固",
        LineName = "Assembly line",
        LineNo = "ASM",
        Owner = PostingOwner.CimGateway,
        StationIndex = 3,
        Switch = SwAsmOp10,
        SwitchStop = SpAsmOp10,
        MacLocNo = "OP10",
        Items = BoardItems("R51610")
            .Concat(new[]
            {
                Item("螺丝扭矩LH", "API0027", PostingWhen.OnSwitchStop, "SCREW_TQ_LH", Plc("R51630", 0.01, 2)),
                Item("螺丝扭矩RH", "API0027", PostingWhen.OnSwitchStop, "SCREW_TQ_RH", Plc("R51632", 0.01, 2)),
            })
            .ToList(),
    };

    /// <summary>
    /// ASM-OP30：扫黑盖 → 1#/2#（步骤3）+ 3#/4#（步骤5）按压力与行程。
    /// K 列只写"按压力值，行程"，按 4 个检测位置各一条（PRA_CODE 带位置后缀）。
    /// </summary>
    private static MesPostingTask BuildAssemblyOp30() => new()
    {
        Id = "ASM-OP30",
        Name = "Assembly OP30 按压力检测",
        LineName = "Assembly line",
        LineNo = "ASM",
        Owner = PostingOwner.CimGateway,
        StationIndex = 3,
        Switch = SwAsmOp30,
        SwitchStop = SpAsmOp30,
        MacLocNo = "OP30",
        Items = BoardItems("R51710")
            .Concat(new[]
            {
                Item("1#按压力", "API0027", PostingWhen.OnSwitchStop, "PRESS_1", Plc("R51730", 0.1, 1)),
                Item("1#行程", "API0027", PostingWhen.OnSwitchStop, "STROKE_1", Plc("R51732", 0.01, 2)),
                Item("2#按压力", "API0027", PostingWhen.OnSwitchStop, "PRESS_2", Plc("R51734", 0.1, 1)),
                Item("2#行程", "API0027", PostingWhen.OnSwitchStop, "STROKE_2", Plc("R51736", 0.01, 2)),
                Item("3#按压力", "API0027", PostingWhen.OnSwitchStop, "PRESS_3", Plc("R51738", 0.1, 1)),
                Item("3#行程", "API0027", PostingWhen.OnSwitchStop, "STROKE_3", Plc("R51740", 0.01, 2)),
                Item("4#按压力", "API0027", PostingWhen.OnSwitchStop, "PRESS_4", Plc("R51742", 0.1, 1)),
                Item("4#行程", "API0027", PostingWhen.OnSwitchStop, "STROKE_4", Plc("R51744", 0.01, 2)),
            })
            .ToList(),
    };

    /// <summary>
    /// ASM-OP40：扫黑盖 → LC indicator 光学检测（步骤3）。
    /// 电流/电压/亮度/均光度走 0027；颜色判定 K 列只写"详见附图"，
    /// 这里按"颜色 NG → 0033"预置（待客户确认 ERR_NO 与判定值）。
    /// </summary>
    private static MesPostingTask BuildAssemblyOp40() => new()
    {
        Id = "ASM-OP40",
        Name = "Assembly OP40 光学检测",
        LineName = "Assembly line",
        LineNo = "ASM",
        Owner = PostingOwner.CimGateway,
        StationIndex = 3,
        Switch = SwAsmOp40,
        SwitchStop = SpAsmOp40,
        MacLocNo = "OP40",
        Items = BoardItems("R51810")
            .Concat(new[]
            {
                Item("电流", "API0027", PostingWhen.OnSwitchStop, "LC_CURRENT", Plc("R51830", 0.001, 3)),
                Item("电压", "API0027", PostingWhen.OnSwitchStop, "LC_VOLTAGE", Plc("R51832", 0.01, 2)),
                Item("亮度", "API0027", PostingWhen.OnSwitchStop, "LC_LUMIN", Plc("R51834", 0.1, 1)),
                Item("均光度", "API0027", PostingWhen.OnSwitchStop, "LC_UNIFORMITY", Plc("R51836", 0.1, 1)),
            })
            .Concat(NgItems("R51810", "R51838", "LC_COLOR"))
            .ToList(),
    };

    // ===================== 构造小工具 =====================

    /// <summary>
    /// 0030 进出站公共项：每个 DMC 一条 BC_NO（多个自动拼接）+ 进站/出站动作 + 判定。
    /// 所有工站都用这一套，避免现场漏配进出站。
    /// </summary>
    private static List<MesPostingItem> BoardItems(params string[] dmcAddresses)
    {
        var list = new List<MesPostingItem>();
        for (int i = 0; i < dmcAddresses.Length; i++)
        {
            string key = i == 0 ? "black cover DMC" : i == 1 ? "FPCA LH DMC" : "FPCA RH DMC";
            list.Add(Item(key, "API0030", PostingWhen.Always, "BC_NO", PlcStr(dmcAddresses[i], 40)));
        }
        list.Add(Item("进站", "API0030", PostingWhen.OnSwitch, "ACTION", Fixed("I")));
        list.Add(Item("检测结果", "API0030", PostingWhen.Always, "CHECK_RESULT", Fixed("0")));
        list.Add(Item("出站", "API0030", PostingWhen.OnSwitchStop, "ACTION", Fixed("O")));
        return list;
    }

    /// <summary>带检测结果的 0030：CHECK_RESULT 从 PLC 读（0 OK / 1 NG）。</summary>
    private static List<MesPostingItem> BoardItemsWithCheck(string dmcAddress, string checkAddress)
    {
        var list = new List<MesPostingItem>
        {
            Item("black cover DMC", "API0030", PostingWhen.Always, "BC_NO", PlcStr(dmcAddress, 40)),
            Item("检测结果", "API0030", PostingWhen.Always, "CHECK_RESULT", Plc(checkAddress, 1, 0)),
            Item("进站", "API0030", PostingWhen.OnSwitch, "ACTION", Fixed("I")),
            Item("出站", "API0030", PostingWhen.OnSwitchStop, "ACTION", Fixed("O")),
        };
        return list;
    }

    /// <summary>NG 时追加的 0033 明细（引擎只有判定 CHECK_RESULT=1 才发）。</summary>
    private static IEnumerable<MesPostingItem> NgItems(
        string dmcAddress, string actualAddress, string errNo)
    {
        yield return Item("不良-板号", "API0033", PostingWhen.OnNg, "BOARD_SN", PlcStr(dmcAddress, 40));
        yield return Item("不良-错误码", "API0033", PostingWhen.OnNg, "ERR_NO", Fixed(errNo));
        yield return Item("不良-实测值", "API0033", PostingWhen.OnNg, "SCR_ACTUAL", Plc(actualAddress, 1, 0));
        yield return Item("不良-标准值", "API0033", PostingWhen.OnNg, "SCR_STD", Fixed("0"));
        yield return Item("不良-上限", "API0033", PostingWhen.OnNg, "SCR_MAX", Fixed("0"));
        yield return Item("不良-下限", "API0033", PostingWhen.OnNg, "SCR_MIN", Fixed("0"));
        yield return Item("不良-判定状态", "API0033", PostingWhen.OnNg, "CHK_STATUS", Fixed("1"));
        yield return Item("不良-检测开始", "API0033", PostingWhen.OnNg, "S_TEST_TIME", Now());
        yield return Item("不良-检测结束", "API0033", PostingWhen.OnNg, "E_TEST_TIME", Now());
    }

    /// <summary>0027/0028 项：第三参是 PraCode（Field 留空）；其余接口第三参是 Field。</summary>
    private static MesPostingItem Item(
        string key, string api, string when, string praCodeOrField, PostingValueSpec value)
    {
        bool isParamApi = api is "API0027" or "API0028";
        return new MesPostingItem
        {
            Key = key,
            Api = api,
            When = when,
            PraCode = isParamApi ? praCodeOrField : "",
            Field = isParamApi ? "" : praCodeOrField,
            Value = value,
        };
    }

    private static PostingValueSpec Fixed(string value) =>
        new() { Source = PostingValueSource.Fixed, Value = value };

    private static PostingValueSpec Plc(string address, double scale, int digits) =>
        new() { Source = PostingValueSource.PlcInt, Address = address, Scale = scale, Digits = digits };

    private static PostingValueSpec PlcStr(string address, int length) =>
        new() { Source = PostingValueSource.PlcString, Address = address, Length = length };

    private static PostingValueSpec Timer(string unit) =>
        new() { Source = PostingValueSource.Timer, Unit = unit };

    private static PostingValueSpec Now() =>
        new() { Source = PostingValueSource.Now };
}
