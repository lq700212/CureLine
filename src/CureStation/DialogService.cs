// =========================================================================
// IDialogService：程序①自己的对话框出口（VM 开窗/提示唯一出口，MVVM 可测性关键）
//
// 干什么：VM 不许直接 new Window/MessageBox（那样 VM 就测不了）——
//   一律走本服务；测试用 FakeDialogService 桩（tests 工程）断言调用。
// 为什么与主程序 CimGateway（原 PlcMesBridge，程序②）的 IDialogService 平行而不下沉共享：
//   窗集合是程序的私有资产——程序①的窗集（点表配置/工单/权限）与主程序
//   （登录/网关配置/调试）完全不同，共用接口会把两个程序的窗耦合死。
// 怎么改：新增窗体在这里加专用方法（生产实现 + Fake 桩 + VM 测试三处同步）。
// =========================================================================

using System.Windows;
using CureLine.Core.Curing;
using CureLine.Core.Data;
using CureLine.Core.Security;
using CureLine.Core.Services;

namespace CureStation.ViewModels;

/// <summary>日志悬浮窗"系统状态卡"一行（标签 + 值）。</summary>
public sealed record SystemStatusRow(string Label, string Value);

/// <summary>
/// 日志悬浮窗的系统状态卡快照（打开一刻定格，不随主窗 500ms 续推——
/// 状态卡看的是"开窗时系统在什么状态"，日志流才是实时件）。
/// </summary>
public sealed record LogSystemSnapshot(string GeneratedAtText, IReadOnlyList<SystemStatusRow> Rows);

public interface IDialogService
{
    /// <summary>提示框（确定）。前阻塞，纯通知。</summary>
    void ShowMessage(string message, string title);

    /// <summary>是否框（是/否）。返回 true=是。</summary>
    bool Confirm(string message, string title);

    /// <summary>打开点表配置窗（模态）。返回 true 表示保存了点表（调用方可重建总线）。</summary>
    bool ShowPointTable();

    /// <summary>打开工艺策略窗（模态）。返回 true 表示保存了策略（调用方可刷新激活策略）。</summary>
    bool ShowCuringPolicy();

    /// <summary>
    /// 登录窗（模态）。返回 null=取消；成功返回（用户名, 角色）——
    /// 角色是工单页/策略窗/点表/用户管理等门禁的依据。
    /// </summary>
    (string User, OperatorRole Role)? ShowLogin();

    /// <summary>
    /// 打开用户管理窗（模态）。传当前登录者角色做本窗内的授权
    /// （admin 只管操作员，dev 全管；主窗门禁已拦 operator 与未登录）。
    /// </summary>
    void ShowAccounts(OperatorRole actor);

    /// <summary>
    /// 打开工单信息窗（模态，传当前登录者角色做门禁——权限不够的编辑区禁用）。
    /// 返回 true 表示保存了工单。
    /// </summary>
    bool ShowWorkOrder(OperatorRole? currentRole);

    /// <summary>打开过账配置窗（模态）。返回 true 表示保存了配置（调用方热更新过账服务）。</summary>
    bool ShowMesPostConfig();

    /// <summary>
    /// 打开扫码枪配置窗（模态，dev 开发者专属）。返回 true 表示保存了配置
    /// （调用方按新参数热重启扫码枪，不重启程序）。
    /// </summary>
    bool ShowScannerConfig();

    /// <summary>
    /// 打开软件激活窗（模态）。返回 true 表示激活成功（主窗刷新授权状态文案）。
    /// 两个程序各自实现（窗是程序私有资产），编排在 Core 的 LicenseActivationViewModel。
    /// </summary>
    bool ShowLicenseActivation();

    /// <summary>
    /// 打开 IO 通讯测试窗（模态）。bus=主窗已启动的共享总线（测试窗不建 TCP），
    /// config=点表配置（通道清单来源——通用化核心：点表怎么配测试窗就怎么显示）。
    /// </summary>
    void ShowIoTest(CureLine.Core.Comms.IPointTableBus bus, CureLine.Core.Comms.PointTableConfig config);

