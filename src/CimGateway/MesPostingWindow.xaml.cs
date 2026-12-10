using CimGateway.ViewModels;
using Kaleidoscope.UI.Views;

namespace CimGateway;

/// <summary>
/// 整线过账映射窗（MVVM 的 View：只设 DataContext 与关窗结果）。
/// 逻辑全在 MesPostingViewModel（线体/工站/上报项三层 + 保存）。
/// 保存成功后 VM.CloseDialog=true → View 设 DialogResult=true 关窗，
/// 主窗据此重载过账引擎（与点表/策略窗同款"保存即热生效"）。
/// </summary>
public partial class MesPostingWindow : ChromeDialogWindow
{
    public MesPostingViewModel ViewModel { get; }

    public MesPostingWindow()
    {
        ViewModel = new MesPostingViewModel(DialogService.Instance);
        DataContext = ViewModel;
        InitializeComponent();
        DataContextChanged += (_, _) => HookViewModel();
        HookViewModel();
    }

    private void HookViewModel()
    {
        if (DataContext is MesPostingViewModel vm)
        {
            vm.PropertyChanged -= OnVmPropertyChanged;
            vm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MesPostingViewModel.CloseDialog) &&
            DataContext is MesPostingViewModel { CloseDialog: true })
        {
            DialogResult = true;
        }
    }
}
