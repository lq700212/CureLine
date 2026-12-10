// =========================================================================
// MesPostingViewModel：整线过账映射窗（程序②，V0.0.115）
//
// 干什么：把 config\mes_posting.json 的内容**在界面上摊开**——现场一眼看到
//   6 条网线（4 装配线体 + 2 固化架）各有几个工站、每个工站报哪些项、
//   每项从哪取（PLC 地址/类型/系数或固定值），并可**直接改 PLC 地址/系数/
//   小数位/PRA_CODE 后保存**——这就是"去现场配置一下就能接入"。
//
// 三层选择：线体（6 条）→ 工站（该线体的 Task）→ 上报项（Items 表）。
// 三类可编辑（其余只读展示，防手滑改坏结构）：
//   ① 工站级：开始/结束触发字、机台号、位置号；
//   ② 项级：PLC 地址、字符串长度、换算系数、小数位、PRA_CODE、字段名、固定值；
//   ③ 总开关（Enabled）。
// 归属为 CureStation 的任务只展示（由程序①执行），界面标注清楚。
//
// 为什么这些能改：客户 12/10 只给了工艺表 K 列，PLC 地址/编号表要现场才定；
//   把地址做成界面可改，现场电气给了表就能当场填，不用改代码/不重编译。
// =========================================================================

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CureLine.Core.Infrastructure;
using CureLine.Core.Mes;
using CureLine.Core.Mes.Posting;
using CureLine.ViewModels;

namespace CimGateway.ViewModels;

/// <summary>线体行（6 条网线之一，按 LineName 分组）。</summary>
public sealed class PostingLineRow
{
    public PostingLineRow(string name, IReadOnlyList<MesPostingTask> tasks)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "(未命名线体)" : name;
        Tasks = tasks;
    }

    public string Name { get; }
    public IReadOnlyList<MesPostingTask> Tasks { get; }
    public string Summary => $"{Tasks.Count} 个工站";
}

/// <summary>工站行（一个 Task）：可编辑触发字与机台号。</summary>
public sealed class PostingTaskRow : ViewModelBase
{
    private readonly MesPostingTask _task;

    public PostingTaskRow(MesPostingTask task) => _task = task;

    public MesPostingTask Model => _task;
    public string Id => _task.Id;
    public string Name => string.IsNullOrWhiteSpace(_task.Name) ? _task.Id : _task.Name;
    public string OwnerText => PostingOwner.IsThisApp(_task.Owner) ? "本程序执行" : "固化程控执行";
    public bool IsThisApp => PostingOwner.IsThisApp(_task.Owner);
    public string ItemsSummary => $"{_task.Items.Count} 项";

    public string Switch
    {
        get => _task.Switch;
        set { _task.Switch = value ?? ""; Raise(); }
    }

    public string SwitchStop
    {
        get => _task.SwitchStop;
        set { _task.SwitchStop = value ?? ""; Raise(); }
    }

    public string MacNo
    {
        get => _task.MacNo;
        set { _task.MacNo = value ?? ""; Raise(); }
    }

    public string MacLocNo
    {
        get => _task.MacLocNo;
        set { _task.MacLocNo = value ?? ""; Raise(); }
    }
}

/// <summary>上报项行：PLC 地址/类型/系数现场可改（核心诉求）。</summary>
public sealed class PostingItemRow : ViewModelBase
{
    private readonly MesPostingItem _item;

    public PostingItemRow(MesPostingItem item) => _item = item;

    public string Key => string.IsNullOrWhiteSpace(_item.Key) ? "(未命名项)" : _item.Key;
    public string Api => _item.Api;
    public string When => _item.When;
    public string Source => _item.Value.Source;

    public string PraCode
    {
        get => _item.PraCode;
        set { _item.PraCode = value ?? ""; Raise(); }
    }

    public string Field
    {
        get => _item.Field;
        set { _item.Field = value ?? ""; Raise(); }
    }

    /// <summary>PLC 寄存器地址（现场电气给表后填这里）。</summary>
    public string Address
    {
        get => _item.Value.Address;
        set
        {
            _item.Value.Address = value ?? "";
            if (!string.IsNullOrWhiteSpace(value) &&
                _item.Value.Source == PostingValueSource.Fixed)
            {
                _item.Value.Source = PostingValueSource.PlcInt;   // 填了地址就按整数寄存器取
            }
            Raise();
            Raise(nameof(Source));
            Raise(nameof(ValueText));
        }
    }

    public int Length
    {
        get => _item.Value.Length;
        set { _item.Value.Length = value <= 0 ? 40 : value; Raise(); }
    }

    public double Scale
    {
        get => _item.Value.Scale;
        set { _item.Value.Scale = value == 0 ? 1 : value; Raise(); Raise(nameof(ValueText)); }
    }

    public int Digits
    {
        get => _item.Value.Digits;
        set { _item.Value.Digits = value < 0 ? 0 : value; Raise(); Raise(nameof(ValueText)); }
    }

    /// <summary>固定值 / 参数名（Source=Fixed/Param 时用）。</summary>
    public string ValueText
    {
        get => _item.Value.Source is PostingValueSource.Fixed or PostingValueSource.Param
            ? (_item.Value.Source == PostingValueSource.Param ? _item.Value.Field : _item.Value.Value)
            : "";
        set
        {
            if (_item.Value.Source == PostingValueSource.Fixed)
                _item.Value.Value = value ?? "";
            else if (_item.Value.Source == PostingValueSource.Param)
                _item.Value.Field = value ?? "";
            Raise();
        }
    }

