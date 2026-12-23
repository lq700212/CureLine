// =========================================================================
// TestScope：静态全局快照/恢复 + 临时目录（一处改，全用例隔离生效）
//
// 为什么需要：Core 大量静态全局（MesConfig 6 URL+地址束、MesParamStore 16 字段、
// LanguageService、AppConfig.StationUse/StationIps、AppPaths.BaseDir），
// 用例改了不恢复就会污染下一个（全工程已串行，见 AssemblyInfo，
// 但执行顺序仍不保证，顺序一变就飘红——必须每个用例自清）。
//
// 用法：
//   using var scope = new TestScope();   // 构造时快照 + BaseDir 指临时目录
//   MesConfig.UrlApi0030 = mes.Url;      // 随便改
//   // Dispose 时自动恢复 + 删临时目录（MesLogger/LocalLogService 落盘全进临时目录，
//   // 不污染仓库；MesLogger 静态缓存也一并清空）。
// =========================================================================

using CureLine.Core.Infrastructure;
using CureLine.Core.Mes;
using CureStation.ViewModels;

namespace CureLine.Tests.Mocks;

public sealed class TestScope : IDisposable
{
    private readonly string[] _urls = new string[6];
    private readonly string[] _triggers = new string[6];
    private readonly string[,] _addrSets = new string[6, 5];
    private readonly int _dataLength;
    private readonly int[] _segOffsets;
    private readonly int _scanIntervalMs;
    private readonly Dictionary<string, string> _params = new();
    private readonly string _lang;
    private readonly string _baseDir;
    private readonly string[] _plcUse = new string[8];
    private readonly string?[] _plcIps = new string?[8];
    private readonly int[] _stationPorts = new int[8];
    private readonly string[] _stationNames = new string[8]; // V0.0.32 机台名静态
    private readonly PolicyTimeUnit _displayUnit;            // V0.0.56 显示单位静态（DurationUnit）
    private bool _disposed;

    /// <summary>本用例专属临时目录（ini/db/日志全放这里）。</summary>
    public string TempDir { get; }