    ///
    /// <summary>打开日志/控制台悬浮窗（非模态、单例——已开则只刷新快照并置前）。</summary>
    void ShowLog(LogSystemSnapshot snapshot);

    /// <summary>
    /// 打开光栅报警人工复位窗（V0.0.69，非模态、单例）。presenter=弹窗编排器
    /// （MainViewModel 私有资产）——窗只做装配：DataContext=presenter，清单
    /// 热更/复位派发全在 presenter（见 GrillAlarmResetCoordinator 类头）。
    /// 已开则置前（防连点堆窗；清单本身已热更，窗口无需重开）。
    /// </summary>
    void ShowGrillAlarmReset(GrillAlarmResetCoordinator presenter);

    /// <summary>程序化关闭光栅报警人工复位窗（全解除/切回自动模式时收窗；未开为 no-op）。</summary>
    void CloseGrillAlarmReset();

    /// <summary>
    /// 打开固化追溯报表窗（V0.0.97，模态）。store=追溯库存取（主窗私有资产，
    /// 本窗只读不改）；askSavePath=导出 CSV 的保存路径询问（UI 线程弹保存框，
    /// VM 不碰 UI 窗）；locationGroups=库位格子选择数据（主窗按当前点表换算的
    /// 分组集合，一台固化架一组、组内行优先——报表下拉按它铺格子）。
    /// 窗内含"产品明细"与"库位汇总"两个视图。
    /// </summary>
    void ShowTraceReport(CureLine.Core.Data.SlotProductTraceStore store, Func<string?> askSavePath,
        System.Collections.Generic.IReadOnlyList<TraceLocationGroup>? locationGroups);

    /// <summary>
    /// 扫码拦截提示窗（V0.0.99，模态）：现场红线拦截时给操作员讲清"为什么没
    /// 扫进去、下一步怎么做"（纯告知，一个"知道了"按钮）。
    /// title=标题；message=主提示（一句话）；detail=操作指引（可空）。
    /// </summary>
    void ShowScanNotice(string title, string message, string detail);

    /// <summary>
    /// 打开库位绑定管理窗（V0.0.125，管理员+，模态）：解绑误扫产品 / 清空空闲
    /// 库位本轮绑定 / 解除待放回履历（只清运行期绑定与台账，不动状态机与追溯历史）。
    /// session=主窗扫码会话（改绑定即落盘并发 Changed 刷新主窗）；trace=追溯库
    /// （待放回台账的解除写 takeout_dismissed 标记，历史行保留）。
    /// </summary>
    void ShowSlotBinding(SlotBindingSession session, SlotProductTraceStore trace);

    /// <summary>
    /// 放回再加工产品时的"固化时长口径"确认窗（V0.0.99，模态）：
    /// 接着之前固化继续 / 完全重新开始 / 取消。返回操作员的选择
    /// （关窗=取消）。这是唯一决定整盘固化时长的入口，VM 不自己拍板。
    /// </summary>
    SlotReloadChoice AskSlotReloadBasis(SlotReloadPrompt prompt);

    /// <summary>程序化关闭主进程（退出）。</summary>
    void Shutdown();
}

/// <summary>生产实现：真 WPF 窗（确认/提示走自绘 ConfirmWindow，风格与其它弹窗统一）。</summary>
public sealed class DialogService : IDialogService
{
    public void ShowMessage(string message, string title) =>
        ShowConfirmWindow(message, title, confirmOnly: true);

    public bool Confirm(string message, string title) =>
        ShowConfirmWindow(message, title, confirmOnly: false);

