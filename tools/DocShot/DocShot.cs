// =========================================================================
// DocShot.cs —— CureLine 培训文档截图 harness（WPF・net8 版）
//
// 干什么：按"生产装配链"逐窗 new 两程序全部关键窗体，注入演示数据/演示
//   配置（R1：数据走真实生产路径——MockPLC/缺省自愈/登录记忆回填，绝不
//   P 图），逐窗截图到 docs/images/*.png，每张打非空校验指标（R3）日志。
// 为什么独立 harness：产品代码零改动；只改"种子数据与截图清单"即可重拍。
// 怎么跑：tools/DocShot/run_docshot.ps1（build 两程序 → build 本 harness →
//   组装 runner 依赖目录 → 起 exe；全程无人值守）。
// 命名约定：输出文件名前缀 cs_ = 程序①CureStation；gw_ = 程序②CimGateway。
//
// R1 种子（写进 seed 目录的 config，两程序各自独立）：
//   程序① [setting] Simulate=1 → MockPointTableBus 演示流转（真实状态机
//   驱动三色灯——拍"空闲 + 流转中"两态全真）；[CuringMes] Enabled=1 且 URL
//   空（门槛双保险 → 不发任何网络请求，顶栏显示"过账：已启用"，演示态不
//   惹麻烦）；登录窗用 Downstream RunModeSettings.SaveLogin 预填记忆
//   （真实"用户上次记住密码"语义，不是改窗口状态）。
//   程序② [setting] Simulate=1 → 8 机台模拟 PLC 全流程。
//
// R2 截图手段（WPF 按窗口类别）：
//   默认 PrintWindow(PW_RENDERFULLCONTENT)（含标题栏）；输出指标明显
//   异常（真空白判据）时回落 RenderTargetBitmap（纯 WPF 视觉树，必定
//   有内容），两版都存盘供人眼复核。
//
// R3 非空校验：内容区（跳标题栏 60px）每 7px 采 distinct/深色像素，
//   阈值 distinct>=6 && dark>=8 为参考口径（探针跑新项目时重校准——
//   本项目窗体密集，实测见 logs/DocShot.metrics.txt）。
//
// 线程模型：单 STA 线程顺序拍；消息泵用 PushFrame 保证 WPF 渲染完成
//   再截（与 skill"sleep 等首帧"同义，Pump 内部在 Dispatcher 处理）。
// 防卡死：所有弹窗走两程序专用的 SilentDialogs（IDialogService 全静默，
//   MessageBox 绝不出现），无需看门狗线程；窗只 Hide+Close，不依赖
//   真实"退出确认"链（fake Confirm 恒 true 放行关窗）。
// =========================================================================

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using CureLine.Core.Infrastructure;

// ───────── 别名（两程序同类型名——全程带命名空间区分） ─────────
using CwMain = CureStation.MainWindow;
using CwLogin = CureStation.LoginWindow;
using CwWorkOrder = CureStation.WorkOrderWindow;
using CwPolicy = CureStation.CuringPolicyWindow;
using CwIoTest = CureStation.IoTestWindow;
using CwPointTable = CureStation.PointTableWindow;
using CwAccounts = CureStation.AccountManagerWindow;
using CwMesPost = CureStation.MesPostConfigWindow;
using CwScannerConfig = CureStation.ScannerConfigWindow;
using CwAlarm = CureStation.GrillAlarmResetWindow;
using CwTraceReport = CureStation.TraceReportWindow;
using CwLog = CureStation.LogWindow;
using CwScanNotice = CureStation.ScanNoticeWindow;
using CwSlotReload = CureStation.SlotReloadWindow;
using CureDialogs = CureStation.ViewModels.IDialogService;
using CureMainVm = CureStation.ViewModels.MainViewModel;
using CureLoginVm = CureStation.ViewModels.LoginViewModel;
using CureWorkOrderVm = CureStation.ViewModels.WorkOrderViewModel;
using CurePolicyVm = CureStation.ViewModels.CuringPolicyViewModel;
using CureIoTestVm = CureStation.ViewModels.IoTestViewModel;
using CurePointTableVm = CureStation.ViewModels.PointTableViewModel;
using CureAccountVm = CureStation.ViewModels.AccountManagerViewModel;
using CureMesPostVm = CureStation.ViewModels.MesPostConfigViewModel;
using CureScannerVm = CureStation.ViewModels.ScannerConfigViewModel;
using CureAlarmVm = CureStation.ViewModels.GrillAlarmResetCoordinator;
using CureTraceReportVm = CureStation.ViewModels.TraceReportViewModel;
using CureTraceLocGroup = CureStation.ViewModels.TraceLocationGroup;
using CureScanNoticeVm = CureStation.ViewModels.ScanNoticeViewModel;
using CureSlotReloadVm = CureStation.ViewModels.SlotReloadViewModel;
using CureLogSnap = CureStation.ViewModels.LogSystemSnapshot;

using GwMain = CimGateway.MainWindow;
using GwLogin = CimGateway.LoginWindow;
using GwLog = CimGateway.MesLogWindow;
using GwDebug = CimGateway.MesDebugWindow;
using GwChangePwd = CimGateway.ChangePasswordWindow;
using GwPosting = CimGateway.MesPostingWindow;
using GwGatewayConfig = CimGateway.GatewayConfigWindow;
using GwDialogs = CimGateway.ViewModels.IDialogService;
using GwDialogImage = CimGateway.ViewModels.DialogImage;
using GwMainVm = CimGateway.ViewModels.MainWindowViewModel;

using CureLine.Core.Security;
using CureLine.Core.Curing;
using CureLine.Core.Comms;
using CureLine.Core.Mes;
using CureLine.Core.Data;

namespace DocShot;