    public TestScope()
    {
        // ---- 快照 ----
        _urls[0] = MesConfig.UrlApi0027; _urls[1] = MesConfig.UrlApi0028;
        _urls[2] = MesConfig.UrlApi0030; _urls[3] = MesConfig.UrlApi0031;
        _urls[4] = MesConfig.UrlApi0032; _urls[5] = MesConfig.UrlApi0033;
        _triggers[0] = MesConfig.TriggerApi0027; _triggers[1] = MesConfig.TriggerApi0028;
        _triggers[2] = MesConfig.TriggerApi0030; _triggers[3] = MesConfig.TriggerApi0031;
        _triggers[4] = MesConfig.TriggerApi0032; _triggers[5] = MesConfig.TriggerApi0033;
        for (int i = 0; i < 6; i++)
        {
            var s = MesConfig.ApiAddresses[i];
            _addrSets[i, 0] = s.StationData; _addrSets[i, 1] = s.MesMsg;
            _addrSets[i, 2] = s.MesData; _addrSets[i, 3] = s.MesStatus;
            _addrSets[i, 4] = s.MesComplete;
        }
        _dataLength = MesConfig.DataLength;
        _segOffsets = (int[])MesConfig.DataSegmentOffsets.Clone(); // V0.0.22 分段偏移静态
        _scanIntervalMs = AppConfig.ScanIntervalMs;                 // V0.0.22 扫描周期静态
        foreach (var (field, _) in MesParamStore.AllFields)
            _params[field] = MesParamStore.Get(field);
        _lang = LanguageService.CurrentLanguage;
        _baseDir = AppPaths.BaseDir;
        Array.Copy(AppConfig.StationUse, _plcUse, 8);
        Array.Copy(AppConfig.StationIps, _plcIps, 8);
        Array.Copy(AppConfig.StationPorts, _stationPorts, 8);
        Array.Copy(AppConfig.StationNames, _stationNames, 8);
        _displayUnit = DurationUnit.Current;   // V0.0.56 单位快照（DurationUnit.Current 静态）

        // ---- 隔离：落盘全部重定向到临时目录 ----
        TempDir = Path.Combine(Path.GetTempPath(),
            "PlcBridge_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        AppPaths.BaseDir = TempDir;
        // [Scanner] Enabled=0 统一预写（V0.0.81 出厂缺省翻转 Enabled=1 后的测试
        // 护栏）：测试域统一"无枪"边界——凡构造 MainViewModel 的用例不会真起
        // TCP 连接线程（现场 DTU/枪不在测试进程里）；要测"启用"的扫码用例自己
        // 显式写 Enabled=1 或直接 new ScannerOptions 对象。缺失该行=几十个 VM
        // 用例各自挂一条后台连接循环，测试又慢又脏。
        // ★先建目录：kernel32 对 ini 的写不自动建目录（AGENTS 已知坑"config/
        //   目录 kernel32 不会自动建"），不开这条目录预写就是静默失败。
        Directory.CreateDirectory(AppPaths.ConfigDir);
        IniFile.Write(AppPaths.ConfigIni, "Scanner", "Enabled", "0");
        DurationUnit.LoadFromIni();   // 静态单位重读 ini（临时目录无键回 Minutes——防上例残留）
        MesLogger.ClearForTests();
    }

    /// <summary>
    /// 显式启用演示模式（写临时 config.ini [setting] Simulate=1）。
    /// V0.0.123 起业务点调 LicenseHost.CheckFeature；测试域未激活的真实判定恒拒绝，
    /// 需要走业务点的用例用本方法放行（与生产演示模式同一短路口径，不引入测试后门）。
    /// 不默认开启：Simulate=1 会改变部分 VM 的自动连接/模拟按钮/HintText 断言。
    /// </summary>
    public void EnableSimulatedMode() =>
        IniFile.Write(AppPaths.ConfigIni, "setting", "Simulate", "1");

    /// <summary>临时 ini 全路径（文件名自取，缺省 c.ini）。</summary>
    public string IniPath(string name = "c.ini") => Path.Combine(TempDir, name);

    /// <summary>临时 db 全路径。</summary>
    public string DbPath(string name = "t.db3") => Path.Combine(TempDir, name);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // ---- 恢复（顺序无关，纯赋值无 IO，除了 BaseDir 切回）----
        MesConfig.UrlApi0027 = _urls[0]; MesConfig.UrlApi0028 = _urls[1];
        MesConfig.UrlApi0030 = _urls[2]; MesConfig.UrlApi0031 = _urls[3];
        MesConfig.UrlApi0032 = _urls[4]; MesConfig.UrlApi0033 = _urls[5];
        MesConfig.TriggerApi0027 = _triggers[0]; MesConfig.TriggerApi0028 = _triggers[1];
        MesConfig.TriggerApi0030 = _triggers[2]; MesConfig.TriggerApi0031 = _triggers[3];
        MesConfig.TriggerApi0032 = _triggers[4]; MesConfig.TriggerApi0033 = _triggers[5];
        for (int i = 0; i < 6; i++)
        {
            var s = MesConfig.ApiAddresses[i];
            s.StationData = _addrSets[i, 0]; s.MesMsg = _addrSets[i, 1];
            s.MesData = _addrSets[i, 2]; s.MesStatus = _addrSets[i, 3];
            s.MesComplete = _addrSets[i, 4];
        }
        MesConfig.DataLength = _dataLength;
        MesConfig.DataSegmentOffsets = (int[])_segOffsets.Clone();
        AppConfig.ScanIntervalMs = _scanIntervalMs;
        foreach (var kv in _params)
            MesParamStore.Set(kv.Key, kv.Value);
        MesParamStore.ClearExtra();   // V0.0.112 扩展字段（0033 专有）测试域清空
        LanguageService.CurrentLanguage = _lang;
        AppConfig.StationUse[0] = _plcUse[0]; AppConfig.StationUse[1] = _plcUse[1];
        AppConfig.StationUse[2] = _plcUse[2]; AppConfig.StationUse[3] = _plcUse[3];
        AppConfig.StationUse[4] = _plcUse[4]; AppConfig.StationUse[5] = _plcUse[5];
        AppConfig.StationUse[6] = _plcUse[6]; AppConfig.StationUse[7] = _plcUse[7];
        for (int i = 0; i < 8; i++)
            AppConfig.StationIps[i] = _plcIps[i]!;
        Array.Copy(_stationPorts, AppConfig.StationPorts, 8);
        Array.Copy(_stationNames, AppConfig.StationNames, 8);
        DurationUnit.RecallForTest(_displayUnit);   // V0.0.56 单位静态恢复（不写盘不广播）
        AppPaths.BaseDir = _baseDir;
        MesLogger.ClearForTests();
        try { Directory.Delete(TempDir, true); } catch { }
    }
}