    /// <summary>
    /// 给弹窗挂 Owner（有主时 CenterOwner 居主窗中央）。【V0.0.130 启动错误弹窗修复】
    /// WPF 在 Application.MainWindow 为 null 时会自动把"第一个构造出来的 Window"
    /// 设为 MainWindow——若随后把 Owner 设成 Application.MainWindow，而目标恰好就是
    /// 这个窗口自己，就抛 InvalidOperationException（"无法将 Owner 属性设置为其本身"）。
    /// 现场表现为启动时弹"程序遇到意外错误"。这里统一排除自身（对齐 CimGateway
    /// DialogService.Prep<T>）。
    /// </summary>
    private static T Prep<T>(T w, Window? owner = null) where T : Window
    {
        var target = owner ?? Application.Current?.MainWindow;
        // 只挂当前可见的窗口：已关闭的启动授权窗可能仍被 Application.MainWindow 引用，
        // 挂上去会把弹窗变成"已关闭窗口的从属窗"。
        if (target != null && !ReferenceEquals(w, target) && target.IsVisible)
            w.Owner = target;
        return w;
    }

    /// <summary>
    /// 自绘确认/提示窗唯一入口（V0.0.126）：替代原生 MessageBox（系统灰底方框与
    /// 软件圆角主题风格不搭）。必须在 UI 线程创建窗口；后台调用兜底封送回 UI。
    /// Owner 取当前活动窗口（嵌套模态时挂在最上层弹窗下，防确认框被父窗盖住），
    /// 无活动窗回落主窗；都没有（主窗未建）则不挂 Owner、居中屏幕（V0.0.130：
    /// 上次会把自动成为 MainWindow 的窗口自身设成 Owner → 抛"无法将 Owner 属性
    /// 设置为其本身"）。返回值=点主按钮（确认/知道了）为 true，取消/✕/Esc=false。
    /// </summary>
    private static bool ShowConfirmWindow(string message, string title, bool confirmOnly)
    {
        var app = Application.Current;
        if (app != null && !app.Dispatcher.CheckAccess())
            return app.Dispatcher.Invoke(() => ShowConfirmWindow(message, title, confirmOnly));

        ConfirmWindow? win = null;
        win = new ConfirmWindow();
        Prep(win, CurrentActiveWindow() ?? app?.MainWindow);
        win.WindowStartupLocation = win.Owner != null
            ? WindowStartupLocation.CenterOwner
            : WindowStartupLocation.CenterScreen;
        var vm = new ConfirmDialogViewModel(title, message, confirmOnly, () => win?.Close());
        win.Present(vm);
        return vm.Result;
    }

    /// <summary>当前界面最上层活动可见窗（嵌套弹窗确认框的 Owner；无则 null）。</summary>
    private static Window? CurrentActiveWindow()
    {
        try
        {
            var app = Application.Current;
            if (app == null)
                return null;
            Window? active = null;
            foreach (Window w in app.Windows)
                if (w.IsActive && w.IsVisible)
                    active = w;
            return active;
        }
        catch
        {
            return null;
        }
    }

    public bool ShowPointTable()
    {
        // 生产装配：VM 在服务里 new（测试绕过此窗直接实例化 VM 用 Fake 桩）。
        var win = Prep(new PointTableWindow
        {
            DataContext = new PointTableViewModel(new DialogService()),
        });
        return win.ShowDialog() == true;
    }

    public bool ShowCuringPolicy()
    {
        // 生产装配：同点表窗模式（VM 在服务里 new，测试用 Fake 桩）。
        // 架数/层数与主窗仓位网格同口径（点表最大架/层号，垫底 10×3）——
        // 可视化预览画布按它铺格子，双架点表时预览铺 20×3。
        var config = CureLine.Core.Comms.IoPointTableStore.Load();
        int racks = Math.Max(CureLine.Core.Curing.SlotLocationCode.RacksPerRow,
            config?.Devices.SelectMany(d => d.Bindings)
                .Where(b => b.Rack > 0).Select(b => b.Rack).DefaultIfEmpty(1).Max() ?? 10);
        int levels = Math.Max(CureLine.Core.Curing.SlotLocationCode.Levels,
            config?.Devices.SelectMany(d => d.Bindings)
                .Where(b => b.Level > 0).Select(b => b.Level).DefaultIfEmpty(1).Max() ?? 3);
        var win = Prep(new CuringPolicyWindow
        {
            DataContext = new CuringPolicyViewModel(new DialogService(), racks, levels),
        });
        return win.ShowDialog() == true;
    }

