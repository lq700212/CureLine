// =========================================================================
// App：固化程控程序入口（程序①）
//
// 干什么：OnStartup 确保 config/DataBase/log 目录（kernel32 不自动建目录，
//   老项目血泪）、挂全局异常兜底、软件授权门禁（未激活先弹激活窗）、
//   装配 MainViewModel + MainWindow，并起每小时授权巡检。
// 怎么改：新增窗体一律经 IDialogService 开（VM 不许 new Window）；
//   启动参数（点表/演示开关）走 config/pointtable.json + config.ini。
// 授权说明：V0.0.62 起授权真源收口在 kaleidoscope 子模块
//   Kaleidoscope.Security（设备码+era 挑战值+试用/永久+防回拨三存储），与
//   HJVision 同一套下沉代码；产品 ID 用 LicenseHost.Setup 注入为 CureLine
//   （0x434C），HJVision 的激活码在这里被产品隔离拒绝。
//   演示模式（config.ini [setting] Simulate=1）免激活放行（与 Mock 总线同口径）。
// =========================================================================

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CureStation.Themes;
using CureStation.ViewModels;
using CureLine.Core.Infrastructure;
using CureLine.Core.Security;
using CureLine.Core.Services;
using CureLine.ViewModels;

namespace CureStation;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // ── 渲染模式应急开关（V0.0.110，2026-11-18）──
        // 干什么：环境变量 CURELINE_SOFT_RENDER=1 时强制 WPF 软件渲染（Tier 0 等价）。
        // 为什么：现场显卡驱动异常（花屏/黑块/闪烁/投影发糊）或怀疑 GPU 问题时，
        //   用它可以一键切纯 CPU 渲染做对照，不改任何配置、不影响正常机器。
        // 注意：必须在任何 Window 创建之前设置才生效（进程级一次性），故放最前。
        if (Environment.GetEnvironmentVariable("CURELINE_SOFT_RENDER") == "1")
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        // 启动期可能先弹独立的激活窗（还没有主窗）——显式关闭模式防止
        // "激活窗一关应用就自动退出"；主窗建好后再恢复 OnLastWindowClose。
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 目录确保（删库不怕：AppPaths 全面 FirstTouch 目录存在性由各服务自理，
        // 这里兜底最关键的 config 目录——点表 JSON 落它下面）
        Directory.CreateDirectory(AppPaths.ConfigDir);
        Directory.CreateDirectory(AppPaths.LogDir);

        // ── 软件授权门禁（启动）：演示模式免激活；未授权先弹激活窗，仍未授权则退出 ──
        // V0.0.62 起真源在 kaleidoscope 子模块（LicenseHost.Setup 注入产品/桥/注册表
        // 覆盖点——必须在首次 Refresh 之前，否则本产品码被按别家产品拒绝）。
        // 【V0.0.109 启动提速】Setup 提前到启动重活之前——Setup 只是幂等注入
        // 覆盖点（桥/桥 provider 都是"用时现读"，不依赖后续装载顺序），随后
        // 立刻后台预热设备指纹（WMI 三查冷启动几百 ms~秒级，此前在 Refresh
        // 首调时同步阻塞 UI 线程；Warmup 钩子库 V1.x 已有但一直没接线）——
        // 启动配置/主题装载与 WMI 并行跑，Refresh 前只等剩余部分。
        LicenseHost.Setup();
        Task warmup = Task.Run(() =>
        {
            if (!LicenseHost.IsSimulated)       // 演示态 Refresh 短路不走指纹——白查一次 WMI 没意义
                LicenseHost.Warmup();
        });

        // 数据库与账号（P3.2）：建表（cure_record/operators/app_meta 兜底）+ 播种三级预置账号。
        // 【启动提速 V0.0.126】原先在这里同步跑在 UI 线程——SQLite 首次加载 + 建表 + 播种
        // 是冷启动最重的一块（冷盘实测可达 ~0.6s），直接挡住主窗出现。现改为主窗首帧出来
        // 后由 StartDatabaseBootstrap 后台跑（见 win.Show 之后），登录窗/账号管理窗打开前
        // 经 WaitDatabaseBootstrap 收口。初始密码只在此一处，上线必须在用户管理窗改掉。

        // 启动配置（P3.2 后半）：读 config.ini——语言 + [MES] 6 接口 URL（过账用）
        // + MES 参数记忆（mes_params.json，静态参数的回退源）。ini 缺键自动回填。
        AppConfig.Load();

        // 双主题（2026-10-29）：按 [setting] Theme（Dark/Light，缺省 Light、非法回
        // Light）换主题字典——缺省值同时借 IniFile 自愈语义落盘（首次启动补键，
        // 铁律 8：config.sample.ini 同步了该键）。放在授权窗之前：激活窗也用主题键板。
        ThemeManager.ApplyTheme(IniFile.ReadStr(AppPaths.ConfigIni, "setting", "Theme", ThemeManager.DefaultTheme));

        // 指纹预热收口（上限 2s）：正常时启动配置/主题装载已把 WMI 掩盖，
        // 这里基本 0 等待即命中缓存；WMI 服务异常卡死也不拖门禁（超时放行，
        // Refresh 内部缓存未命中自会同步重查并给出失败原因）。
        warmup.Wait(2000);
        LicenseHost.Refresh();
        // V0.0.123：启动门禁加 CheckFeature(1=启动采集)——完整性/环境校验失败同样
        // 视同未授权，经激活窗重试后仍不通过即退出（演示模式两者同源短路放行）。
        if (!(LicenseHost.IsProductionAllowed && LicenseHost.CheckFeature(1)))
        {
            var licenseVm = new LicenseActivationViewModel("固化程控");
            new LicenseActivationWindow { DataContext = licenseVm }.ShowDialog();
            // 激活窗是启动期第一个 Window，WPF 会自动把它设成 Application.MainWindow；
            // 关闭后清掉引用（V0.0.130），避免后续弹窗把已关闭的它当 Owner / 主窗。
            MainWindow = null;
            LicenseHost.Refresh();
            if (!(LicenseHost.IsProductionAllowed && LicenseHost.CheckFeature(1)))
            {
                Shutdown();
                return;
            }
        }
        LocalLogService.Write("软件授权：" + LicenseHost.ShortStatusText());

        // 全局异常兜底：骨架期避免现场闪退无任何提示（后续接 LocalLogService）
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"程序遇到意外错误：\n{args.Exception.Message}",
                "固化程控 - 错误", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var vm = new MainViewModel(new DialogService());
        var win = new MainWindow { DataContext = vm };
        MainWindow = win;
        win.Show();
        // 渲染层级进启动日志（V0.0.109 排障口）：Tier 0=无 GPU 加速（远程桌面/
        // 虚拟机）——该环境下投影模糊走 CPU 软渲染，"界面卡"先看这行定位环境。
        // V0.0.110 补 RenderMode：软渲染开关（CURELINE_SOFT_RENDER=1）下 Tier 判定
        // 仍可能报 2（.NET 4 起 Tier 只区分有/无硬件加速），以这行的实际模式为准。
        LocalLogService.Write(
            $"渲染层级 Tier={RenderCapability.Tier >> 16}（0=无 GPU 加速，软渲染）; " +
            $"RenderMode={RenderOptions.ProcessRenderMode}");
        // 数据库建表 + 预置账号播种（V0.0.126 启动提速）：等主窗首帧出来后后台跑
        // （与界面空闲并行，不跟 MainWindow 的 XAML 解析/首帧抢盘抢 CPU）；
        // 登录窗/账号窗打开前 WaitDatabaseBootstrap 收口，正常早已完成=0 等待。
        StartDatabaseBootstrap();
        // 模态弹窗"切后台再切回自动找回"护栏（Core 共享，机制见 ModalForegroundGuard 头注释）
        ModalForegroundGuard.Install(win);

        // 主窗已建好：恢复"最后一个窗口关闭即退出"的常规语义
        ShutdownMode = ShutdownMode.OnLastWindowClose;

        // 每小时巡检授权：试用到期/记录被改成无效码/指纹变化——正常生产中途
        // 失效必须立刻停程序（授权只许一处判定，见 kaleidoscope LicenseGate /
        // 宿主接线 LicenseHost）。
        StartLicensePatrol();
    }

    // ---------------------------------------------------------------------
    // 启动数据库引导（V0.0.126 启动提速）：
    //   建表 + 预置账号播种（三级预置 operator/admin/dev，初始密码只在此一处）
    //   原在主窗出现前同步跑在 UI 线程，SQLite 冷加载/建表/播种直接拖慢启动。
    //   现在主窗首帧出来后后台跑；本机操作员表在两处被消费：
    //     · 登录窗（DialogService.ShowLogin）——打开前列示在册账号；
    //     · 用户管理窗（DialogService.ShowAccounts）——门禁已保证先登录过。
    //   两处都先调 WaitDatabaseBootstrap（正常已跑完=0 等待），失败只写日志不阻登录窗
    //   （表没建出来时登录窗会按"空账号列表"降级，与原先的静默降级口径一致）。
    // ---------------------------------------------------------------------
    private static Task DatabaseBootstrapTask { get; set; } = Task.CompletedTask;

    /// <summary>启动后台建表 + 预置账号播种（幂等；只由 App.OnStartup 调一次）。</summary>
    private static void StartDatabaseBootstrap()
    {
        DatabaseBootstrapTask = Task.Run(() =>
        {
            new SqliteHelper(AppPaths.DatabaseFile).EnsureDatabase();
            OperatorStore.Default.EnsureSeeded("123456", "123456", "dev123");
        });
    }

    /// <summary>等待后台数据库引导完成（登录/账号窗打开前调用；失败记日志不抛出）。</summary>
    public static void WaitDatabaseBootstrap()
    {
        try
        {
            // 上限 5s：SQLite 正常建表+播种 <1s；盘故障也不能把窗口无限挂住。
            if (!DatabaseBootstrapTask.Wait(5000))
                LocalLogService.Write("数据库后台初始化超时（5s），账号/建表可能尚未完成");
        }
        catch (Exception ex)
        {
            LocalLogService.Write("数据库后台初始化失败：" + ex.GetBaseException().Message);
        }
    }

    /// <summary>
    /// 每小时重算授权状态；一旦失效（过期/指纹不符/码无效）提示并退出程序。
    /// 定时器声明周期随 Application（DispatcherTimer 由 Dispatcher 持有），
    /// 不需要字段引用；巡检只在 UI 线程跑（Refresh 的线程约定）。
    /// </summary>
    private static void StartLicensePatrol()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        timer.Tick += (_, _) =>
        {
            LicenseHost.Refresh();
            // 巡检同时复核 CheckFeature(2=周期巡检)：授权有效但完整性/运行环境异常
            //（Release-guard 下被调试/清单被改）也按失效停机。
            if (LicenseHost.IsProductionAllowed && LicenseHost.CheckFeature(2))
                return;
            timer.Stop();
            MessageBox.Show(
                "软件授权已失效，程序将退出。\n\n" + LicenseHost.StateText()
                + (string.IsNullOrEmpty(LicenseHost.LastReason) ? "" : "\n" + LicenseHost.LastReason)
                + "\n\n请联系厂商重新激活。",
                "软件授权", MessageBoxButton.OK, MessageBoxImage.Warning);
            Current?.Shutdown();
        };
        timer.Start();
    }
}
