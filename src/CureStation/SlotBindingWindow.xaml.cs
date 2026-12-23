// =========================================================================
// SlotBindingWindow：库位绑定管理窗（V0.0.125，程序①，管理员+，模态）
//   View 只做装配：DataContext（编排在 SlotBindingViewModel）+ 关闭转发——
//   业务零代码。确认框经宿主 IDialogService.Confirm（注入 VM），
//   解除待放回的 DB 写在 VM 后台线程，窗口不碰 IO。
// =========================================================================

using System.Windows;
using CureStation.ViewModels;

namespace CureStation;

/// <summary>圆角弹窗骨架走 ChromeDialogWindow（标题条/✕ 在基类；本类只留内容区装配）。</summary>
public partial class SlotBindingWindow : Kaleidoscope.UI.Views.ChromeDialogWindow
{
    public SlotBindingWindow()
    {
        InitializeComponent();
    }

    /// <summary>装配并展示（宿主 DialogService 调）：换绑 VM 后模态开窗。</summary>
    public void Present(SlotBindingViewModel vm)
    {
        DataContext = vm;
        ShowDialog();
    }

    /// <summary>底栏【关闭】按钮（标题条 ✕ 走基类 Close）。</summary>
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
