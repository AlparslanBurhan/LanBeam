using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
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

    private async void Check_Click(object? sender, RoutedEventArgs e)
    {
        await App.MainVm.Links.CheckAsync();
        // Sonuçlar düğmenin altında açılır; dar pencerede görünür olsunlar.
        Dispatcher.UIThread.Post(() => Page.Offset = Page.Offset.WithY(Math.Max(Page.Offset.Y, TroubleRow.Bounds.Top)), DispatcherPriority.Background);
    }

    private async void Fix_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DiagnosticRow row } button) return;
        button.IsEnabled = false;
        try { await DiagnosticFixes.ApplyAsync(row.Item); }
        finally { button.IsEnabled = true; }
    }
}
