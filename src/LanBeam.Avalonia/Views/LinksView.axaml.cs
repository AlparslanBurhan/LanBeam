using Avalonia.Controls;
using Avalonia.Interactivity;
using LanBeam.Ui.Services;
using LanBeam.Ui.ViewModels;

namespace LanBeam.Ui.Views;

public partial class LinksView : UserControl
{
    public LinksView()
    {
        InitializeComponent();
        DataContext = App.MainVm.Links;
    }

    private async void Check_Click(object? sender, RoutedEventArgs e) => await App.MainVm.Links.CheckAsync();

    private async void Fix_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DiagnosticRow row } button) return;
        button.IsEnabled = false;
        await DiagnosticFixes.ApplyAsync(row.Item);
        button.IsEnabled = true;
    }
}
