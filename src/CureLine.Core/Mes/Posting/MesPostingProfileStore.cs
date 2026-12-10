// =========================================================================
// MesPostingProfileStore：整线过账映射表落盘件（config\mes_posting.json）
//
// 干什么：读写 MesPostingProfile。三个自愈语义（与 ini 自愈同一思想）：
//   ① 文件不存在  → 生成"本项目预置"（四线体 + 两套固化架 + 43 项骨架）落盘；
//   ② 文件损坏/空 → 原文件改名 .bad 留证，再生成预置，绝不让启动崩；
//   ③ 内容缺字段 → Normalize 补默认，校验问题只记日志/交给界面提示，不拒绝加载。
//
// 为什么不用 ini：43 项 × 每项 5~8 个属性是三层嵌套，ini 表达不了（段名要拼
//   得面目全非）。JSON 现场也能用记事本改，且 Newtonsoft 忽略未知键，
//   现场可加 "_说明" 之类注释键（读到也不报错）。
//
// 怎么改：新增配置项 = MesPostingProfile 加属性 + 预置里补一条；
//   Store 本身不需要动（整对象序列化）。
// =========================================================================

using Newtonsoft.Json;
using CureLine.Core.Infrastructure;

namespace CureLine.Core.Mes.Posting;

public static class MesPostingProfileStore
{
    /// <summary>JSON 序列化设置：缩进好读、忽略空值（文件不被 null 撑长）、
    /// 容错未知字段（现场加注释键不报错）。</summary>
    private static readonly JsonSerializerSettings Settings = new()
    {
        Formatting = Formatting.Indented,
        NullValueHandling = NullValueHandling.Ignore,
        MissingMemberHandling = MissingMemberHandling.Ignore,
    };

    /// <summary>
    /// 读取映射表（缺/坏自愈为预置并落盘）。永远返回非 null 对象。
    /// issues 带回校验问题（调用方可显示到日志/界面）。
    /// </summary>
    public static MesPostingProfile Load(string? filePath, out List<string> issues)
    {
        string path = filePath ?? AppPaths.MesPostingJson;
        MesPostingProfile? profile = null;

        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path, System.Text.Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(json))
                    profile = JsonConvert.DeserializeObject<MesPostingProfile>(json, Settings);
            }
        }
        catch (Exception ex)
        {
            MesLogger.WriteLog("Config Error", $"整线过账映射表解析失败，改用预置: {ex.Message}");
            TryBackupBad(path);
            profile = null;
        }

        bool created = false;
        if (profile == null)
        {
            profile = MesPostingPreset.BuildProjectPreset();
            created = true;
        }

        profile.Normalize();
        issues = MesPostingProfileValidator.Validate(profile);

        if (created)
        {
            // 预置落盘：现场第一次启动就能看到完整可改的文件（"本地也要落盘"要求）。
            if (!TrySave(path, profile, out string saveErr))
                MesLogger.WriteLog("Config Error", $"预置映射表落盘失败: {saveErr}");
            else
                MesLogger.WriteLog("MES Config", $"已生成整线过账映射表预置: {path}");
        }

        foreach (string issue in issues)
            MesLogger.WriteLog("MES Config", "映射表校验: " + issue);

        return profile;
    }

    /// <summary>只读加载（无副作用、不落盘；测试/预览用）。文件不存在返回 null。</summary>
    public static MesPostingProfile? TryLoad(string? filePath = null)
    {
        string path = filePath ?? AppPaths.MesPostingJson;
        try
        {
            if (!File.Exists(path))
                return null;
            string json = File.ReadAllText(path, System.Text.Encoding.UTF8);
            var p = JsonConvert.DeserializeObject<MesPostingProfile>(json, Settings);
            p?.Normalize();
            return p;
        }
        catch (Exception ex)
        {
            MesLogger.WriteLog("Config Error", $"读取整线过账映射表失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>保存（配置保存/预置生成用）。成功返回 true。</summary>
    public static bool Save(MesPostingProfile profile, string? filePath = null) =>
        TrySave(filePath ?? AppPaths.MesPostingJson, profile, out _);

    private static bool TrySave(string path, MesPostingProfile profile, out string error)
    {
        error = "";
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string json = JsonConvert.SerializeObject(profile, Settings);
            File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>损坏文件留证（改名 .bad，保留现场最后一次手工修改的痕迹）。</summary>
    private static void TryBackupBad(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;
            string bad = path + ".bad";
            if (File.Exists(bad))
                File.Delete(bad);
            File.Move(path, bad);
            MesLogger.WriteLog("Config Error", $"损坏的映射表已备份为: {bad}");
        }
        catch
        {
            // 备份失败不影响启动（预置仍会写入原路径）。
        }
    }
}
