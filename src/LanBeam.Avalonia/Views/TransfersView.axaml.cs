using Avalonia.Controls;
using Avalonia.Interactivity;
using LanBeam.Ui.ViewModels;

namespace LanBeam.Ui.Views;

public partial class TransfersView : UserControl
{
    public TransfersView()
    {
        InitializeComponent();
        DataContext = App.MainVm;
    }

    /// <summary>Süren aktarımlara dokunmaz; yalnız bitenleri kaldırır.</summary>
    private void Clear_Click(object? sender, RoutedEventArgs e) => App.MainVm.ClearFinished();

    private void Remove_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is TransferItemViewModel { IsFinished: true } item)
            App.MainVm.Transfers.Remove(item);
    }
}
