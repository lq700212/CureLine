// =========================================================================
// MesPostingEngine：整线过账执行引擎（配置驱动的"组包上报"）
//
// 干什么：后台线程按 CycleMs 轮询 profile 里每个任务的触发字；命中后按任务
//   配置的 Item 逐项取值、按接口自动组包、POST 到 MES、记日志与观测事件。
//   线体/工站/参数项全部来自 MesPostingProfile（config\mes_posting.json），
//   本类不含任何项目专用常量——换项目只改配置。
//
// 组包规则（对齐 MES 6 接口契约，见 docs/整线过账_MES数据项与接口映射）：
//   ① API0027 / 0028：外层数组，**每个 Item 一条**（"一参一条"）；
//   ② API0030 / 0031 / 0032：对象，Item 的 Field 落到同名字段；
//   ③ API0033：外层数组 1 条，Item 的 Field 落到同名字段（一个产品一次不良记录）；
//   ④ 同字段多个 Item（如三个 DMC 都填 BC_NO）按 Defaults.CodeSeparator 拼接；
//   ⑤ 0027 的收集时间、0030 的进出时间由引擎按 Now 填（Item 不必配）。
//
// 触发语义：
//   Switch 命中(1) → 清 0 → 起计时 → 执行 When=OnSwitch/Always 的项；
//   SwitchStop 命中(1) → 清 0 → 执行 When=OnSwitchStop/Always 的项 → 结算计时；
//   CHECK_RESULT 值为 "1" 时，额外执行 When=OnNg 的项（0033 不良明细）。
//
// 线程与容错（铁律 2）：
//   HTTP 全在本引擎后台线程；任何异常只记日志不杀线程；机台未连接时静默跳过
//   （日志只记"连上/触发/成功/失败"边沿，不刷屏）。
// =========================================================================

using Newtonsoft.Json;
using CureLine.Core.Comms;
using CureLine.Core.Infrastructure;
using CureLine.Core.Security;

namespace CureLine.Core.Mes.Posting;

/// <summary>一次接口上报的观测结果（UI 统计/卡片用）。StationIndex=机台槽位。</summary>
public sealed record PostingResult(string TaskId, int StationIndex, string Api, bool Ok, string Message);

public sealed class MesPostingEngine : IDisposable
{
    // 非 volatile 字段 + Volatile.Read/Write（CS0420：volatile 字段不能取 ref 传给 Volatile）。
    private MesPostingProfile _profile;
    private readonly Func<int, IStationClient?> _stationProvider;
    private readonly Action<string> _log;

    private Thread? _thread;
    private volatile bool _running;
    private bool _disposed;

    /// <summary>上位机计时表：键=(任务Id, 项Key)，值=起表时刻（OnSwitch 边沿）。</summary>
    private readonly Dictionary<(string TaskId, string ItemKey), DateTime> _timers = new();

    private readonly object _timerLock = new();

    /// <summary>接口上报完成（后台线程触发，UI 订阅方必须封送）。</summary>
    public event Action<PostingResult>? ApiDone;

    /// <summary>任务触发命中（观测：读触发字=1 并清 0 时发，执行前）。</summary>
    public event Action<string, int, string>? TaskTriggered;

    /// <summary>任务级文本日志（后台线程触发；现场排障看这个 + MESLOG）。</summary>
    public event Action<string>? PostingLog;

    public MesPostingEngine(MesPostingProfile profile,
        Func<int, IStationClient?> stationProvider, Action<string>? log = null)
    {
        _profile = profile;
        _stationProvider = stationProvider;
        _log = log ?? (_ => { });
    }

    /// <summary>热更新映射表（配置保存后调）：引用原子换，进行中的一拍用旧配置发完（无害）。</summary>
    public void UpdateProfile(MesPostingProfile profile) => Volatile.Write(ref _profile, profile);

    public void Start()
    {
        if (_running)
            return;
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "MesPosting" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
    }

