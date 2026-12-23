// =========================================================================
// ConfirmWindow：通用确认/提示弹窗（V0.0.126，程序①）
//   View 只做装配：DataContext（编排在 ConfirmDialogViewModel）+ 标题同步——
//   业务零代码。圆角弹窗骨架走 ChromeDialogWindow（标题条/✕ 在基类；✕/Esc 经
//   CancelCommand 闭环，ShowDialog 返回时结果看 VM.Result）。
//   替换原生 MessageBox：原先 DialogService.Confirm / ShowMessage 走系统灰底
//   方框，风格与软件其它圆角弹窗不一致（解除待放回等确认框尤其明显）。
// =========================================================================

using System.Windows;
using CureStation.ViewModels;

namespace CureStation;

/// <summary>圆角弹窗骨架走 ChromeDialogWindow（标题条/✕ 在基类；本类只留内容区装配）。</summary>
public partial class ConfirmWindow : Kaleidoscope.UI.Views.ChromeDialogWindow
{
    public ConfirmWindow()
    {
        InitializeComponent();
    }

    /// <summary>装配并展示（宿主调）：同步标题条文案后模态开窗（结果读 vm.Result）。</summary>
    public void Present(ConfirmDialogViewModel vm)
    {
        Title = vm.Title;
        DataContext = vm;
        ShowDialog();
    }
}
