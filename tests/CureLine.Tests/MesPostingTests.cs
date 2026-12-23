// =========================================================================
// MesPostingTests：整线过账"配置驱动"链路测试（V0.0.112）
//
// 覆盖：预置生成/校验、配置往返、取值（固定/PLC/字符串/计时）、按接口组包
//   （0027 一参一条、0030 多码拼接、0033 NG 明细）、触发清 0、开关关闭零请求。
// 网络用本地 HttpListener 桩（与 MultiGatewayTests 同款）；机台用
//   SimulatedStationClient 预置寄存器；Engine.Tick 直接驱动（不起线程）。
// =========================================================================

using System.Net;
using System.Text;
using Newtonsoft.Json;
using CureLine.Core.Comms;
using CureLine.Core.Mes;
using CureLine.Core.Mes.Posting;
using CureLine.Tests.Mocks;

namespace CureLine.Tests;

public class MesPostingTests : IDisposable
{
    private readonly TestScope _scope = new();
    private readonly SimulatedStationClient _plc = new();
    private readonly HttpListener _mes;
    private readonly string _url;
    private readonly List<string> _bodies = new();
    private readonly object _gate = new();

    public MesPostingTests()
    {
        _scope.EnableSimulatedMode();   // V0.0.123：业务点 CheckFeature(3) 放行
        // 端口随机 + 重试（与 MultiGatewayTests 同款，防并行撞端口）
        var mes = new HttpListener();
        for (int attempt = 0; ; attempt++)
        {
            int port = 19500 + Random.Shared.Next(0, 400);
            _url = $"http://127.0.0.1:{port}/mes/";
            mes.Prefixes.Add(_url);
            try
            {
                mes.Start();
                break;
            }
            catch (HttpListenerException) when (attempt < 19)
            {
                try { mes.Close(); } catch { }
                mes = new HttpListener();
            }
        }
        _mes = mes;
        _ = Task.Run(ServeMes);

        _plc.Connect("127.0.0.1", 6060);

        // 6 个接口 URL 全指向同一桩（引擎按 Api 取 URL，桩只记账不应答区分）
        MesConfig.UrlApi0027 = _url;
        MesConfig.UrlApi0028 = _url;
        MesConfig.UrlApi0030 = _url;
        MesConfig.UrlApi0031 = _url;
        MesConfig.UrlApi0032 = _url;
        MesConfig.UrlApi0033 = _url;
    }

    private async Task ServeMes()
    {
        while (_mes.IsListening)
        {
            try
            {
                var ctx = await _mes.GetContextAsync();
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                string body = await reader.ReadToEndAsync();
                lock (_gate)
                    _bodies.Add(body);
                byte[] resp = Encoding.UTF8.GetBytes(
                    "{\"STATUS\":\"1\",\"MSG\":\"ok\",\"DATA\":null}");
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(resp, 0, resp.Length);
                ctx.Response.Close();
            }
            catch
            {
                break;
            }
        }
    }