    private void Loop()
    {
        while (_running)
        {
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                // 单拍异常不杀线程（与网关同款：后台线程无声死掉比报错更糟）。
                WriteLog("过账引擎本轮异常: " + ex.Message);
            }
            int ms = Volatile.Read(ref _profile)?.CycleMs ?? 200;
            Thread.Sleep(Math.Clamp(ms, 50, 5000));
        }
    }

    /// <summary>
    /// 一轮轮询（internal 供测试直接驱动，不依赖线程/时钟）。
    /// 按任务顺序检查触发字；同一拍内多个任务命中按顺序执行。
    /// </summary>
    internal void Tick()
    {
        var p = Volatile.Read(ref _profile);
        if (p is null || !p.Enabled)
            return;

        foreach (MesPostingTask task in p.Tasks)
        {
            if (!task.IsRunnable)
                continue;
            // 归属过滤（V0.0.115）：固化架任务只做展示，由程序①执行；本程序不碰。
            if (!PostingOwner.IsThisApp(task.Owner))
                continue;
            IStationClient? client = _stationProvider(task.StationIndex);
            if (client is null || !client.IsConnected)
                continue;

            if (!string.IsNullOrWhiteSpace(task.Switch))
            {
                var (ok, v) = client.ReadInt16(task.Switch);
                if (ok && v == 1)
                {
                    client.WriteInt16(task.Switch, 0);   // 清触发（一次边沿只处理一次）
                    TaskTriggered?.Invoke(task.Id, task.StationIndex, PostingWhen.OnSwitch);
                    BeginTimers(task);
                    Execute(task, client, p, PostingWhen.OnSwitch);
                }
            }

            if (!string.IsNullOrWhiteSpace(task.SwitchStop))
            {
                var (ok, v) = client.ReadInt16(task.SwitchStop);
                if (ok && v == 1)
                {
                    client.WriteInt16(task.SwitchStop, 0);
                    TaskTriggered?.Invoke(task.Id, task.StationIndex, PostingWhen.OnSwitchStop);
                    Execute(task, client, p, PostingWhen.OnSwitchStop);
                    EndTimers(task);
                }
            }
        }
    }

    // ======================= 执行一个时机 =======================

    private void Execute(MesPostingTask task, IStationClient client, MesPostingProfile profile, string when)
    {
        // 1. 取本时机适用的项（Always 全带；OnNg 不在此轮，NG 时单独追加）
        var items = task.Items
            .Where(i => i.When != PostingWhen.OnNg && PostingWhen.Applies(i.When, when))
            .ToList();
        if (items.Count == 0)
            return;

        // 2. 逐项取值（取不到的项记日志跳过，不影响同批其它项）
        var resolved = new List<(MesPostingItem Item, string Text)>();
        foreach (var item in items)
        {
            if (TryResolve(item.Value, task, profile, client, item.Key, out string text, out string why))
                resolved.Add((item, text));
            else
                WriteLog($"{task.Id}/{item.Key} 取值失败：{why}");
        }
        if (resolved.Count == 0)
            return;

        // 3. 先算 NG 判定（CHECK_RESULT=1），再按接口组包发送。
        //    "NG 时是否还报进出站"由 Defaults.NgSuppressBoard 决定：缺省 false=
        //    照报（板进出要记账，CHECK_RESULT=1 表达 NG）；true=严格按需求文档
        //    "NG 只走 0033"口径（现场可改，别写死）。
        bool isNg = resolved.Any(r =>
            string.Equals(r.Item.Field, "CHECK_RESULT", StringComparison.OrdinalIgnoreCase) &&
            r.Text.Trim() == "1");
        bool suppressBoard = isNg && profile.Defaults.NgSuppressBoard;

        SendByApi(task, resolved.Where(r => r.Item.Api is "API0027" or "API0028").ToList(), profile);
        if (suppressBoard)
            WriteLog($"{task.Id} 判定 NG，按配置抑制进出站报文（只发 0033 不良明细）");
        else
            SendByApi(task, resolved.Where(r => r.Item.Api is "API0030" or "API0031" or "API0032").ToList(),
                profile);

        // 4. NG 明细（0033）
        if (isNg)
            ExecuteNg(task, client, profile);
    }

    /// <summary>NG 明细（0033）：只在判定为 NG 时执行；取值失败不阻塞主链。</summary>
    private void ExecuteNg(MesPostingTask task, IStationClient client, MesPostingProfile profile)
    {
        var items = task.Items.Where(i => i.When == PostingWhen.OnNg).ToList();
        if (items.Count == 0)
            return;

        var resolved = new List<(MesPostingItem Item, string Text)>();
        foreach (var item in items)
        {
            if (TryResolve(item.Value, task, profile, client, item.Key, out string text, out string why))
                resolved.Add((item, text));
            else
                WriteLog($"{task.Id}/{item.Key}(NG) 取值失败：{why}");
        }
        if (resolved.Count > 0)
            SendByApi(task, resolved, profile);   // 结果事件由 Post 统一发（别重复计数）
    }

    // ======================= 组包 =======================

    private void SendByApi(MesPostingTask task,
        List<(MesPostingItem Item, string Text)> bag, MesPostingProfile profile)
    {
        if (bag.Count == 0)
            return;

        string api = bag[0].Item.Api;
        string url = MesConfig.GetUrl(api);
        if (string.IsNullOrWhiteSpace(url))
        {
            WriteLog($"{task.Id} {api} 跳过：URL 未配置");
            return;
        }

        string json;
        try
        {
            json = api switch
            {
                "API0027" => Build0027(task, profile, bag),
                "API0028" => Build0028(task, profile, bag),
                "API0030" => Build0030(task, profile, bag),
                "API0031" => Build0031(task, profile, bag),
                "API0032" => Build0032(task, profile, bag),
                "API0033" => Build0033(task, profile, bag),
                _ => "",
            };
        }
        catch (Exception ex)
        {
            WriteLog($"{task.Id} {api} 组包异常：{ex.Message}");
            return;
        }
        if (string.IsNullOrEmpty(json))
            return;

        Post(task.Id, task.StationIndex, api, url, json);
    }

    private string Build0027(MesPostingTask task, MesPostingProfile p,
        List<(MesPostingItem Item, string Text)> bag)
    {
        var list = bag.Select(b => new MesModels.Api0027Request
        {
            RC_NO = Shared("RC_NO", task, p),
            PT_NO = Shared("PT_NO", task, p),
            MAC_NO = Shared("MAC_NO", task, p),
            MAC_LOC_NO = Shared("MAC_LOC_NO", task, p),
            PRA_CODE = b.Item.PraCode,
            PRA_Value = b.Text,
            Collect_Datetime = NowText(p),
            PLANT = Shared("PLANT", task, p),
        }).ToList();
        return JsonConvert.SerializeObject(list);
    }

    private string Build0028(MesPostingTask task, MesPostingProfile p,
        List<(MesPostingItem Item, string Text)> bag)
    {
        var list = bag.Select(b => new MesModels.Api0028Request
        {
            RC_NO = Shared("RC_NO", task, p),
            PT_NO = Shared("PT_NO", task, p),
            MAC_NO = Shared("MAC_NO", task, p),
            MAC_LOC_NO = Shared("MAC_LOC_NO", task, p),
            PRA_CODE = b.Item.PraCode,
            PRA_Value = b.Text,
            PLANT = Shared("PLANT", task, p),
        }).ToList();
        return JsonConvert.SerializeObject(list);
    }

    private string Build0030(MesPostingTask task, MesPostingProfile p,
        List<(MesPostingItem Item, string Text)> bag)
    {
        var r = new MesModels.Api0030Request
        {
            RC_NO = Shared("RC_NO", task, p),
            PT_NO = Shared("PT_NO", task, p),
            MAC_NO = Shared("MAC_NO", task, p),
            MAC_LOC_NO = Shared("MAC_LOC_NO", task, p),
            PLANT = Shared("PLANT", task, p),
            IN_DATETIME = NowText(p),
            ACTION = "I",
            CHECK_RESULT = "0",
        };
        string sep = p.Defaults.CodeSeparator;
        foreach (var (item, text) in bag)
        {
            switch (item.Field.ToUpperInvariant())
            {
                case "BC_NO": r.BC_NO = Append(r.BC_NO, text, sep); break;
                case "ACTION": r.ACTION = text; break;
                case "CHECK_RESULT": r.CHECK_RESULT = text; break;
                case "SP_MEMO": r.SP_MEMO = text; break;
                case "TL_EL_NO": r.TL_EL_NO = text; break;
                case "IN_DATETIME": r.IN_DATETIME = text; break;
                case "RC_NO": r.RC_NO = text; break;
                case "PT_NO": r.PT_NO = text; break;
                case "MAC_NO": r.MAC_NO = text; break;
                case "MAC_LOC_NO": r.MAC_LOC_NO = text; break;
                case "PLANT": r.PLANT = text; break;
            }
        }
        return JsonConvert.SerializeObject(r);
    }

    private string Build0031(MesPostingTask task, MesPostingProfile p,
        List<(MesPostingItem Item, string Text)> bag)
    {
        var r = new MesModels.Api0031Request
        {
            RC_NO = Shared("RC_NO", task, p),
            PT_NO = Shared("PT_NO", task, p),
            MAC_NO = Shared("MAC_NO", task, p),
            MAC_LOC_NO = Shared("MAC_LOC_NO", task, p),
            EMP_NO = Shared("EMP_NO", task, p),
            PLANT = Shared("PLANT", task, p),
        };
        string sep = p.Defaults.CodeSeparator;
        foreach (var (item, text) in bag)
        {
            switch (item.Field.ToUpperInvariant())
            {
                case "BC_NO": r.BC_NO = Append(r.BC_NO, text, sep); break;
                case "BO_NUMBER": r.BO_NUMBER = text; break;
                case "EMP_NO": r.EMP_NO = text; break;
                case "RC_NO": r.RC_NO = text; break;
                case "PT_NO": r.PT_NO = text; break;
                case "MAC_NO": r.MAC_NO = text; break;
                case "MAC_LOC_NO": r.MAC_LOC_NO = text; break;
                case "PLANT": r.PLANT = text; break;
            }
        }
        return JsonConvert.SerializeObject(r);
    }

    private string Build0032(MesPostingTask task, MesPostingProfile p,
        List<(MesPostingItem Item, string Text)> bag)
    {
        var r = new MesModels.Api0032Request
        {
            RC_NO = Shared("RC_NO", task, p),
            PT_NO = Shared("PT_NO", task, p),
            MAC_NO = Shared("MAC_NO", task, p),
            MAC_LOC_NO = Shared("MAC_LOC_NO", task, p),
            EMP_NO = Shared("EMP_NO", task, p),
            PLANT = Shared("PLANT", task, p),
            IN_DATETIME = NowText(p),
        };
        string sep = p.Defaults.CodeSeparator;
        foreach (var (item, text) in bag)
        {
            switch (item.Field.ToUpperInvariant())
            {
                case "BC_NO": r.BC_NO = Append(r.BC_NO, text, sep); break;
                case "EMP_NO": r.EMP_NO = text; break;
                case "IN_DATETIME": r.IN_DATETIME = text; break;
                case "RC_NO": r.RC_NO = text; break;
                case "PT_NO": r.PT_NO = text; break;
                case "MAC_NO": r.MAC_NO = text; break;
                case "MAC_LOC_NO": r.MAC_LOC_NO = text; break;
                case "PLANT": r.PLANT = text; break;
            }
        }
        return JsonConvert.SerializeObject(r);
    }

    /// <summary>
    /// 0033 不良明细：一次触发只组 1 条（一个产品一次不良）。
    /// CHK_STATUS 缺省 1=机台 NG；时间由引擎补（Item 没配才用）。
    /// </summary>
    private string Build0033(MesPostingTask task, MesPostingProfile p,
        List<(MesPostingItem Item, string Text)> bag)
    {
        var r = new MesModels.Api0033Request
        {
            RC_NO = Shared("RC_NO", task, p),
            PT_NO = Shared("PT_NO", task, p),
            LINE_NO = string.IsNullOrWhiteSpace(task.LineNo) ? p.Defaults.LineNo : task.LineNo,
            EMP_NO = Shared("EMP_NO", task, p),
            SHIFT = p.Defaults.Shift,
            PLANT = Shared("PLANT", task, p),
            CHK_STATUS = "1",
            S_TEST_TIME = NowText(p),
            E_TEST_TIME = NowText(p),
        };
        foreach (var (item, text) in bag)
        {
            switch (item.Field.ToUpperInvariant())
            {
                case "BOARD_SN": r.BOARD_SN = Append(r.BOARD_SN, text, p.Defaults.CodeSeparator); break;
                case "TOP_BTM": r.TOP_BTM = text; break;
                case "LINE_NO": r.LINE_NO = text; break;
                case "S_TEST_TIME": r.S_TEST_TIME = text; break;
                case "E_TEST_TIME": r.E_TEST_TIME = text; break;
                case "CHK_STATUS": r.CHK_STATUS = text; break;
                case "DOT_LOC": r.DOT_LOC = text; break;
                case "BIN_LOC": r.BIN_LOC = text; break;
                case "IMG_LOC": r.IMG_LOC = text; break;
                case "ERR_NO": r.ERR_NO = text; break;
                case "SCR_ACTUAL": r.SCR_ACTUAL = text; break;
                case "SCR_STD": r.SCR_STD = text; break;
                case "SCR_MAX": r.SCR_MAX = text; break;
                case "SCR_MIN": r.SCR_MIN = text; break;
                case "EMP_NO": r.EMP_NO = text; break;
                case "SHIFT": r.SHIFT = text; break;
                case "MEMO": r.MEMO = text; break;
                case "OTHER_INFO": r.OTHER_INFO = text; break;
                case "PLANT": r.PLANT = text; break;
                case "RC_NO": r.RC_NO = text; break;
                case "PT_NO": r.PT_NO = text; break;
            }
        }
        return JsonConvert.SerializeObject(new[] { r });
    }

    // ======================= 取值 =======================

    private bool TryResolve(PostingValueSpec spec, MesPostingTask task, MesPostingProfile p,
        IStationClient client, string itemKey, out string text, out string why)
    {
        text = "";
        why = "";
        try
        {
            switch (spec.Source)
            {
                case PostingValueSource.Fixed:
                    text = spec.Value ?? "";
                    return true;

                case PostingValueSource.Param:
                    text = MesParamStore.Get(spec.Field);
                    return true;

                case PostingValueSource.Now:
                    text = DateTime.Now.ToString(
                        string.IsNullOrWhiteSpace(spec.Format) ? p.Defaults.DateTimeFormat : spec.Format);
                    return true;

                case PostingValueSource.Timer:
                    text = ResolveTimer(task, itemKey, spec);
                    return true;

                case PostingValueSource.PlcInt:
                {
                    var (ok, v) = client.ReadInt16(spec.Address);
                    if (!ok) { why = $"读取 {spec.Address} 失败"; return false; }
                    double val = v * spec.Scale;
                    text = val.ToString("F" + Math.Max(spec.Digits, 0));
                    // 整数口径去掉多余小数点（F0 本身不带，这里只防 Digits=0 时出现 .0）
                    if (spec.Digits <= 0)
                        text = ((long)Math.Round(val)).ToString();
                    return true;
                }

                case PostingValueSource.PlcReal:
                {
                    var (ok, arr) = client.ReadInt32(spec.Address, 1);
                    if (!ok || arr is null || arr.Length == 0) { why = $"读取 {spec.Address}(REAL) 失败"; return false; }
                    float f = BitConverter.Int32BitsToSingle(arr[0]);
                    text = (f * spec.Scale).ToString("F" + Math.Max(spec.Digits, 0));
                    return true;
                }

                case PostingValueSource.PlcString:
                {
                    var (ok, s) = client.ReadString(spec.Address, (ushort)Math.Max(spec.Length, 1));
                    if (!ok) { why = $"读取 {spec.Address}(STRING) 失败"; return false; }
                    text = (s ?? "").Replace("\0", "").Trim();
                    return true;
                }

                default:
                    why = $"未知来源 {spec.Source}";
                    return false;
            }
        }
        catch (Exception ex)
        {
            why = ex.Message;
            return false;
        }
    }

    /// <summary>上位机计时：OnSwitch 起表、OnSwitchStop 结算；未起表按 0 处理。</summary>
    private string ResolveTimer(MesPostingTask task, string itemKey, PostingValueSpec spec)
    {
        TimeSpan elapsed;
        lock (_timerLock)
        {
            elapsed = _timers.TryGetValue((task.Id, itemKey), out DateTime start)
                ? DateTime.Now - start
                : TimeSpan.Zero;
        }
        bool minutes = string.Equals(spec.Unit, "Minute", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(spec.Unit, "Minutes", StringComparison.OrdinalIgnoreCase) ||
                       spec.Unit == "分";
        return minutes
            ? ((long)Math.Round(elapsed.TotalMinutes)).ToString()
            : ((long)Math.Round(elapsed.TotalSeconds)).ToString();
    }

    private void BeginTimers(MesPostingTask task)
    {
        lock (_timerLock)
        {
            foreach (var item in task.Items)
                if (item.Value.Source == PostingValueSource.Timer)
                    _timers[(task.Id, item.Key)] = DateTime.Now;
        }
    }

    private void EndTimers(MesPostingTask task)
    {
        lock (_timerLock)
        {
            foreach (var item in task.Items)
                if (item.Value.Source == PostingValueSource.Timer)
                    _timers.Remove((task.Id, item.Key));
        }
    }

    /// <summary>共享字段取值链：任务级 → 默认值 → MES 参数记忆（mes_params.json）。</summary>
    private static string Shared(string field, MesPostingTask task, MesPostingProfile p)
    {
        string taskLevel = field switch
        {
            "RC_NO" => task.RcNo,
            "PT_NO" => task.PtNo,
            "MAC_NO" => task.MacNo,
            "MAC_LOC_NO" => task.MacLocNo,
            "LINE_NO" => task.LineNo,
            _ => "",
        };
        if (!string.IsNullOrWhiteSpace(taskLevel))
            return taskLevel.Trim();

        string def = field switch
        {
            "RC_NO" => p.Defaults.RcNo,
            "PT_NO" => p.Defaults.PtNo,
            "MAC_NO" => "",
            "MAC_LOC_NO" => "",
            "EMP_NO" => p.Defaults.EmpNo,
            "LINE_NO" => p.Defaults.LineNo,
            "PLANT" => p.Defaults.Plant,
            _ => "",
        };
        if (!string.IsNullOrWhiteSpace(def))
            return def.Trim();

        return MesParamStore.Get(field);
    }

    private static string NowText(MesPostingProfile p) =>
        DateTime.Now.ToString(string.IsNullOrWhiteSpace(p.Defaults.DateTimeFormat)
            ? "yyyy-MM-dd HH:mm:ss.fff"
            : p.Defaults.DateTimeFormat);

    /// <summary>同字段多值拼接（空值忽略；已有内容与新增之间补分隔符）。</summary>
    private static string Append(string? existing, string add, string sep)
    {
        if (string.IsNullOrWhiteSpace(add))
            return existing ?? "";
        if (string.IsNullOrWhiteSpace(existing))
            return add;
        return existing + sep + add;
    }

    // ======================= 发送 =======================

    private void Post(string taskId, int stationIndex, string api, string url, string json)
    {
        // V0.0.123：业务点授权校验（feature=3 上报发送）——失败不产生网络请求，
        // 记日志并通知 UI 失败（与网络失败同链路，不抛异常不杀引擎线程）。
        if (!LicenseHost.CheckFeature(3))
        {
            WriteLog($"{taskId} {api} 上报跳过：授权校验未通过");
            Notify(taskId, stationIndex, api, false, "授权校验未通过");
            return;
        }
        var (ok, resp) = MesHttpClient.PostJsonAsync(url, json).GetAwaiter().GetResult();
        if (!ok)
        {
            WriteLog($"{taskId} {api} 网络失败：{resp}");
            Notify(taskId, stationIndex, api, false, "网络失败");
            return;
        }

        bool accepted;
        string msg;
        try
        {
            var obj = JsonConvert.DeserializeObject<MesModels.BaseResponse>(resp);
            accepted = obj?.STATUS == "1";
            msg = obj?.MSG ?? resp;
        }
        catch
        {
            accepted = false;
            msg = "应答解析失败: " + resp;
        }

        if (accepted)
        {
            WriteLog($"{taskId} {api} 上报成功");
            Notify(taskId, stationIndex, api, true, "STATUS=1");
        }
        else
        {
            MesLogger.WriteLog("Send FAIL", $"{taskId} {api} 被MES拒绝: {msg}", -1);
            Notify(taskId, stationIndex, api, false, msg);
        }
    }

    private void Notify(string taskId, int stationIndex, string api, bool ok, string message) =>
        ApiDone?.Invoke(new PostingResult(taskId, stationIndex, api, ok, message));

    private void WriteLog(string text)
    {
        _log(text);
        PostingLog?.Invoke(text);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
        lock (_timerLock)
            _timers.Clear();
    }
}