    /// <summary>取值口径一句话（现场看懂这项怎么来；地址不重复放进这里，另有地址列）。</summary>
    public string SourceText => _item.Value.Source switch
    {
        PostingValueSource.Fixed => "固定值",
        PostingValueSource.Param => "参数记忆",
        PostingValueSource.PlcInt => "PLC整数",
        PostingValueSource.PlcReal => "PLC浮点",
        PostingValueSource.PlcString => "PLC字符串",
        PostingValueSource.Timer => "上位机计时",
        PostingValueSource.Now => "当前时间",
        _ => _item.Value.Source,
    };
}

public sealed class MesPostingViewModel : ViewModelBase
{
    private readonly IDialogService _dialogs;
    private readonly string? _filePath;
    private readonly MesPostingProfile _profile;

    public MesPostingViewModel(IDialogService dialogs, string? filePath = null)
    {
        _dialogs = dialogs;
        _filePath = filePath;
        _profile = MesPostingProfileStore.Load(_filePath, out List<string> issues);

        EditEnabled = _profile.Enabled;
        FilePathText = _filePath ?? AppPaths.MesPostingJson;
        IssuesText = issues.Count == 0
            ? "配置校验通过"
            : $"校验提示 {issues.Count} 条：" + string.Join("；", issues.Take(6));
        HasIssues = issues.Count > 0;

        foreach (var group in _profile.Tasks
                     .GroupBy(t => t.LineName, StringComparer.OrdinalIgnoreCase))
        {
            Lines.Add(new PostingLineRow(group.Key, group.ToList()));
        }

        SaveCommand = new RelayCommand(Save);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        SelectedLine = Lines.FirstOrDefault();
    }

    public ObservableCollection<PostingLineRow> Lines { get; } = new();
    public ObservableCollection<PostingTaskRow> Tasks { get; } = new();
    public ObservableCollection<PostingItemRow> Items { get; } = new();

    public RelayCommand SaveCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    private PostingLineRow? _selectedLine;
    public PostingLineRow? SelectedLine
    {
        get => _selectedLine;
        set
        {
            if (!Set(ref _selectedLine, value))
                return;
            Tasks.Clear();
            Items.Clear();
            if (value != null)
                foreach (var t in value.Tasks)
                    Tasks.Add(new PostingTaskRow(t));
            SelectedTask = Tasks.FirstOrDefault();
        }
    }

    private PostingTaskRow? _selectedTask;
    public PostingTaskRow? SelectedTask
    {
        get => _selectedTask;
        set
        {
            if (!Set(ref _selectedTask, value))
                return;
            Items.Clear();
            if (value != null)
                foreach (var it in value.Model.Items)
                    Items.Add(new PostingItemRow(it));
            Raise(nameof(TaskHeader));
            Raise(nameof(IsOwnedByThisApp));
            Raise(nameof(OwnerHint));
        }
    }

    public string TaskHeader => _selectedTask == null
        ? "选择左侧工站查看上报项"
        : $"{_selectedTask.Model.Id} · {_selectedTask.Name}";

    public bool IsOwnedByThisApp => _selectedTask?.IsThisApp ?? false;

    public string OwnerHint => _selectedTask == null
        ? ""
        : _selectedTask.IsThisApp
            ? "本程序（CimGateway）执行：触发字命中后按下方项组包上报。"
            : "固化程控（CureStation）执行：本程序只展示，不发送（固化架过账在程序①过账配置窗）。";

    private bool _editEnabled;
    public bool EditEnabled { get => _editEnabled; set => Set(ref _editEnabled, value); }

    public bool HasIssues { get; }
    public string IssuesText { get; }
    public string FilePathText { get; }

    /// <summary>保存成功后置 true（DialogService 据此返回 true，主窗重载引擎）。</summary>
    public bool CloseDialog { get; private set; }

    // ---------- 静态文案（XAML Fallback 用） ----------
    public string TitleText => "整线过账映射";
    public string TipText => "6 条网线：4 条装配线体（本程序执行）+ 2 套固化架（固化程控执行，只展示）。改完保存即重载。";
    public string SaveText => "保存";
    public string OpenFolderText => "打开文件";

    private void Save()
    {
        try
        {
            // 行对象的 setter 已直接写回 _profile 的模型对象；这里只需落开关并保存。
            _profile.Enabled = EditEnabled;
            _profile.Normalize();
            if (!MesPostingProfileStore.Save(_profile, _filePath))
            {
                _dialogs.ShowMessage("映射表保存失败（文件被占用或无权限）。", TitleText,
                    DialogImage.Error);
                return;
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowMessage("保存失败：" + ex.Message, TitleText, DialogImage.Error);
            return;
        }
        CloseDialog = true;
        // 成功提示由主窗统一弹（与点表/策略窗同款）。
    }

    /// <summary>打开 json 所在目录（资源管理器；失败静默——权限/无桌面环境不弹框）。</summary>
    private void OpenFolder()
    {
        try
        {
            string dir = Path.GetDirectoryName(FilePathText) ?? AppPaths.ConfigDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch
        {
            // 不阻断：路径已显示在窗内，可手工去打开。
        }
    }
}