    public void ShowIoTest(CureLine.Core.Comms.IPointTableBus bus, CureLine.Core.Comms.PointTableConfig config)
    {
        // 生产装配：测试窗共享主窗总线（不自建 TCP——对齐 AgingTestSystem V1.23）。
        var win = Prep(new IoTestWindow
        {
            DataContext = new IoTestViewModel(bus, config),
        });
        win.ShowDialog();
    }

    public (string User, OperatorRole Role)? ShowLogin()
    {
        // 后台建表/预置账号播种（V0.0.126 启动提速）：登录窗列在册账号前等它收口
        // （与窗口构建并行，正常已跑完=0 等待；失败只记日志不拦登录窗）。
        App.WaitDatabaseBootstrap();
        // 生产装配：VM 在服务里 new（测试用 Fake 桩带出预置结果）。
        var vm = new LoginViewModel();
        var win = Prep(new LoginWindow
        {
            DataContext = vm,
        });
        return win.ShowDialog() == true ? (vm.LoginName, vm.Role!.Value) : null;
    }

    public void ShowAccounts(OperatorRole actor)
    {
        // 后台建表/播种收口（门禁已保证登录过；此处仅防御账号窗先于启动任务完成）。
        App.WaitDatabaseBootstrap();
        // 生产装配：用户管理窗（admin/dev 门禁在主窗；窗内授权再按实际角色）。
        var win = Prep(new AccountManagerWindow
        {
            DataContext = new AccountManagerViewModel(new DialogService(), actor),
        });
        win.ShowDialog();
    }

    public bool ShowWorkOrder(OperatorRole? currentRole)
    {
        // 生产装配：工单窗（门禁在 VM——角色不够的编辑区禁用）。
        // 物料上传动作接单线过账服务（Poster 现读盘上工单发 API0032）。
        // 工位布局开关（单/双工位面板）随开着窗那一刻的 [CuringMes] 配置。
        var win = Prep(new WorkOrderWindow
        {
            DataContext = new WorkOrderViewModel(new DialogService(), currentRole,
                uploadMaterial: side => CuringMesPosterHolder.Default?.UploadMaterial(side),
                postOptions: CuringMesOptions.Load()),
        });
        return win.ShowDialog() == true;
    }

    public bool ShowMesPostConfig()
    {
        // 生产装配：过账配置窗（L4 门禁在主窗；VM 在服务里 new，测试用 Fake 桩）。
        var win = Prep(new MesPostConfigWindow
        {
            DataContext = new MesPostConfigViewModel(new DialogService()),
        });
        return win.ShowDialog() == true;
    }

    public bool ShowScannerConfig()
    {
        // 生产装配：扫码枪配置窗（dev 门禁在主窗；VM 在服务里 new，测试用 Fake 桩）。
        var win = Prep(new ScannerConfigWindow
        {
            DataContext = new ScannerConfigViewModel(new DialogService()),
        });
        return win.ShowDialog() == true;
    }

    /// <summary>
    /// 软件激活窗（运行时从"设置→软件激活"打开；启动门禁那次由 App 直接 new，
    /// 因为那时还没有主窗可做 Owner）。授权逻辑/挑战值在 LicenseHost（真源 kaleidoscope）。
    /// </summary>
    public bool ShowLicenseActivation()
    {
        var win = Prep(new LicenseActivationWindow
        {
            DataContext = new CureLine.ViewModels.LicenseActivationViewModel("固化程控"),
        });
        return win.ShowDialog() == true;
    }

    // 日志悬浮窗单例（static：各窗 new DialogService() 装配，单例要跨实例共享）。
    // 关窗（含 Owner 主窗退出联动关闭）即清引用；下次 ShowLog 重建重订日志流。
    private static LogWindow? _logWindow;

    public void ShowLog(LogSystemSnapshot snapshot)
    {
        // 非模态单例：已开只换系统状态卡快照 + 置前激活（防连点堆窗）；
        // 初开时右下角定位（LogWindow.Present 内部处理）。
        if (_logWindow == null)
        {
            _logWindow = new LogWindow();
            _logWindow.Closed += (_, _) => _logWindow = null;
        }
        Prep(_logWindow);
        _logWindow.Present(snapshot);
        _logWindow.Activate();
    }