public static class Program
{
    // ---------- 输出与日志路径 ----------
    private static string _imgs = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "docs", "images");
    private static string _metrics = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "tools", "DocShot", "logs", "DocShot.metrics.txt");
    private static readonly List<string> _shots = new();
    private static Window? _ownerSource; // 子窗的 Owner 供 Prep 复刻
    private static int _failCount;

    // ───────────────────────── 主流程 ─────────────────────────
    [STAThread]
    public static void Main()
    {
        // WinExe 无控制台句柄——不设 Console.OutputEncoding（设了抛 IOException）。
        string exeDir = AppContext.BaseDirectory;
        _imgs = Path.GetFullPath(_imgs);
        _metrics = Path.GetFullPath(_metrics);
        Directory.CreateDirectory(Path.GetDirectoryName(_metrics)!);
        Directory.CreateDirectory(_imgs);

        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };

        try
        {
            ShotCureStation(app, exeDir);
            ShotGateway(app, exeDir);
        }
        catch (Exception ex)
        {
            Log($"FATAL: {ex}");
            _failCount++;
        }

        if (_failCount > 0)
            Log($"DONE with {_failCount} shot failures — SEE metrics file");
        else
            Log("DONE: ALL PASS");

        // 铁律：不 app.Shutdown()——WPF 关窗链会触发主窗 OnClosing 的
        //   "是否退出？"MessageBox（程序②直弹不走 IDialogService，Fake 拦不住，
        //   2026-10 现场卡死实证）。R1 种子/截图全部完成于此前，直接退最干净。
        Environment.Exit(_failCount == 0 ? 0 : 1);
    }

    // ───────────────────── 程序① CureStation 截图 ─────────────────────
    private static void ShotCureStation(Application app, string exeDir)
    {
        // 资源装填：解析 CureStation App.xaml 的 <Application.Resources> 内嵌段
        // （FreshButton/FreshInput 等——harness 不走 Application.Run，用
        //   XamlReader 解析同款资源装进本进程，与运行时视觉一致）。
        try
        {
            // 编译进 harness 程序集的资源字典（run_docshot.ps1 自动从
            // CureStation/App.xaml 摘取生成，仅含应用级样式——生成时已剥壳并
            // 移除 MergedDictionaries 节：内层相对 Source 在 DocShot 组件里解析不到）
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/DocShot;component/Cure.App.Resources.xaml"),
            });
            // kaleidoscope.UI 库样式（V0.0.109 沉库）：宿主 App.xaml 本地样式已删、
            // 摘段生成时 MergedDictionaries 节整段移除——WinTitleBar/FreshButton/
            // Fx.WinShadow 等键全在库字典，StaticResource 找不到会抛（窗建不起），
            // 这里同运行时 App.xaml 口径手动合并（语义键值仍由下方宿主键板供）。
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Kaleidoscope.UI;component/Themes/ChromeStyles.xaml"),
            });
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Kaleidoscope.UI;component/Themes/FreshStyles.xaml"),
            });
            // 主题键板：直接取 CureStation 程序集里编译好的主题字典（与
            // ThemeManager 相对 URI 同源可 pack 加载）；DOCSHOT_THEME=Dark/Light，
            // 缺省 Light——与 WriteCureSeedIni 注入 ini 的 Theme 键同源一致
            var theme = Environment.GetEnvironmentVariable("DOCSHOT_THEME");
            theme = string.IsNullOrWhiteSpace(theme) ? "Light" : theme.Trim();
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(
                    $"pack://application:,,,/CureStation;component/Themes/{theme}.xaml"),
            });
        }
        catch (Exception ex)
        {
            Log($"WARN 程序① 资源装填失败（截图视觉可能与运行时有差）：{ex.Message}");
        }

        // 种子目录（R1：走真实生产路径——自愈/记忆/模拟开关全在 seed 里，
        //   产品代码零改动，现场目录不被污染）。
        AppPaths.BaseDir = Path.Combine(exeDir, "seed", "CureStation");
        Directory.CreateDirectory(AppPaths.ConfigDir);
        Directory.CreateDirectory(AppPaths.BaseDir + "\\DataBase");
        WriteCureSeedIni(AppPaths.ConfigIni);
        // 扫码演示种子（P3.3；V0.0.97 改为多产品 + 上料确认状态）：A01 预置
        // 一条产品绑定——主窗截图同屏展示"已绑 N 件"（A01）与"托盘在架未绑定
        // 红字"（A02/A03）两态；只写 seed 目录，不触碰现场 config。
        SlotBindingStore.Save(new SlotBindingBook
        {
            Bindings =
            {
                new SlotBindingRecord
                {
                    Rack = 1, Level = 1,
                    ProductCodes = new List<string> { "SN-2026-000123", "SN-2026-000124" },
                    BoundAt = DateTimeOffset.Now,
                    UpdatedAt = DateTimeOffset.Now,
                    LoadConfirmed = true,
                    LoadConfirmedAt = DateTimeOffset.Now,
                },
            },
        });
        // 登录记忆（真实生产语义：登录窗按 SavedUser 预填 + 按账号跟出记住密码）
        RunModeSettings.SaveLogin(AppPaths.ConfigIni, true, "admin", "123456");
        try
        {
            var store = new OperatorStore(
                new CureLine.Core.Infrastructure.SqliteHelper(AppPaths.DatabaseFile));
            store.EnsureSchema();
            // 三级三账号与产品一致（App 同参——operator/admin/dev123，上线必改；自
            // 愈播种幂等，老库也能拉回三账号）
            store.EnsureSeeded("123456", "123456", "dev123");
        }
        catch (Exception ex) { Log($"WARN 操作员播种失败（权限窗可能空表）：{ex.Message}"); }

        // 演示数据（登录态记忆以上走真实链；寓意字段走工单种子对象——
        //   不写盘 workorder.json，避免污染读盘口径，符合 R1"演示数据"注记要求）
        var book = new WorkOrderBook
        {
            Right = new WorkOrderSlot { RcNo = "2405A2301", PresetQty = 120, ProducedQty = 37 },
            Left = new WorkOrderSlot { RcNo = "2405B1180", PresetQty = 100, ProducedQty = 12 },
            EmpNo = "E0055",
            BcNo = "BC00077",
            PtNo1 = "PT-001",
            PtNo2 = "PT-002",
            UploadEnabled = true,
        };

        var fake = new SilentCureDialogs();

        // ---------- 主窗（Mock 总线直启 → 状态机演示流转） ----------
        // 完全离屏 + 不激活 + 不进任务栏（用户拍板"完全后台静默"——主窗流转
        //   演示最长要 12s+，屏上显示会打扰现场操作；RTB 渲染与窗口位置无关，
        //   离屏照样拍全。此前 Left=60 屏上拍是 print 时代的妥协，已废）。
        var main = new CwMain
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000, Top = -20000,
            WindowState = WindowState.Normal,
            ShowActivated = false,
            ShowInTaskbar = false,
            DataContext = new CureMainVm(fake),
        };
        main.Show();
        _ownerSource = main;
        Pump(1200);
        ShotFrame(main, "cs-main-idle.png");   // 空闲态（30 卡首屏，不关窗——主窗两态都走 ShotFrame）
        // Mock 推进（每约 250ms 一拍，rack 每 40 拍推进一阶——
        //   12s 后多仓位处于黄灯计时/绿灯放行各阶段，画面有"活"的流转。
        Pump(12000);
        ShotFrame(main, "cs-main-flow.png");   // 流转中（黄灯/绿灯/托盘混合）

        // 高进度演示帧（cs-main-curing.png）：Mock 演示开计时常驻"刚开跑"口径
        // （剩 119/进度 1%），拍不到断电续算的 61% 填充——harness 直改演（见方法注）。
        InjectCuringFrame(main, "cs-main-curing.png");

        // ---------- 日志窗（顶栏【日志】：操作日志流 + 系统状态卡） ----------
        // 12s Mock 演示后 LocalLogService 进程内缓存已有一波日志（启动/连接/
        //   状态机边沿），VM 构造即历史预填，画面为真实运行态；状态卡定格
        //   BuildSystemSnapshot 当前值（Present 装配链与生产 DialogService 同款）。
        var cslog = new CwLog();
        cslog.Present(((CureMainVm)main.DataContext).BuildSystemSnapshot());
        Shot(cslog, "cs-log.png", 900);

        // ---------- 登录窗（纯登录——V0.0.49 起改密面板删除，operator 无改密权） ----------
        var lv = new CureLoginVm();
        lv.Password = "123456";                // R1 例外允许的"模拟打字"
        var lw = new CwLogin { DataContext = lv };
        ShotFrame(lw, "cs-login.png", 800);
        lw.Hide(); lw.Close();

        // ---------- 工单窗（V0.0.49 三级权限：operator 可编辑数量/清零，
        //   admin 制程+上传使能——两视角对照拍，比旧四级"只读/全开"口径真实） ----------
        var wo1 = new CwWorkOrder
        {
            DataContext = new CureWorkOrderVm(fake, OperatorRole.Operator, book),
        };
        Shot(wo1, "cs-workorder-operator.png", 900);
        var wo3 = new CwWorkOrder
        {
            DataContext = new CureWorkOrderVm(fake, OperatorRole.Admin, book),
        };
        Shot(wo3, "cs-workorder-admin.png", 900);

        // ---------- 点表配置窗 ----------
        // 演示选中联动（V0.0.36 修复"表格选中行变化编辑面板不回显"）：选中位号 2
        // 的托盘检测输入行，表格选行与右侧编辑面板同屏展示"选中谁就编辑谁"。
        // 兜底：手编点表若无 X2 输入行，回落首行，帧照拍（配置自由，不赌布局）。
        var ptvm = new CurePointTableVm(fake);
        ptvm.SelectedBinding =
            ptvm.Bindings.FirstOrDefault(b => b.Raw.IsInput && b.Raw.Bit == 2)
            ?? ptvm.Bindings.FirstOrDefault();
        var ptw = new CwPointTable { DataContext = ptvm };
        Shot(ptw, "cs-pointtable.png", 900);

        // ---------- 工艺策略窗（可视化画布：点表口径） ----------
        var cfg = IoPointTableStore.Load() ?? IoPointTableStore.BuildDefaultTemplate(
            "A线OP30固化架IO", "192.168.1.20", 10, 3);
        int racks = Math.Max(SlotLocationCode.RacksPerRow,
            cfg.Devices.SelectMany(d => d.Bindings).Where(b => b.Rack > 0)
                .Select(b => b.Rack).DefaultIfEmpty(SlotLocationCode.RacksPerRow).Max());
        int levels = Math.Max(SlotLocationCode.Levels,
            cfg.Devices.SelectMany(d => d.Bindings).Where(b => b.Level > 0)
                .Select(b => b.Level).DefaultIfEmpty(SlotLocationCode.Levels).Max());
        var pol = new CwPolicy
        {
            DataContext = new CurePolicyVm(fake, racks, levels),
        };
        // 演示选中联动（V0.0.57 用户拍板：套用目标可选 + 生效中徽标）：切到
        // 预置"标准固化"——底部显示套用目标下拉（缺省「自定义」）+套用按钮；
        // 列表里「自定义」行同时亮"生效中"徽标——两个新能力一屏看全。
        var polVm = (CurePolicyVm)pol.DataContext;
        polVm.SelectedPolicy = polVm.Policies.First(p => p.IsPreset);
        // V0.0.74 光栅控制带演示开态：标志物点亮 + 开关"已启用" + 副文换门控口径，
        // 一屏看全该条带能表达的三层信息（关态时图标压暗、文字换"到位即计时"）。
        polVm.EditGrillGate = true;
        Shot(pol, "cs-policy.png", 1000);

        // ---------- IO 通讯测试窗（独立演示总线：确定性推进 DI 快照） ----------
        var testBus = new MockPointTableBus();
        testBus.Start(cfg);
        Pump(2500); // 等 Mock 推进两拍（DI 有读数）
        var iot = new CwIoTest { DataContext = new CureIoTestVm(testBus, cfg) };
        Shot(iot, "cs-iotest.png", 900);
        testBus.Dispose();

        // ---------- 用户管理窗（V0.0.49 三级角色；Dev 视角全功能可用） ----------
        // 选中 dev 行 = 展示"开发者永不可删/仅本人可改"的选中原因提示（教学信息量更大；
        // Dev 视角下其余账号的重置/删除按钮全亮）。
        var acvm = new CureAccountVm(fake, OperatorRole.Dev);
        acvm.SelectedUser = acvm.Users.FirstOrDefault(u => u.Role == OperatorRole.Dev);
        var acw = new CwAccounts { DataContext = acvm };
        Shot(acw, "cs-operators.png", 900);

        // ---------- 过账配置窗（L4） ----------
        var mp = new CwMesPost { DataContext = new CureMesPostVm(fake) };
        Shot(mp, "cs-mespost.png", 900);

        // ---------- 扫码枪配置窗（V0.0.77，**dev 专属**，客户向文档不得引用） ----------
        // 种子 ini 无 [Scanner] 定位 → VM 打开即现场预置态（启用 + USB 关键字），
        // 正好展示"转接线虚拟串口自动找口"的推荐口径（保存才落盘）。
        var sc = new CwScannerConfig { DataContext = new CureScannerVm(fake) };
        Shot(sc, "cs-scanner.png", 900);

        // ---------- 光栅报警现场确认窗（V0.0.97 三步流程） ----------
        // 步骤一：报警库位清单（每行两个处置按钮：误报·解除 / 有产品取出）。
        var alarmVm = new CureAlarmVm(() => GrillAlarmResetMode.Manual);
        alarmVm.Refresh([(1, 1), (3, 2)]);
        var aw = new CwAlarm { DataContext = alarmVm };
        ShotFrame(aw, "cs-alarm-confirm.png", 800);
        // 步骤二：补扫被取出的产品 SN（扫码补扫提示 + 已扫清单）。
        alarmVm.Items[0].TakeOut.Execute(null);
        alarmVm.TryHandleOutScan("SN-2026-000123");
        alarmVm.TryHandleOutScan("SN-2026-000124");
        ShotFrame(aw, "cs-alarm-scanout.png", 600);
        aw.Hide();
        try { aw.Close(); } catch { }

        // ---------- 固化追溯报表窗（V0.0.97：库位↔SN↔固化时长） ----------
        // 种子数据走真实追溯库（seed 目录的 DataBase\CureLine.db3）——报表读的就是
        // 生产那张表，不是 P 图。
        try
        {
            var traceStore = new SlotProductTraceStore(new SqliteHelper(AppPaths.DatabaseFile));
            traceStore.EnsureSchema();
            var seedNow = DateTimeOffset.Now;
            traceStore.AddBound(1, 1, "SN-2026-000123", seedNow.AddHours(-3));
            traceStore.AddBound(1, 1, "SN-2026-000124", seedNow.AddHours(-3));
            traceStore.AddBound(3, 2, "SN-2026-000201", seedNow.AddHours(-2));
            traceStore.MarkCuringStarted(1, 1, seedNow.AddHours(-3), 120);
            traceStore.MarkLeft(1, 1, seedNow.AddHours(-1), 120 * 60, SlotTraceEndReason.Released);
            traceStore.MarkTakenOut(3, 2, "SN-2026-000201", seedNow.AddMinutes(-30), 30 * 60);

            // 库位格子数据与主窗演示口径同源（10 架×3 层单架；行优先=先层后站，
            // 下拉面板铺出来与主页卡片网格同排布——V0.0.100）。
            var trLocCodes = new List<string>();
            for (int level = 1; level <= 3; level++)
            for (int rack = 1; rack <= 10; rack++)
                trLocCodes.Add(SlotLocationCode.EncodeInRack(rack, level));
            var trGroups = new List<CureTraceLocGroup> { new("1号固化架", 10, trLocCodes) };
            var trVm = new CureTraceReportVm(traceStore, null, trGroups);
            trVm.QueryAsync();          // 开窗即查（生产同款）
            var tr = new CwTraceReport { DataContext = trVm };
            ShotFrame(tr, "cs-trace-report.png", 1200);
            tr.Hide();
            try { tr.Close(); } catch { }
        }
        catch (Exception ex) { Log($"WARN 追溯报表镜头失败：{ex.Message}"); }

        // ---------- 扫码拦截提示窗（V0.0.99：红线拦截的告知窗） ----------
        // 现场红线拦截必须让操作员停下来看清楚为什么没扫进去——状态条闪一行不够。
        try
        {
            var noticeWin = new CwScanNotice
            {
                DataContext = new CureScanNoticeVm(
                    "扫码被拦截：上一个绑定流程未结束",
                    "A01 绑定未结束，请再扫一次 A01 结束绑定",
                    "请再扫一次上面的库位码，结束上一次的绑定流程，然后再扫其他库位。",
                    () => { }),
            };
            ShotFrame(noticeWin, "cs-scan-notice.png", 620);
            noticeWin.Hide();
            try { noticeWin.Close(); } catch { }
        }
        catch (Exception ex) { Log($"WARN 扫码提示镜头失败：{ex.Message}"); }

        // ---------- 放回产品固化时长口径确认窗（V0.0.99） ----------
        // 之前 8 小时 + 计划 24 小时 → 本盘再固化 16 小时即累计达标。
        try
        {
            var reloadWin = new CwSlotReload
            {
                DataContext = new CureSlotReloadVm(new SlotReloadPrompt
                {
                    ProductSn = "SN-2026-000123",
                    LocationCode = "C04",
                    Rack = 3,
                    Level = 1,
                    PreviousLocationCode = "B02",
                    PriorMinutes = 480,
                    PlanMinutes = 1440,
                }, () => { }),
            };
            ShotFrame(reloadWin, "cs-slot-reload.png", 760);
            reloadWin.Hide();
            try { reloadWin.Close(); } catch { }
        }
        catch (Exception ex) { Log($"WARN 放回口径镜头失败：{ex.Message}"); }

        // ---------- 主窗流转后期（更多仓位走过一轮；避开 Mock 演示掉线窗口） ----------
        Pump(6000);
        ShotFrame(main, "cs-main-flow2.png");

        // ---------- 主窗深色主题帧（README 主视觉对照；同进程热切主题字典，
        //   无需重启——Mock 总线照常流转）。
        //   不直调 ThemeManager.ApplyTheme：它用相对 pack URI "/Themes/Dark.xaml"，
        //   相对的是 Application 根（harness 里=DocShot 程序集，查无此文件致
        //   FATAL IOException 中断全局拍摄）。
        //   换装语义与产品 ApplyTheme 一致的要点：**只换"主题键板"所在槽**，
        //   不得动主样式字典（Cure.App.Resources——FreshButton/Geo.* 等）。
        //   本 harness 装填顺序 [0]=主样式、[1]=主题（跑 shot 前 Add 的），一次
        //   把 Blind merged[0]=Dark 的教训（V0.0.50 首拍把主样式字典换没了，
        //   深色帧半坏样式被用户目检逮住）——故按 Source 认出 Themes/ 槽替换。
        var darkDict = new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/CureStation;component/Themes/Dark.xaml"),
        };
        var merged = app.Resources.MergedDictionaries;
        int themeSlot = -1;
        for (int i = 0; i < merged.Count; i++)
        {
            var src = merged[i].Source?.OriginalString;
            // 精确认宿主键板槽（V0.0.109：库字典 Source 也含 "/Themes/"，宽匹配
            // 会把库样式槽当键板换掉——半坏视觉重演）
            if (src != null && src.Contains("/CureStation;component/Themes/")) { themeSlot = i; break; }
        }
        if (merged.Count == 0) merged.Add(darkDict);
        else if (themeSlot < 0) merged[merged.Count - 1] = darkDict; // 兜底：末槽=键板
        else merged[themeSlot] = darkDict;
        // Current 同步（private set，反射写——只影响主题钮"切到 X"文案，让
        // 截图里顶栏按钮语义与画面一致；产品链路遥不可及，是 harness 层）。
        typeof(CureStation.Themes.ThemeManager)
            .GetProperty("Current")!
            .SetValue(null, "Dark", null);
        Pump(800);
        ShotFrame(main, "cs-main-dark.png");

        // 主窗不 Close（关窗链有确认框风险）；进程收尾统一 Exit。
        main.Hide();
        try { (main.DataContext as CureMainVm)?.Dispose(); } catch { }
        _ownerSource = null;
    }

    /// <summary>
    /// 主窗"高进度计时"演示帧（cs-main-curing.png）：Mock 演示的计时卡恒是
    /// "真实边沿刚开跑"口径（剩 119 分/进度 1%），拍不到断电续算口径的高进度
    /// 填充；而 500ms 刷会拿状态机实时剩余覆盖手工态。本段：反射停 500ms 刷
    /// → 手工把 rack1/L1 刷成 Curing 剩 47/共 120（=61%，对齐设计图 B02 口径）
    /// → 拍帧 → finally 复跑刷新（下一拍即被真实状态改写，对后段帧零污染）。
    /// 反射 private 计时器仅 harness 演示用，不进生产代码。
    /// </summary>
    private static void InjectCuringFrame(CwMain main, string file)
    {
        System.Windows.Threading.DispatcherTimer? timer = null;
        try
        {
            if (main.DataContext is CureMainVm vm)
            {
                timer = typeof(CureMainVm).GetField("_refreshTimer",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)?.GetValue(vm)
                    as System.Windows.Threading.DispatcherTimer;
                timer?.Stop();
                // 手工快照：rack1/L1 托盘在架 + 黄灯亮（托盘副文/ToolTip 口径来源）
                var snap = new PointTableSnapshot(new Dictionary<IoPointKey, bool>
                {
                    [new IoPointKey(true, IoPointRole.TrayDetect, 1, 1)] = true,
                    [new IoPointKey(false, IoPointRole.LampYellow, 1, 1)] = true,
                }, DateTimeOffset.Now);
                vm.Slots.FirstOrDefault(s => s.Rack == 1 && s.Level == 1)
                    ?.Refresh(snap, true, new SlotStatus(SlotPhase.Curing, 120, 47),
                        boundProductCount: SlotBindingStore.Load()?.Bindings
                            .FirstOrDefault(b => b.Rack == 1 && b.Level == 1)?.ProductCount ?? 0);
                // 统计条（⚡剩余最短/五态计数）同拍重算——刷新停在注入拍，不手动
                // 重算的话顶栏还挂着注入前数值，与卡内 47 分对不上（演示帧自治愈态）。
                typeof(CureMainVm).GetMethod("RefreshStats",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)?.Invoke(vm, null);
            }

            Pump(120);
            ShotFrame(main, file);
        }
        catch (Exception ex)
        {
            Log($"WARN 高进度演示帧失败（跳过）：{ex.Message}");
        }
        finally
        {
            timer?.Start();  // 复跑：下一拍 UI 即被真实状态改写
        }
    }

    // ───────────────────── 程序② CimGateway 截图 ─────────────────────
    private static void ShotGateway(Application app, string exeDir)    {
        // 资源换装：从 CimGateway 源 App.xaml 摘段生成的 Gw.App.Resources.xaml
        // （原 Styles/FreshBlue.xaml 已随 V0.0.20 弹窗统一样式删除，pack 必 404）
        // + 主题键板（程序①同款手法：ThemeManager 实际装载用的就是组件内 Themes 字典）。
        try
        {
            app.Resources.MergedDictionaries.Clear();
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/DocShot;component/Gw.App.Resources.xaml"),
            });
            // kaleidoscope.UI 库样式（V0.0.109 沉库，程序①同款理由——摘段生成时
            // MergedDictionaries 节整段移除，库样式键须手动合并）
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Kaleidoscope.UI;component/Themes/ChromeStyles.xaml"),
            });
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Kaleidoscope.UI;component/Themes/FreshStyles.xaml"),
            });
            var theme = Environment.GetEnvironmentVariable("DOCSHOT_THEME");
            theme = string.IsNullOrWhiteSpace(theme) ? "Light" : theme.Trim();
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(
                    $"pack://application:,,,/CimGateway;component/Themes/{theme}.xaml"),
            });
            app.Resources["BoolToVisibilityConverter"] = new System.Windows.Controls.BooleanToVisibilityConverter();
        }
        catch (Exception ex)
        {
            Log($"WARN 程序② 资源装填失败：{ex.Message}");
        }

        // 种子目录（独立于程序①——两程序分机部署的目录隔离习惯延续）
        AppPaths.BaseDir = Path.Combine(exeDir, "seed", "CimGateway");
        Directory.CreateDirectory(AppPaths.ConfigDir);
        Directory.CreateDirectory(AppPaths.BaseDir + "\\DataBase");
        WriteGatewaySeedIni(AppPaths.ConfigIni);
        UserAccountStore.Default.EnsureSeeded("123456", "123456");
        RunModeSettings.SaveLogin(AppPaths.ConfigIni, true, "admin", "123456");

        // 调试窗参数记忆（真实生产链：mes_params.json 全部静态参数）
        MesParamStore.RC_NO = "2405A2301";
        MesParamStore.PT_NO = "OP30";
        MesParamStore.MAC_NO = "CIM01";
        MesParamStore.MAC_LOC_NO = "L02";
        MesParamStore.PLANT = "TEST";
        MesParamStore.PRA_CODE = "PC01";
        MesParamStore.PRA_Value = "120";
        MesParamStore.Collect_Datetime = "2026-10-29 10:12:00";
        MesParamStore.ACTION = "I";
        MesParamStore.BC_NO = "BC00077";
        MesParamStore.SP_MEMO = "";
        MesParamStore.EMP_NO = "E0055";
        MesParamStore.TL_EL_NO = "";
        MesParamStore.IN_DATETIME = "2026-10-29 10:12:00";
        MesParamStore.CHECK_RESULT = "0";
        MesParamStore.BO_NUMBER = "BO00012";
        MesParamStore.SaveParams();

        var fake = new SilentGatewayDialogs();

        // ---------- 主窗（未连接 → 连接设备 → 8 机台跑起来） ----------
        // 完全离屏 + 不激活 + 不进任务栏（同程序①主窗——"完全后台静默"口径）
        var main = new GwMain
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000, Top = -20000,
            WindowState = WindowState.Normal,
            ShowActivated = false,
            ShowInTaskbar = false,
            DataContext = new GwMainVm(fake),
        };
        main.Show();
        _ownerSource = main;
        Pump(1000);
        //（gw-main-idle 待机帧已删：手册只引用 gw-main 连接后态，空闲帧无消费者）

        // 连接设备：Simulate=1 → 8 机台模拟 PLC 全流程（真实生产链）
        ((GwMainVm)main.DataContext).ConnectMultiCommand.Execute(null);
        Pump(8000);                                // 网关拉起 + 日志滚动一波
        ShotFrame(main, "gw-main.png");

        // ---------- 登录窗 ----------
        var login = new GwLogin();                 // VM 由窗内装配（生产同链）
        Shot(login, "gw-login.png", 800);

        // ---------- MES 交互实时日志窗（-1 全部机台） ----------
        var log1 = new GwLog(-1);
        Shot(log1, "gw-log.png", 900);

        // ---------- MES 接口调试窗（API0027 表单 + JSON 预览） ----------
        var dbg = new GwDebug();
        Shot(dbg, "gw-debug.png", 900);

        //（gw-alarm 报警窗帧已删：手册无引用，报警窗不进操作文档）

        // ---------- 修改密码窗 ----------
        var cpw = new GwChangePwd("admin", LoginRole.Admin);
        Shot(cpw, "gw-changepwd.png", 800);

        // ---------- 网关设置窗（dev 专属——仅内部版，客户两版零出现） ----------
        var cfgW = new GwGatewayConfig();
        Shot(cfgW, "gw-config.png", 1000);

        // ---------- 整线过账映射窗（V0.0.115：6 条网线 / 工站 / 上报项 + PLC 地址现场配置） ----------
        var postW = new GwPosting();
        Shot(postW, "gw-posting.png", 1000);

        // 主窗不 Close（OnClosing 有"是否退出？"直弹 MessageBox，见 Main 收尾注释）
        main.Hide();
        try { (main.DataContext as GwMainVm)?.Dispose(); } catch { }
        _ownerSource = null;
    }

    // ═══════════════════ 通用工具区 ═══════════════════

    private static void Log(string msg)
    {
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {msg}";
        Console.WriteLine(line);
        try { File.AppendAllText(_metrics, line + Environment.NewLine, new UTF8Encoding(false)); }
        catch { }
    }

    /// <summary>
    /// 消息泵：等待 ms 毫秒且持续处理 WPF 消息（STA 主线程不能 Sleep 干等，
    /// 否则渲染/布局停摆——skill"sleep 等首帧"的 WPF 版）。
    /// </summary>
    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            try { Thread.Sleep(Math.Max(0, ms)); }
            finally { frame.Continue = false; }
        }));
        Dispatcher.PushFrame(frame);
    }

    /// <summary>子窗截图生命周期：Show → Pump → 截 → Close（无模态）。</summary>
    private static void Shot(Window w, string file, int pumpMs = 700)
    {
        ShotFrame(w, file, pumpMs);
        w.Hide();
        try { w.Close(); } catch { }
    }

    /// <summary>只截不关（主窗等复用窗口用）。</summary>
    private static void ShotFrame(Window w, string file, int pumpMs = 700)
    {
        // Prep 复刻：子窗挂主窗 Owner（生产 DialogService 同款语义）
        if (_ownerSource != null && !ReferenceEquals(w, _ownerSource))
        {
            try { if (w.Owner != _ownerSource) w.Owner = _ownerSource; } catch { }
        }
        // ---------- 后台截图准备（V0.0.50 后台化） ----------
        // 语义：所有窗完全离屏 + 不抢焦点 + 不进任务栏——现场机台上跑 harness
        //   不打扰操作员（用户拍板：界面不在前台也要能截到正确的图）。手段：
        //   ① ShowActivated=false：Show 只建 HWND 不置前——键盘鼠标焦点零打扰；
        //   ② ShowInTaskbar=false：任务栏不蹦图标（用户实测反馈"主界面截图
        //      还是打扰我"——图标闪现也算打扰，一并静默）；
        //   ③ 窗口位置挪到虚拟桌面外（-20000,-20000）：屏幕上看不到窗；压过
        //      XAML 里 CenterOwner/CenterScreen 等启动定位（定位语义对截图
        //      无意义——RTB 按视觉树渲染，与窗口在屏幕上的位置无关）；
        //   ④ WindowState=Normal：主窗缺省 Maximized 的设定在离屏下按理解态
        //      1280×760 截（SizeToContent / Height 定格不受影响）。
        try { w.ShowActivated = false; } catch { }
        try { w.ShowInTaskbar = false; } catch { }
        try
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -20000;
            w.Top = -20000;
        }
        catch { }
        try { w.WindowState = WindowState.Normal; } catch { }
        if (string.IsNullOrEmpty(file)) throw new InvalidOperationException("file 必填");
        try
        {
            w.Show();
        }
        catch (Exception ex)
        {
            Log($"FAIL {file} Show 异常：{ex.Message}");
            _failCount++;
            return;
        }
        Pump(pumpMs);
        Capture(w, file);
    }

    // ---------- 截图实现（R2：PrintWindow 含标题栏 + RTB 兜底） ----------

    private static void Capture(Window w, string file)
    {
        string path = Path.Combine(_imgs, file);
        BitmapSource? print = null;
        (int distinct, int dark) mPrint = (0, 0);
        try
        {
            var helper = new System.Windows.Interop.WindowInteropHelper(w);
            var hwnd = helper.EnsureHandle();
            print = ShotPrintWindow(hwnd);
            if (print != null)
                mPrint = Metrics(print, out _);
        }
        catch (Exception ex) { Log($"WARN PrintWindow {file}：{ex.Message}"); }

        // RTB（WPF 视觉树必渲染。V0.0.50 二轮定版：**RTB 优先当成品**——
        // PrintWindow 拍的是 OS 合成的整窗位图，会把窗口外圈 DWM 阴影区一起
        // 拍进来，离屏下阴影区无合成内容**变纯黑**（用户实拍反馈"截图要去
        // 黑边，有黑边不好看"）；两程序全部窗体都是 WindowStyle=None 无边框
        // 自绘（品牌标题条本就是视觉树元素），RTB 只渲染视觉树内容——
        // **天然无阴影无黑边**，且与窗口是否离屏/是否在前台完全无关（完全
        // 后台静默的同盟军）。print 降为兜底：RTB 异常/不健康时才用。
        BitmapSource? rtb = null;
        (int distinct, int dark) mRtb = (0, 0);
        try
        {
            rtb = ShotRtb(w);
            if (rtb != null)
                mRtb = Metrics(rtb, out _);
        }
        catch (Exception ex) { Log($"WARN RTB {file}：{ex.Message}"); }

        string used = "none";
        if (rtb != null && Healthy(mRtb))
        {
            SavePng(rtb, path);
            used = "rtb";
        }
        else if (print != null && Healthy(mPrint))
        {
            SavePng(print, path);
            used = "print";
        }
        else
        {
            _failCount++;
        }
        Log($"SHOOT {file} rtb={mRtb.distinct}/{mRtb.dark} print={mPrint.distinct}/{mPrint.dark} " +
            $"used={used} {(used != "none" ? "PASS" : "FAIL")}");
    }

    private static bool Healthy((int distinct, int dark) m) => m.distinct >= 6 && m.dark >= 8;

    private static void SavePng(BitmapSource src, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>PrintWindow 含标题栏版（PW_RENDERFULLCONTENT=2，DWM 复合窗可用）。</summary>
    private static BitmapSource? ShotPrintWindow(IntPtr hwnd)
    {
        if (wndRect(hwnd, out var rect) == 0) return null;
        int w = rect.Right - rect.Left;
        int h = rect.Bottom - rect.Top;
        if (w <= 0 || h <= 0) return null;

        IntPtr hdcScreen = GetDC(IntPtr.Zero);
        IntPtr mem = CreateCompatibleDC(hdcScreen);
        var bi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w, biHeight = -h, biPlanes = 1,
                biBitCount = 32, biCompression = 0,
            },
        };
        IntPtr dib = CreateDIBSection(hdcScreen, ref bi, 0, out _, IntPtr.Zero, 0);
        try
        {
            if (dib == IntPtr.Zero) return null;
            var old = SelectObject(mem, dib);
            bool ok = PrintWindow(hwnd, mem, 2);
            SelectObject(mem, old);
            if (!ok) return null;
            var bmp = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                dib, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            if (dib != IntPtr.Zero) DeleteObject(dib);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, hdcScreen);
        }
    }

    /// <summary>
    /// RenderTargetBitmap 纯 WPF 视觉树版（不含 OS 标题栏/阴影——无黑边）。
    /// 尺寸按本机 DPI 缩放（1.5x 屏上 1280 逻辑宽 → 1920 物理像素成品，
    /// 与 print 拍的同清晰度；96dpi 屏退化为原逻辑尺寸，两态都成立）。
    /// </summary>
    private static BitmapSource ShotRtb(Window w)
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(w);
        int px = Math.Max(1, (int)Math.Ceiling(w.ActualWidth * dpi.DpiScaleX));
        int py = Math.Max(1, (int)Math.Ceiling(w.ActualHeight * dpi.DpiScaleY));
        var rtb = new RenderTargetBitmap(
            px, py, dpi.DpiScaleX * 96, dpi.DpiScaleY * 96, PixelFormats.Pbgra32);
        rtb.Render(w);
        return rtb;
    }

    /// <summary>R3 非空校验：内容区（跳标题区）每 7px 采 distinct/深色像素数。</summary>
    private static (int distinct, int dark) Metrics(BitmapSource bmp, out long samples)
    {
        samples = 0;
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        int skipTop = Math.Min(60, h / 10);
        var converted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[Math.Max(16, w * h * 4)];
        converted.CopyPixels(pixels, Math.Max(1, w * 4), 0);
        var colors = new HashSet<int>();
        int dark = 0;
        for (int y = skipTop; y < h; y += 7)
        {
            for (int x = 0; x < w; x += 7)
            {
                int idx = (y * w + x) * 4;
                byte b = pixels[idx], g = pixels[idx + 1], r = pixels[idx + 2];
                samples++;
                colors.Add(((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4));
                if (r + g + b < 240) dark++;
            }
        }
        return (colors.Count, dark);
    }

    // ---------- 种子 ini（模拟开关只写 [setting]） ----------

    private static void WriteCureSeedIni(string path)
    {
        var lines = new StringBuilder();
        lines.AppendLine("[setting]");
        lines.AppendLine("Language=CH");
        lines.AppendLine("Simulate=1");               // Mock 总线演示流转
        // 主题拣选（截图对拍用）：环境变量 DOCSHOT_THEME=Dark/Light——不设=缺省 Light
        // （缺键走 App.OnStartup 的 IniFile 缺省自愈，与产品缺省口径一致）
        var theme = Environment.GetEnvironmentVariable("DOCSHOT_THEME");
        if (!string.IsNullOrWhiteSpace(theme))
            lines.AppendLine($"Theme={theme.Trim()}");
        lines.AppendLine("[MES]");
        lines.AppendLine("Url_API0027=");            // URL 空 → 门槛双保险不发请求
        lines.AppendLine("Url_API0030=");
        lines.AppendLine("Url_API0032=");
        lines.AppendLine("[CuringMes]");
        lines.AppendLine("Enabled=1");               // 顶栏显示"过账：已启用"
        lines.AppendLine("Side=R");
        lines.AppendLine("TimeUnit=Seconds");
        lines.AppendLine("PostInAt=Arrive");
        lines.AppendLine("PostAbortOut=1");
        lines.AppendLine("RackSides=");
        lines.AppendLine("MacNo=OP30");
        lines.AppendLine("MacLocNo=BD01");
        lines.AppendLine("Plant=TEST");
        lines.AppendLine("PraCode=P01");
        lines.AppendLine("CheckResult=0");
        File.WriteAllText(path, lines.ToString(), new UTF8Encoding(false));
        Log($"SEED cure ini -> {path}");
    }

    private static void WriteGatewaySeedIni(string path)
    {
        var lines = new StringBuilder();
        lines.AppendLine("[setting]");
        lines.AppendLine("Language=CH");
        lines.AppendLine("Simulate=1");              // 8 机台模拟 PLC 全流程
        lines.AppendLine("[MES]");
        foreach (var k in new[] { "0027", "0028", "0030", "0031", "0032", "0033" })
            lines.AppendLine($"Url_API{k}=");
        File.WriteAllText(path, lines.ToString(), new UTF8Encoding(false));
        Log($"SEED gateway ini -> {path}");
    }

    // ---------- 静默对话框（防强调框卡截图的绝对护栏） ----------

    private sealed class SilentCureDialogs : CureDialogs
    {
        public void ShowMessage(string message, string title) { }
        public bool Confirm(string message, string title) => true;   // 放行关窗链
        public bool ShowPointTable() => false;
        public bool ShowCuringPolicy() => false;
        public (string User, OperatorRole Role)? ShowLogin() => null;
        public void ShowAccounts(OperatorRole actor) { }
        public bool ShowWorkOrder(OperatorRole? currentRole) => false;
        public bool ShowMesPostConfig() => false;
        public bool ShowScannerConfig() => false;   // V0.0.77 桩跟进（镜头段显式构造配置窗）
        public bool ShowLicenseActivation() => false;   // V0.0.54 桩跟进（演示态不会开激活窗）
        public void ShowIoTest(IPointTableBus bus, PointTableConfig config) { }
        public void ShowLog(CureLogSnap snapshot) { }                 // 日志窗桩（截图段另开真实 LogWindow）
        public void Shutdown() { }                                    // harness 不退出
        // 报警复位窗桩（V0.0.69 接口补齐）：harness 截图不弹真实复位窗（镜头
        // 另拍该窗时需显式构造，与日志窗同款口径）。
        public void ShowGrillAlarmReset(CureStation.ViewModels.GrillAlarmResetCoordinator presenter) { }
        public void CloseGrillAlarmReset() { }
        // 追溯报表窗桩（V0.0.97 接口补齐）：镜头段显式构造真实窗拍（同日志窗口径）。
        public void ShowTraceReport(SlotProductTraceStore store, Func<string?>? askSavePath,
            System.Collections.Generic.IReadOnlyList<CureStation.ViewModels.TraceLocationGroup>? locationGroups) { }
        // 扫码拦截提示窗桩（V0.0.99 接口补齐）：镜头段显式构造真实窗拍。
        public void ShowScanNotice(string title, string message, string detail) { }
        // 放回口径确认窗桩（V0.0.99 接口补齐）：镜头段显式构造真实窗拍。
        public CureLine.Core.Curing.SlotReloadChoice AskSlotReloadBasis(
            CureLine.Core.Curing.SlotReloadPrompt prompt) => CureLine.Core.Curing.SlotReloadChoice.Cancel;
        // 库位绑定管理窗桩（V0.0.125 接口补齐）：harness 截图不弹真实绑定管理窗
        // （镜头段如需该窗另行显式构造，同日志窗口径）。
        public void ShowSlotBinding(CureLine.Core.Curing.SlotBindingSession session,
            SlotProductTraceStore trace) { }
    }

    private sealed class SilentGatewayDialogs : GwDialogs
    {
        public void ShowMessage(string message, string title, GwDialogImage image = GwDialogImage.Info) { }
        public bool Confirm(string message, string title) => true;
        public bool? ConfirmOrCancel(string message, string title) => true;
        public (bool Ok, LoginRole Role, string User) ShowLogin() => (false, LoginRole.None, "");
        public void ShowChangePassword(string currentUser, LoginRole role) { }
        public bool ShowGatewayConfig() => false;   // V0.0.32 网关窗改名（ShowPlcConfig→ShowGatewayConfig），桩跟进
        public void ShowAlarm(string message, string name) { }
        public void ShowImage(string imagePath) { }
        public void ShowMesLog(int station) { }
        public void ShowMesDebug() { }
        public bool ShowMesPosting() => false;   // V0.0.115 桩跟进（镜头段显式构造真实窗拍）
        public bool ShowLicenseActivation() => false;   // V0.0.54 桩跟进（演示态不会开激活窗）
        public void RestartApp() { }
        public void CreateDesktopShortcut() { }
    }

    // ---------- Win32（PrintWindow 截图三件套） ----------
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    private static int wndRect(IntPtr hwnd, out RECT r) { var ok = GetWindowRect(hwnd, out r); return ok ? 1 : 0; }
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags); // flags=2=FULLCONTENT
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc,
        ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public short biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }
}
