// =========================================================================
// ConfirmDialogTests：通用确认/提示弹窗 VM（V0.0.126）
//   锁住：确认模式（确定/取消）→ Result 与关闭回调；纯提示模式（单按钮"知道了"，
//   隐藏取消钮）；标题空值兜底。窗口 XAML 是薄装配层不单测。
// =========================================================================

using CureStation.ViewModels;

namespace CureLine.Tests;

public class ConfirmDialogTests
{
    [Fact(DisplayName = "确认弹窗 VM：点【确定】→ Result=true 且关窗回调一次")]
    public void ConfirmVm_Confirm_SetsTrueAndCloses()
    {
        int closed = 0;
        var vm = new ConfirmDialogViewModel("解除待放回", "确认解除？", confirmOnly: false,
            close: () => closed++);

        Assert.Equal("解除待放回", vm.Title);
        Assert.Equal("确认解除？", vm.Message);
        Assert.False(vm.IsConfirmOnly);
        Assert.Equal("确定", vm.ConfirmText);
        Assert.Equal("取消", vm.CancelText);
        Assert.False(vm.Result);

        vm.ConfirmCommand.Execute(null);

        Assert.True(vm.Result);
        Assert.Equal(1, closed);
    }

    [Fact(DisplayName = "确认弹窗 VM：点【取消】→ Result=false 且关窗回调一次")]
    public void ConfirmVm_Cancel_SetsFalseAndCloses()
    {
        int closed = 0;
        var vm = new ConfirmDialogViewModel("清空库位绑定", "确认清空？", confirmOnly: false,
            close: () => closed++);

        vm.CancelCommand.Execute(null);

        Assert.False(vm.Result);
        Assert.Equal(1, closed);
    }

    [Fact(DisplayName = "提示弹窗 VM（ShowMessage）：单按钮【知道了】隐藏取消钮，确认即 Result=true")]
    public void ConfirmVm_ConfirmOnly_UsesAckButton()
    {
        int closed = 0;
        var vm = new ConfirmDialogViewModel("保存失败", "校验不过", confirmOnly: true,
            close: () => closed++);

        Assert.True(vm.IsConfirmOnly);
        Assert.Equal("知道了", vm.ConfirmText);

        vm.ConfirmCommand.Execute(null);

        Assert.True(vm.Result);
        Assert.Equal(1, closed);
    }

    [Fact(DisplayName = "确认弹窗 VM：标题为空兜底为“提示”）")]
    public void ConfirmVm_EmptyTitle_FallsBack()
    {
        var vm = new ConfirmDialogViewModel("  ", "正文", confirmOnly: false, close: () => { });
        Assert.Equal("提示", vm.Title);
    }
}
