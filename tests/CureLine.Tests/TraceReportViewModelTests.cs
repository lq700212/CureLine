// =========================================================================
// TraceReportViewModelTests：固化追溯报表窗 VM（V0.0.97）
//
// 干什么：锁住报表窗的三条口径——
//   ① 查询后台查库 → 回填明细行与统计卡（统计卡与表格同一口径）；
//   ② 筛选条件生效（库位码/SN 模糊/结束原因/日期时间范围）与重置；
//   ③ 日期时间边界：KxDateTimePicker 分钟精度，结束端补 59 秒覆盖所选整分钟；
//   ④ 导出 CSV：导当前筛选下的**全部**记录（不分页），UTF-8 带 BOM，
//      首行表头 + 每件一行；起止时间写反时不导空文件。
// VM 无 WPF 依赖：UiInvoke 在测试环境（无 SynchronizationContext）同步执行，
// 查询走后台线程 → 用 WaitUntil 等回填完成。
// =========================================================================

using System.Diagnostics;
using System.Text;
using CureLine.Core.Data;
using CureLine.Core.Infrastructure;
using CureLine.Tests.Mocks;

namespace CureLine.Tests;

public class TraceReportViewModelTests : IDisposable
{
    private readonly string _tmp;

    public TraceReportViewModelTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "CureReport_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { }
    }

    /// <summary>建带 schema 的追溯库（临时文件）。</summary>
    private SlotProductTraceStore MakeStore()
    {
        var db = new SqliteHelper(Path.Combine(_tmp, "report.db3"));
        db.EnsureDatabase();
        var store = new SlotProductTraceStore(db);
        store.EnsureSchema();
        return store;
    }

    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new DateTimeOffset(DateTime.Today.AddHours(hour).AddMinutes(minute).AddSeconds(second));

    /// <summary>等异步回填完成（查询走后台线程）。</summary>
    private static void WaitUntil(Func<bool> condition, string what = "等待超时")
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < 5000)
            Thread.Sleep(10);
        Assert.True(condition(), what);
    }

    [Fact(DisplayName = "报表：查询回填明细行与统计卡（同一次查询口径）")]
    public void Query_FillsRowsAndStats()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(2, 1, "SN-2", At(8, 1));
        store.MarkLeft(1, 1, At(9, 0), 120 * 60, SlotTraceEndReason.Released);

        var vm = new CureStation.ViewModels.TraceReportViewModel(store);
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count > 0);

        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal("2", vm.TotalText);
        Assert.Equal("1", vm.FinishedText);
        Assert.Equal("1", vm.ActiveText);
        Assert.Equal("0", vm.AbnormalText);
        Assert.Equal("2", vm.SlotCountText);
        Assert.Contains("共 2 条", vm.PageText);
    }

    [Fact(DisplayName = "报表：库位格子分组点选/重置（分组与主页排布对应）")]
    public void Query_FilterByLocation_AndReset()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(2, 1, "SN-2", At(8, 1));

        // 分组构造：一台架一组、组内行优先（先层后站）——宿主按点表换算传入
        var groups = new List<CureStation.ViewModels.TraceLocationGroup>
        {
            new("1号固化架", 2, new[] { "A01", "B01", "A02", "B02" }),
            new("2号固化架", 1, new[] { "K01", "K02", "K03" }),
        };
        var vm = new CureStation.ViewModels.TraceReportViewModel(store, null, groups);
        Assert.Equal(2, vm.LocationGroups.Count);
        Assert.True(vm.ShowGroupHeaders);                        // 多架才显示组标题
        Assert.Equal(2, vm.LocationGroups[0].Columns);           // 列数=架内站数

        // 点格子选库位（命令参数=库位码，与 XAML 格子按钮同链路）
        vm.SelectLocationCommand.Execute("A01");
        Assert.Equal("A01", vm.LocationText);
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count > 0);
        Assert.Single(vm.Rows);
        Assert.Equal("A01", vm.Rows[0].LocationCode);

        // 【全部】行=清掉库位筛选（命令参数"全部"）→ 回到 2 条
        vm.SelectLocationCommand.Execute(
            CureStation.ViewModels.TraceReportViewModel.LocationAll);
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 2);
        // 再收窄回 A01（1 条），然后重置清空条件 → 回 2 条（等行数变化防"旧结果即时通过"）
        vm.SelectLocationCommand.Execute("A01");
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 1);
        vm.ResetFilters();
        WaitUntil(() => vm.Rows.Count == 2);
        Assert.Equal(CureStation.ViewModels.TraceReportViewModel.LocationAll, vm.LocationText);
        Assert.Equal("全部", vm.ReasonText);
    }

    [Fact(DisplayName = "报表：单架时不显示组标题（与主窗组标题条同口径）")]
    public void LocationGroups_SingleGroup_HidesHeader()
    {
        var store = MakeStore();
        var vm = new CureStation.ViewModels.TraceReportViewModel(store, null,
            new List<CureStation.ViewModels.TraceLocationGroup>
            {
                new("1号固化架", 10, Enumerable.Range(1, 30)
                    .Select(_ => "A01").ToList()),
            });
        Assert.Single(vm.LocationGroups);
        Assert.False(vm.ShowGroupHeaders);
    }

    [Fact(DisplayName = "报表：时间筛选按日期+时刻收窄（日期时间选择器口径）")]
    public void Query_FilterByDateAndTime()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-EARLY", At(8, 0));
        store.AddBound(1, 1, "SN-LATE", At(9, 0));

        var vm = new CureStation.ViewModels.TraceReportViewModel(store);
        vm.FromDateTime = DateTime.Today.AddHours(8).AddMinutes(30);
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 1);
        Assert.Equal("SN-LATE", vm.Rows[0].ProductSn);

        // 起始晚于结束 = 条件写反 → 不查询，状态栏直接给提示
        vm.ToDateTime = DateTime.Today.AddHours(8);
        vm.QueryAsync();
        WaitUntil(() => vm.StatusText.Contains("起始时间晚于结束时间"));
        Assert.Single(vm.Rows);   // 行保持上次结果（本次未查）
    }

    [Fact(DisplayName = "报表：日期时间边界覆盖所选整分钟（结束端补 59 秒）")]
    public void Query_DateTimeBoundary_CoversWholeMinute()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-AT-00", At(8, 30, 0));
        store.AddBound(2, 1, "SN-AT-59", At(8, 30, 59));
        store.AddBound(3, 1, "SN-NEXT-MIN", At(8, 31, 0));

        var vm = new CureStation.ViewModels.TraceReportViewModel(store);
        // ① 8:29~8:30：8:30:00 与 8:30:59 都要命中（结束端补 :59 才不漏后 59 秒）
        vm.FromDateTime = DateTime.Today.AddHours(8).AddMinutes(29);
        vm.ToDateTime = DateTime.Today.AddHours(8).AddMinutes(30);
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 2);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Contains(vm.Rows, r => r.ProductSn == "SN-AT-00");
        Assert.Contains(vm.Rows, r => r.ProductSn == "SN-AT-59");
        Assert.DoesNotContain(vm.Rows, r => r.ProductSn == "SN-NEXT-MIN");

        // ② 8:29~8:29：两条 8:30 记录都不该落进来（先收窄到 0 条，给下段一个真变化）
        vm.ToDateTime = DateTime.Today.AddHours(8).AddMinutes(29);
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 0);
        Assert.Empty(vm.Rows);

        // ③ 同一分钟作起止：不算写反（结束端已补 :59，From <= To），8:30 两条全回来
        vm.FromDateTime = DateTime.Today.AddHours(8).AddMinutes(30);
        vm.ToDateTime = DateTime.Today.AddHours(8).AddMinutes(30);
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 2);
        Assert.Equal(2, vm.Rows.Count);
        Assert.DoesNotContain("晚于", vm.StatusText);
    }

    [Fact(DisplayName = "报表：SN 模糊查询（任意片段/大小写）+ 通配符按字面量")]
    public void Query_SnFuzzy_AndWildcardLiteral()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-ALPHA-001", At(8, 0));
        store.AddBound(2, 1, "SN-BETA-002", At(8, 1));
        store.AddBound(3, 1, "SN-100%OK", At(8, 2));

        var vm = new CureStation.ViewModels.TraceReportViewModel(store);
        // 中缀 + 小写：命中 SN-ALPHA-001（SQLite LIKE 对 ASCII 不区分大小写）
        vm.SnText = "alpha";
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 1 && vm.Rows[0].ProductSn == "SN-ALPHA-001");

        // 后缀：尾部片段也能命中（等行内容真换成目标件，防旧结果即时通过）
        vm.SnText = "002";
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 1 && vm.Rows[0].ProductSn == "SN-BETA-002");

        // % 按字面量：只命中 SN-100%OK，不是把全表当通配符
        vm.SnText = "100%";
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 1 && vm.Rows[0].ProductSn == "SN-100%OK");
        Assert.Equal("1", vm.TotalText);

        // 只输入 % 时按字面量找含 % 的 SN（不能命中全表 3 条）
        vm.SnText = "%";
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 1 && vm.Rows[0].ProductSn == "SN-100%OK");
        Assert.Equal("1", vm.TotalText);
    }

    [Fact(DisplayName = "报表：重置清空日期时间与 SN（回到不限）")]
    public void ResetFilters_ClearsDateTimeAndSn()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(2, 1, "SN-2", At(9, 0));

        var vm = new CureStation.ViewModels.TraceReportViewModel(store);
        vm.FromDateTime = DateTime.Today.AddHours(8).AddMinutes(30);
        vm.ToDateTime = DateTime.Today.AddHours(9);
        vm.SnText = "SN-2";
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count == 1);
        Assert.Single(vm.Rows);

        vm.ResetFilters();
        Assert.Null(vm.FromDateTime);
        Assert.Null(vm.ToDateTime);
        Assert.Equal("", vm.SnText);
        WaitUntil(() => vm.Rows.Count == 2);
        Assert.Equal(2, vm.Rows.Count);
    }

    [Fact(DisplayName = "报表：结束原因下拉含全部选项 + 筛选生效")]
    public void Query_FilterByEndReason()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.MarkLeft(1, 1, At(9, 0), 30 * 60, SlotTraceEndReason.TakenOut);

        var vm = new CureStation.ViewModels.TraceReportViewModel(store);
        Assert.Equal("全部", vm.ReasonOptions[0]);
        Assert.Contains("中途取出", vm.ReasonOptions);

        vm.ReasonText = "中途取出";
        vm.QueryAsync();
        WaitUntil(() => vm.Rows.Count > 0);
        Assert.Single(vm.Rows);
        Assert.Equal(SlotTraceEndReason.TakenOut, vm.Rows[0].EndReason);
        Assert.Equal("30分", vm.Rows[0].CuredText);   // V0.0.117 实际固化展示文本
    }

    [Fact(DisplayName = "报表：导出 CSV 导当前筛选下的全部记录（含表头/中文不乱码）")]
    public void Export_WritesAllFilteredRowsWithHeader()
    {
        using var scope = new TestScope();
        scope.EnableSimulatedMode();   // V0.0.123：业务点 CheckFeature(4) 放行
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(1, 1, "SN-2", At(8, 1));
        store.AddBound(2, 1, "SN-3", At(8, 2));

        string path = Path.Combine(_tmp, "out.csv");
        var vm = new CureStation.ViewModels.TraceReportViewModel(store, () => path);
        vm.ExportCommand.Execute(null);
        WaitUntil(() => File.Exists(path) && new FileInfo(path).Length > 0);

        var lines = File.ReadAllLines(path, Encoding.UTF8);
        Assert.Contains("产品SN", lines[0]);
        Assert.Contains("结束原因", lines[0]);
        Assert.Contains("实际固化(秒)", lines[0]);   // V0.0.117 导出带秒级列
        Assert.Equal(4, lines.Length);           // 表头 + 3 件
        Assert.Contains(lines, l => l.Contains("SN-1"));
        Assert.Contains(lines, l => l.Contains("SN-3"));

        // UTF-8 BOM：Excel 打开中文不乱码
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
    }

    [Fact(DisplayName = "报表：导出也守时间顺序（起止写反不产生空文件）")]
    public void Export_ReversedRange_WritesNothing()
    {
        using var scope = new TestScope();
        scope.EnableSimulatedMode();   // V0.0.123：放行 CheckFeature(4)，锁真正的起止时间守门
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));

        string path = Path.Combine(_tmp, "reversed.csv");
        bool asked = false;
        var vm = new CureStation.ViewModels.TraceReportViewModel(store, () => { asked = true; return path; });
        vm.FromDateTime = DateTime.Today.AddHours(9);
        vm.ToDateTime = DateTime.Today.AddHours(8);
        vm.ExportCommand.Execute(null);

        Assert.False(asked);                        // 守门在弹保存框之前拦截
        Assert.False(File.Exists(path));
        Assert.Contains("起始时间晚于结束时间", vm.StatusText);
    }

    [Fact(DisplayName = "报表：页签互斥（明细/汇总）且汇总页 SN 筛选生效")]
    public void View_ShowDetailToggle_SwitchesMode()
    {
        var store = MakeStore();
        store.AddBound(1, 1, "SN-1", At(8, 0));
        store.AddBound(2, 1, "SN-2", At(8, 1));
        var vm = new CureStation.ViewModels.TraceReportViewModel(store);
        Assert.True(vm.ShowDetail);
        Assert.False(vm.ShowSummary);

        vm.ShowDetail = false;
        Assert.False(vm.ShowDetail);
        Assert.True(vm.ShowSummary);
        // 切页签自动重查汇总：先等全量 2 个库位加载完，再收窄（防两拍并发乱序）
        WaitUntil(() => vm.SummaryRows.Count == 2);

        // 汇总页签同样吃 SN 模糊条件：只显示含命中 SN 的库位
        vm.SnText = "SN-2";
        vm.QueryAsync();
        WaitUntil(() => vm.SummaryRows.Count == 1);
        Assert.Equal("B02", vm.SummaryRows[0].LocationCode);
        Assert.Contains("共 1 个库位", vm.StatusText);
    }
}