    /// <summary>等桩收到至少 n 个请求体（超时返回已收到的全部，便于断言失败时看现场）。</summary>
    private async Task<List<string>> WaitBodiesAsync(int n)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            lock (_gate)
                if (_bodies.Count >= n)
                    return _bodies.ToList();
            await Task.Delay(20);
        }
        lock (_gate)
            return _bodies.ToList();
    }

    public void Dispose()
    {
        try { _mes.Stop(); } catch { }
        _plc.Dispose();
        _scope.Dispose();
    }

    // ================= 配置模型 =================

    [Fact(DisplayName = "预置映射表：首次加载生成文件且校验通过（6 条网线 13 个工站）")]
    public void Preset_Creates_File_And_Validates()
    {
        string path = Path.Combine(_scope.TempDir, "mes_posting.json");
        MesPostingProfile p = MesPostingProfileStore.Load(path, out List<string> issues);

        Assert.True(File.Exists(path));
        Assert.Equal(12, p.Tasks.Count);         // 4 装配线体 8 站 + 2 固化架 4 站
        Assert.False(p.Enabled);                 // 出厂不自动发（现场确认后开）
        Assert.Empty(issues);                    // 预置自身必须干净
        Assert.Contains(p.Tasks, t => t.Id == "A-OP10");
        Assert.Contains(p.Tasks, t => t.Id == "ASM-OP40");
    }

    [Fact(DisplayName = "预置：6 条网线 = 4 条装配线体 + 2 套固化架")]
    public void Preset_Six_Lines()
    {
        MesPostingProfile p = MesPostingPreset.BuildProjectPreset();
        var lines = p.Tasks.Select(t => t.LineName).Distinct().ToList();

        Assert.Equal(6, lines.Count);
        Assert.Contains("Offline-A", lines);
        Assert.Contains("Offline-B", lines);
        Assert.Contains("Offline-C", lines);
        Assert.Contains("Assembly line", lines);
        Assert.Contains("固化架(A线)", lines);
        Assert.Contains("固化架(C线)", lines);

        // 固化架两条线 4 个工站全部归程序①（只展示），装配线体归本程序执行
        Assert.Equal(4, p.Tasks.Count(t => !PostingOwner.IsThisApp(t.Owner)));
        Assert.All(p.Tasks.Where(t => t.LineName!.StartsWith("固化架")),
            t => Assert.False(PostingOwner.IsThisApp(t.Owner)));
    }

    [Fact(DisplayName = "引擎：固化架任务（CureStation）本程序不执行、不清触发字")]
    public void Engine_Skips_CureStation_Tasks()
    {
        _plc.PresetWord("R700", 1);
        var p = new MesPostingProfile { Enabled = true };
        p.Tasks.Add(new MesPostingTask
        {
            Id = "RA-OP30", StationIndex = 0, Switch = "R700",
            Owner = PostingOwner.CureStation,
            Items =
            {
                new MesPostingItem
                {
                    Api = "API0027", PraCode = "X",
                    Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "1" },
                },
            },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => _plc);
        engine.Tick();

        Assert.Empty(_bodies);
        Assert.Equal(1, _plc.PeekWord("R700"));   // 不归本程序 → 不处理触发
    }

    [Fact(DisplayName = "映射表往返：Save→Load 保留时机/来源/拼接配置")]
    public void Profile_RoundTrip()
    {
        var p = new MesPostingProfile
        {
            Enabled = true,
            Defaults = new MesPostingDefaults { Plant = "3100", CodeSeparator = ";" },
        };
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 2, Switch = "R100", SwitchStop = "R101",
            Items =
            {
                new MesPostingItem
                {
                    Key = "码", Api = "API0030", When = PostingWhen.Always, Field = "BC_NO",
                    Value = new PostingValueSpec { Source = PostingValueSource.PlcString, Address = "R200", Length = 40 },
                },
                new MesPostingItem
                {
                    Key = "时长", Api = "API0027", When = PostingWhen.OnSwitchStop, PraCode = "UV_T",
                    Value = new PostingValueSpec { Source = PostingValueSource.Timer, Unit = "Second" },
                },
            },
        });
        p.Normalize();

        string path = Path.Combine(_scope.TempDir, "rt.json");
        Assert.True(MesPostingProfileStore.Save(p, path));
        MesPostingProfile? back = MesPostingProfileStore.TryLoad(path);

        Assert.NotNull(back);
        MesPostingTask t = back!.Tasks.Single();
        Assert.Equal("R100", t.Switch);
        Assert.Equal(PostingWhen.Always, t.Items[0].When);
        Assert.Equal(PostingValueSource.PlcString, t.Items[0].Value.Source);
        Assert.Equal(PostingValueSource.Timer, t.Items[1].Value.Source);
        Assert.Equal("3100", back.Defaults.Plant);
    }

    [Fact(DisplayName = "校验器：重复Id/越界槽/缺PraCode/缺地址 全部报出")]
    public void Validator_Catches_Bad_Task()
    {
        var p = new MesPostingProfile();
        p.Tasks.Add(new MesPostingTask
        {
            Id = "DUP", StationIndex = 9, Switch = "R1",
            Items = { new MesPostingItem { Api = "API0027", Value = new PostingValueSpec() } },
        });
        p.Tasks.Add(new MesPostingTask
        {
            Id = "DUP", StationIndex = 0, Switch = "R1",
            Items = { new MesPostingItem { Api = "API0030", Field = "BC_NO", Value = new PostingValueSpec { Source = PostingValueSource.PlcInt } } },
        });

        List<string> issues = MesPostingProfileValidator.Validate(p);

        Assert.Contains(issues, s => s.Contains("Id 重复"));
        Assert.Contains(issues, s => s.Contains("StationIndex"));
        Assert.Contains(issues, s => s.Contains("PraCode"));
        Assert.Contains(issues, s => s.Contains("Address"));
        Assert.Contains(issues, s => s.Contains("触发字冲突"));
    }

    [Fact(DisplayName = "配置损坏：备份 .bad 并回预置，不抛")]
    public void Store_CorruptFile_SelfHeals()
    {
        string path = Path.Combine(_scope.TempDir, "bad.json");
        File.WriteAllText(path, "{not a valid json", Encoding.UTF8);

        MesPostingProfile p = MesPostingProfileStore.Load(path, out _);

        Assert.Equal(12, p.Tasks.Count);
        Assert.True(File.Exists(path + ".bad"));
    }

    // ================= 引擎：取值与组包 =================

    [Fact(DisplayName = "引擎：0027 一参一条（缩放/小数位）且触发字清0")]
    public async Task Engine_0027_MultiItems_Scale()
    {
        _plc.PresetWord("R200", 1234);      // ×0.1 → 123.4
        _plc.PresetWord("R100", 1);

        var p = new MesPostingProfile { Enabled = true };
        p.Defaults.Plant = "3100";
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 0, Switch = "R100",
            Items =
            {
                new MesPostingItem
                {
                    Api = "API0027", PraCode = "PR1",
                    Value = new PostingValueSpec { Source = PostingValueSource.PlcInt, Address = "R200", Scale = 0.1, Digits = 1 },
                },
                new MesPostingItem
                {
                    Api = "API0027", PraCode = "PR2",
                    Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "OK" },
                },
            },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => _plc);
        engine.Tick();

        List<string> bodies = await WaitBodiesAsync(1);
        Assert.Single(bodies);
        Assert.Contains("PR1", bodies[0]);
        Assert.Contains("123.4", bodies[0]);
        Assert.Contains("PR2", bodies[0]);
        Assert.Contains("3100", bodies[0]);
        Assert.Equal(0, _plc.PeekWord("R100"));   // 触发已清
    }

    [Fact(DisplayName = "引擎：0030 多码按分隔符拼接 + 进/出站动作")]
    public async Task Engine_0030_Joins_Barcodes()
    {
        _plc.PresetString("R201", "BLACK");
        _plc.PresetString("R202", "LH");
        _plc.PresetString("R203", "RH");
        _plc.PresetWord("R100", 1);

        var p = new MesPostingProfile { Enabled = true };
        p.Defaults.Plant = "3100";
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 0, Switch = "R100",
            Items =
            {
                new MesPostingItem { Api = "API0030", When = PostingWhen.Always, Field = "BC_NO", Value = new PostingValueSpec { Source = PostingValueSource.PlcString, Address = "R201", Length = 10 } },
                new MesPostingItem { Api = "API0030", When = PostingWhen.Always, Field = "BC_NO", Value = new PostingValueSpec { Source = PostingValueSource.PlcString, Address = "R202", Length = 10 } },
                new MesPostingItem { Api = "API0030", When = PostingWhen.Always, Field = "BC_NO", Value = new PostingValueSpec { Source = PostingValueSource.PlcString, Address = "R203", Length = 10 } },
                new MesPostingItem { Api = "API0030", When = PostingWhen.OnSwitch, Field = "ACTION", Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "I" } },
            },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => _plc);
        engine.Tick();

        List<string> bodies = await WaitBodiesAsync(1);
        Assert.Single(bodies);
        var obj = JsonConvert.DeserializeObject<MesModels.Api0030Request>(bodies[0]);
        Assert.Equal("BLACK;LH;RH", obj!.BC_NO);
        Assert.Equal("I", obj.ACTION);
        Assert.Equal("3100", obj.PLANT);
    }

    [Fact(DisplayName = "引擎：CHECK_RESULT=1 追加 0033 且含 PLANT/SCR_MIN")]
    public async Task Engine_Ng_Posts_0033()
    {
        _plc.PresetWord("R210", 1);   // 判定 NG
        _plc.PresetWord("R100", 1);

        var p = new MesPostingProfile { Enabled = true };
        p.Defaults.Plant = "3100";
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 0, Switch = "R100",
            Items =
            {
                new MesPostingItem { Api = "API0030", Field = "CHECK_RESULT", Value = new PostingValueSpec { Source = PostingValueSource.PlcInt, Address = "R210" } },
                new MesPostingItem { Api = "API0033", When = PostingWhen.OnNg, Field = "ERR_NO", Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "GREASE" } },
                new MesPostingItem { Api = "API0033", When = PostingWhen.OnNg, Field = "SCR_MIN", Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "0" } },
            },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => _plc);
        engine.Tick();

        List<string> bodies = await WaitBodiesAsync(2);
        Assert.True(bodies.Count >= 2, string.Join(" | ", bodies));
        string ng = bodies.First(b => b.Contains("GREASE"));
        var list = JsonConvert.DeserializeObject<List<MesModels.Api0033Request>>(ng);
        Assert.Single(list!);
        Assert.Equal("0", list![0].SCR_MIN);
        Assert.Equal("3100", list[0].PLANT);
        Assert.Equal("1", list[0].CHK_STATUS);
    }

    [Fact(DisplayName = "引擎：NgSuppressBoard=true 时 NG 只发 0033 不发 0030")]
    public async Task Engine_Ng_SuppressBoard_Only_0033()
    {
        _plc.PresetWord("R210", 1);
        _plc.PresetWord("R100", 1);

        var p = new MesPostingProfile { Enabled = true };
        p.Defaults.Plant = "3100";
        p.Defaults.NgSuppressBoard = true;
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 0, Switch = "R100",
            Items =
            {
                new MesPostingItem { Api = "API0030", Field = "BC_NO", Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "B1" } },
                new MesPostingItem { Api = "API0030", Field = "CHECK_RESULT", Value = new PostingValueSpec { Source = PostingValueSource.PlcInt, Address = "R210" } },
                new MesPostingItem { Api = "API0033", When = PostingWhen.OnNg, Field = "ERR_NO", Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "GREASE" } },
            },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => _plc);
        engine.Tick();

        List<string> bodies = await WaitBodiesAsync(1);
        await Task.Delay(200);   // 给误发 0030 留时间
        bodies = await WaitBodiesAsync(1);
        Assert.Single(bodies);
        Assert.Contains("GREASE", bodies[0]);
        Assert.DoesNotContain("ACTION", bodies[0]);   // 0033 报文里没有 0030 的 ACTION
    }

    [Fact(DisplayName = "引擎：计时在开始边沿起表、结束边沿结算")]
    public async Task Engine_Timer_OnStop()
    {
        _plc.PresetWord("R300", 1);

        var p = new MesPostingProfile { Enabled = true };
        p.Defaults.Plant = "3100";
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 0, Switch = "R300", SwitchStop = "R301",
            Items =
            {
                new MesPostingItem
                {
                    Api = "API0027", When = PostingWhen.OnSwitchStop, PraCode = "CURE_T",
                    Value = new PostingValueSpec { Source = PostingValueSource.Timer, Unit = "Second" },
                },
            },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => _plc);
        engine.Tick();                              // 起表（本时机无项 → 不发）
        await Task.Delay(1100);                     // 计约 1 秒

        _plc.PresetWord("R301", 1);
        engine.Tick();                              // 结束 → 发 0027

        List<string> bodies = await WaitBodiesAsync(1);
        Assert.Single(bodies);
        var list = JsonConvert.DeserializeObject<List<MesModels.Api0027Request>>(bodies[0]);
        Assert.Equal("CURE_T", list![0].PRA_CODE);
        Assert.True(int.TryParse(list[0].PRA_Value, out int sec) && sec >= 1,
            $"PRA_Value 应为已计秒数，实际 {list[0].PRA_Value}");
    }

    [Fact(DisplayName = "引擎：Enabled=false 不发请求也不清触发字")]
    public void Engine_Disabled_No_Request()
    {
        _plc.PresetWord("R100", 1);
        var p = new MesPostingProfile { Enabled = false };
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 0, Switch = "R100",
            Items = { new MesPostingItem { Api = "API0027", PraCode = "X", Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "1" } } },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => _plc);
        engine.Tick();

        Assert.Empty(_bodies);
        Assert.Equal(1, _plc.PeekWord("R100"));   // 关闭时不处理触发
    }

    [Fact(DisplayName = "引擎：机台未连接静默跳过（不抛）")]
    public void Engine_Station_Not_Connected_Skips()
    {
        var p = new MesPostingProfile { Enabled = true };
        p.Tasks.Add(new MesPostingTask
        {
            Id = "T1", StationIndex = 5, Switch = "R100",
            Items = { new MesPostingItem { Api = "API0027", PraCode = "X", Value = new PostingValueSpec { Source = PostingValueSource.Fixed, Value = "1" } } },
        });
        p.Normalize();

        using var engine = new MesPostingEngine(p, _ => null);
        engine.Tick();   // 不抛即通过
        Assert.Empty(_bodies);
    }

    // ================= 报文与参数记忆 =================

    [Fact(DisplayName = "API0033 补 6 字段：序列化含 SCR_MIN/PLANT 等")]
    public void Api0033_New_Fields_Serialize()
    {
        var r = new MesModels.Api0033Request
        {
            BOARD_SN = "SN1", SCR_MIN = "1", EMP_NO = "E1", SHIFT = "D",
            MEMO = "m", OTHER_INFO = "o", PLANT = "3100",
        };
        string json = JsonConvert.SerializeObject(r);

        Assert.Contains("SCR_MIN", json);
        Assert.Contains("EMP_NO", json);
        Assert.Contains("SHIFT", json);
        Assert.Contains("MEMO", json);
        Assert.Contains("OTHER_INFO", json);
        Assert.Contains("PLANT", json);
    }

    [Fact(DisplayName = "扩展参数记忆：0033 专有字段落盘往返")]
    public void ParamStore_Extra_RoundTrip()
    {
        string path = Path.Combine(_scope.TempDir, "params.json");
        MesParamStore.SetExtra("SHIFT", "D");
        MesParamStore.SetExtra("MEMO", "备注1");
        MesParamStore.SaveParams(path);
        MesParamStore.ClearExtra();

        MesParamStore.LoadParams(path);

        Assert.Equal("D", MesParamStore.GetExtra("SHIFT"));
        Assert.Equal("备注1", MesParamStore.GetExtra("MEMO"));
        MesParamStore.ClearExtra();
    }
}