    // 报警复位窗单例（同日志窗：static 跨 DialogService 实例共享；关窗即清引用）。
    private static GrillAlarmResetWindow? _alarmWindow;

    public void ShowGrillAlarmReset(GrillAlarmResetCoordinator presenter)
    {
        // 非模态单例：已开只换 DataContext + 置前（正常热更路上 presenter 不变，
        // 实际是同一引用；防御性换绑成本为零）。右下角定位（Present 内部处理）。
        if (_alarmWindow == null)
        {
            _alarmWindow = new GrillAlarmResetWindow();
            _alarmWindow.Closed += (_, _) => _alarmWindow = null;
        }
        Prep(_alarmWindow);
        _alarmWindow.Present(presenter);
        _alarmWindow.Activate();
    }

    public void CloseGrillAlarmReset()
    {
        // 收窗（未开为 no-op）。窗关闭会经 Closed → presenter.NotifyWindowClosed
        // 记"用户已表态"——程序化收窗要绕过该表态（全解除后收窗不算用户 ✕）：
        // 走 SilentClose（见 GrillAlarmResetWindow）。
        _alarmWindow?.SilentClose();
    }

    public void ShowTraceReport(CureLine.Core.Data.SlotProductTraceStore store, Func<string?> askSavePath,
        System.Collections.Generic.IReadOnlyList<TraceLocationGroup>? locationGroups)
    {
        // 模态窗：报表是"看一眼就走"的功能（与报警确认那种常驻弹窗不同）。
        // VM 在这里 new（测试绕过此窗直接实例化 VM 用 Fake 桩，同其它窗口径）。
        var win = Prep(new TraceReportWindow());
        win.Present(new TraceReportViewModel(store, askSavePath, locationGroups));
    }

    public void Shutdown() => Application.Current?.Shutdown();

    /// <summary>
    /// 扫码拦截提示窗（V0.0.99）：模态——现场红线拦截必须让操作员停下来看清楚，
    /// 不能像状态条浮层那样一闪而过。
    /// </summary>
    public void ShowScanNotice(string title, string message, string detail)
    {
        ScanNoticeWindow? win = null;
        win = Prep(new ScanNoticeWindow());
        // VM 的关闭回调指向窗：按钮点【知道了】→ VM 命令 → 收窗 → ShowDialog 返回。
        win.Present(new ScanNoticeViewModel(title, message, detail, () => win?.Close()));
    }

    /// <summary>
    /// 库位绑定管理窗（V0.0.125，管理员+，模态）：装配 VM（确认框走本服务 Confirm，
    /// 解除待放回日志写本机操作日志）——窗只做展示与命令转发。
    /// </summary>
    public void ShowSlotBinding(SlotBindingSession session, SlotProductTraceStore trace)
    {
        var win = Prep(new SlotBindingWindow());
        win.Present(new SlotBindingViewModel(session, trace, Confirm,
            log: m => LocalLogService.Write(m)));
    }

    /// <summary>
    /// 放回产品的固化时长口径确认窗（V0.0.99）：模态，返回操作员的选择。
    /// </summary>
    public SlotReloadChoice AskSlotReloadBasis(SlotReloadPrompt prompt)
    {
        SlotReloadWindow? win = null;
        win = Prep(new SlotReloadWindow());
        var vm = new SlotReloadViewModel(prompt, () => win?.Close());
        win.Present(vm);
        return vm.Choice;
    }
}

/// <summary>
/// 过账服务的全局访问点（工单窗上传动作用）：MainViewModel 装配时赋值。
/// 静态桥接是无奈之举——工单窗 VM 在 DialogService 里 new，构造链拿不到
/// 主窗的 Poster 实例；与"对话框接口不下沉"同理，桥接点收在程序①内。
/// </summary>
public static class CuringMesPosterHolder
{
    public static CuringMesPoster? Default { get; set; }
}
