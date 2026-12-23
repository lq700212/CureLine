// =========================================================================
// ConfirmDialogViewModel：通用确认/提示弹窗编排（V0.0.126，程序①）
//
// 干什么：替换原先 DialogService 里的原生 MessageBox（系统灰底方框、与软件
//   圆角主题风格不搭）——Confirm（取消/确定两按钮）与 ShowMessage（单按钮
//   知道了）共用一个自绘弹窗 ConfirmWindow。
// 为什么做 VM：项目红线 VM 不直接摸 Window；文案/按钮标/关闭回调由宿主注入，
//   纯逻辑可测（确认=Result true，取消/✕=Result false）。
// 怎么改：需要第三个按钮的决策弹窗走专用窗（如 SlotReloadWindow），不要往
//   这里塞万能按钮列表；本类只服务"是/否"与"知道了"两类。
// 线程：UI 线程（模态窗）。
// =========================================================================

using CureLine.ViewModels;

namespace CureStation.ViewModels;

/// <summary>通用确认/提示弹窗 VM（确认/取消两按钮或单"知道了"按钮）。</summary>
public sealed class ConfirmDialogViewModel : ViewModelBase
{
    /// <summary>标题条文案（如"解除待放回"）。</summary>
    public string Title { get; }

    /// <summary>正文（支持换行，过长自动折行）。</summary>
    public string Message { get; }

    /// <summary>主按钮文案（确认="确定"；纯提示="知道了"）。</summary>
    public string ConfirmText { get; }

    /// <summary>次按钮文案（确认="取消"；纯提示时隐藏）。</summary>
    public string CancelText { get; }

    /// <summary>true=纯提示单按钮（隐藏取消钮）；false=确认（取消+主按钮）。</summary>
    public bool IsConfirmOnly { get; }

    /// <summary>关闭后结果：true=点了主按钮确认；false=取消/✕/Esc。</summary>
    public bool Result { get; private set; }

    public RelayCommand ConfirmCommand { get; }
    public RelayCommand CancelCommand { get; }

    public ConfirmDialogViewModel(string title, string message, bool confirmOnly, Action close,
        string? confirmText = null, string? cancelText = null)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "提示" : title;
        Message = message ?? "";
        IsConfirmOnly = confirmOnly;
        ConfirmText = confirmOnly ? "知道了" : (string.IsNullOrWhiteSpace(confirmText) ? "确定" : confirmText);
        CancelText = string.IsNullOrWhiteSpace(cancelText) ? "取消" : cancelText;

        ConfirmCommand = new RelayCommand(() =>
        {
            Result = true;
            close();
        });
        CancelCommand = new RelayCommand(() =>
        {
            Result = false;
            close();
        });
    }
}
