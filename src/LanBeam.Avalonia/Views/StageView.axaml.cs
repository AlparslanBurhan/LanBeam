using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Scene;
using LanBeam.Ui.Services;
using LanBeam.Ui.ViewModels;

namespace LanBeam.Ui.Views;

/// <summary>Sahnenin üstündeki metinler, uzak fenerlerin tıklama alanları, altlık ve cihaz listesi.</summary>
public partial class StageView : UserControl
{
    private readonly FarLabel[] _far;
    private SceneView? _scene;
    private SceneHead? _head;
    private double _s = 1;

    /// <summary>Uzak fenerin adı ve kulesi, tek tıklama alanı olarak.</summary>
    private sealed class FarLabel
    {
        public readonly TextBlock Text = new() { Classes = { "oneline" }, FontSize = 13.5, FontWeight = FontWeight.SemiBold };
        public readonly Border Shade = new() { Padding = new Thickness(5, 1), Margin = new Thickness(5, 3), CornerRadius = new CornerRadius(8), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        public readonly Button Button = new()
        {
            Classes = { "bare", "sky" }, Padding = default, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top,
        };
        public readonly Panel Box = new() { IsVisible = false };
        public string? DeviceId;

        public FarLabel()
        {
            Shade.Child = Text;
            Button.Content = Shade;
            Box.Children.Add(Button);
        }
    }

    public StageView()
    {
        InitializeComponent();
        DataContext = App.MainVm;
        _far = [new FarLabel(), new FarLabel(), new FarLabel()];
        foreach (FarLabel f in _far)
        {
            f.Button.Click += (_, _) => { if (DeviceById(f.DeviceId) is { } d) App.MainVm.Pick(d); };
            Names.Children.Add(f.Box);
        }

        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowDropTarget(null));
        AddHandler(DragDrop.DropEvent, OnDrop);
        ListBackdrop.PointerPressed += (_, _) => CloseList();
        ListLayer.KeyDown += List_KeyDown;
        SizeChanged += (_, _) => Arrange();
    }

    public void Attach(SceneView scene)
    {
        _scene = scene;
        scene.Frame += Sync;
        App.MainVm.Stage.SceneChanged += Update;
        Update();
    }

    private void Update()
    {
        _scene!.Update((timeline, now) => timeline.Apply(App.MainVm.Stage.Scene, now));
        if (!App.MainVm.Stage.HasChoices) CloseList();
    }

    private static DeviceItemViewModel? DeviceById(string? id) => App.MainVm.Devices.FirstOrDefault(d => d.DeviceId == id);

    // ----- Sahneyle eşleme -----

    /// <summary>Pencere boyutuna bağlı ölçüler; metin yerleri tasarım yüzdesinden değil sahnenin yerleşiminden gelir.</summary>
    private void Arrange()
    {
        var at = new SceneLayout(Bounds.Width, Bounds.Height);
        _s = Math.Clamp(at.S, 0.76, 1.4);
        HeadPanel.Margin = new Thickness(0, at.Height * 0.155 - 4 * _s, 0, 0);
        HeadPanel.MaxWidth = Math.Max(100, at.Width - 96);
        SubText.FontSize = Math.Clamp(16 * _s, 15, 20);
        _head = null;

        double nameWidth = 2 * at.Left - 24;
        SelfBox.Width = PeerBox.Width = nameWidth;
        SelfText.FontSize = PeerButton.FontSize = Math.Clamp(18 * _s, 16, 23);
        SelfText.MaxWidth = nameWidth;
        PeerButton.MaxWidth = nameWidth;
        Place(SelfBox, at.Left, at.RoofY - 47);
        Place(PeerBox, at.Right, at.RoofY - 47);

        Footer.Height = Math.Max(118, at.Height * 0.255);
        Footer.Margin = new Thickness(at.Width * 0.065, 0);
        ListBox.Margin = new Thickness(0, at.RoofY, at.Width * 0.065, 0);
        ListBox.MaxHeight = Math.Max(120, at.Height - at.RoofY - 16);
        _scene?.Advance();
    }

    private static void Place(Control box, double center, double top)
    {
        Canvas.SetLeft(box, center - box.Width / 2);
        Canvas.SetTop(box, top);
    }

    private void Sync(double t)
    {
        SceneTimeline timeline = _scene!.Timeline;
        ScenePalette palette = _scene.Palette;
        SceneLayout at = _scene.Layout;

        // Kamera inerken gökyüzündeki metin sahneyle kayar ve erkenden söner.
        double tilt = timeline.Tilt[t], shown = Math.Clamp(1 - tilt / 0.16, 0, 1);
        IsVisible = shown > 0;
        if (!IsVisible)
        {
            CloseList();
            return;
        }
        Opacity = shown;
        Sky.RenderTransform = tilt > 0 ? new TranslateTransform(0, -tilt * 0.76 * at.Height) : null;

        SceneHead head = timeline.Head[t];
        if (head != _head)
        {
            _head = head;
            BigText.Text = head.Big;
            UnitText.Text = head.Unit;
            UnitText.IsVisible = head.Unit.Length > 0;
            BigText.FontSize = (head.IsNumber ? 58 : 40) * _s;
            UnitText.FontSize = 24 * _s;
            // İki yazı aynı taban çizgisine otursun: Inter'in taban altı payı boyun 0,24'ü.
            UnitText.Margin = new Thickness(10 * _s, 0, 0, (58 - 24) * 0.241 * _s);
            BigText.LetterSpacing = head.IsNumber ? -2 * _s : -_s;
            // Inter'in satır boşluğu tasarımdakinden geniş: alt satır o kadar yaklaşır.
            SubText.Margin = new Thickness(0, 8 - BigText.FontSize * 0.09, 0, 0);
            SubText.Text = head.Sub;
            SubText.IsVisible = head.Sub.Length > 0;
        }
        HeadPanel.Opacity = timeline.HeadOpacity[t];
        BigText.Foreground = UnitText.Foreground = SelfText.Foreground = Solid(palette.Ink);
        SubText.Foreground = Solid(palette.InkDim);

        ScenePeer? peer = timeline.Peer[t];
        double name = timeline.NameOpacity[t];
        PeerBox.IsVisible = peer is not null && name > 0;
        PeerBox.Opacity = name;
        if (peer is not null && PeerText.Text != peer.Name)
        {
            PeerText.Text = peer.Name;
            ToolTip.SetTip(PeerButton, peer.Name);
            AutomationProperties.SetName(PeerButton, Loc.Format("Str_ChooseDeviceFormat", peer.Name));
        }
        bool lit = timeline.State.IsLit;
        PeerButton.Foreground = Solid(lit ? palette.Ink : palette.InkDim);
        PeerButton.FontWeight = lit ? FontWeight.SemiBold : FontWeight.Medium;

        // Üç hat dar pencerede satırı doldurur; aktarılan miktar yüzdeden ve çubuktan okunur.
        LaneBytes.IsVisible = App.MainVm.Stage.Lanes.Count < 3 || at.Width >= 900;

        SyncFar(t, timeline, palette, at);
    }

    private void SyncFar(double t, SceneTimeline timeline, ScenePalette palette, SceneLayout at)
    {
        FarTower?[] towers = [.. Enumerable.Range(0, _far.Length).Select(i => timeline.Far.LastOrDefault(f => f.Slot == i && f.Rise[t] > 0))];
        bool tight = towers[1] is not null && at.FarRoofY(1) - 46 > at.LampY + 16 * at.S &&
                     towers.Any(f => f?.Peer.Name.Length * 8 + 12 > 78 * at.Sx);
        for (int i = 0; i < _far.Length; i++)
        {
            FarLabel label = _far[i];
            FarTower? tower = towers[i];
            label.Box.IsVisible = tower is not null;
            label.DeviceId = tower is { IsLeaving: false } ? tower.Peer.Id : null;
            if (tower is null) continue;

            // Ad, komşusuna değmeden sığdığı kadar yazılır; tamamı ipucundadır. Darlıkta ortadaki fenerin adı bir satır yükselir.
            double x = at.FarBase(i).X, top = at.FarRoofY(i) - 26 - (tight && i == 1 ? 20 : 0);
            label.Button.Height = Math.Max(40, at.FarBase(i).Y - top);
            double gap = Enumerable.Range(0, _far.Length).Where(j => j != i && towers[j] is not null && !(tight && (i == 1 || j == 1)))
                .Select(j => Math.Abs(at.FarBase(j).X - x)).Append(2 * (at.Right - 28 * at.S - x)).Append(160).Min();
            label.Box.Width = gap - 2;
            label.Text.MaxWidth = Math.Max(20, gap - 22);
            Place(label.Box, x, top);
            if (label.Text.Text != tower.Peer.Name)
            {
                label.Text.Text = tower.Peer.Name;
                ToolTip.SetTip(label.Button, tower.Peer.Name);
                AutomationProperties.SetName(label.Button, Loc.Format("Str_SelectDeviceFormat", tower.Peer.Name));
            }
            label.Shade.Opacity = Math.Clamp((tower.Rise[t] - 0.8) / 0.18, 0, 1);
            label.Button.Foreground = Solid(palette.Ink);
            bool shade = palette == ScenePalette.Dusk;
            label.Shade.Background = shade ? Solid(DuskShade) : null;
            label.Shade.BoxShadow = shade ? new BoxShadows(new BoxShadow { Blur = 9, Spread = 1, Color = DuskShade }) : default;
        }
    }

    /// <summary>Akşam ufkunun parlaklığında küçük ad AA karşıtlığını tutmaz; arkasına kenarı eriyen bir gölge konur.</summary>
    private static readonly Color DuskShade = Color.Parse("#A80A1D29");

    private static ImmutableSolidColorBrush Solid(Color c) => new(c);

    // ----- Düğmeler -----

    private async void SendFiles_Click(object? sender, RoutedEventArgs e)
    {
        if (App.MainVm.SelectedDevice is { IsOnline: true } device) await AppFlows.PickFilesAndSend(this, device.Device);
    }

    private async void SendFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (App.MainVm.SelectedDevice is { IsOnline: true } device) await AppFlows.PickFolderAndSend(this, device.Device);
    }

    private void NewTransfer_Click(object? sender, RoutedEventArgs e) => App.MainVm.Stage.Dismiss();

    private void Troubleshoot_Click(object? sender, RoutedEventArgs e)
    {
        (TopLevel.GetTopLevel(this) as MainWindow)?.Show(Section.Links);
        _ = App.MainVm.Links.CheckAsync();
    }

    /// <summary>Denetim arayüzleri yeniden okur ve bu bilgisayarı yeniden duyurur; cihaz oradaysa feneri yanar.</summary>
    private async void Recheck_Click(object? sender, RoutedEventArgs e)
    {
        RecheckButton.IsEnabled = false;
        await App.MainVm.Links.CheckAsync();
        RecheckButton.IsEnabled = true;
    }

    // ----- Cihaz listesi -----

    private void Peer_Click(object? sender, RoutedEventArgs e)
    {
        if (App.MainVm.Stage.HasChoices) OpenList();
    }

    internal void OpenList()
    {
        ListLayer.IsVisible = true;
        // Klavyeyle açılınca odak seçili cihazda başlar.
        Dispatcher.UIThread.Post(() =>
        {
            Button[] rows = Rows();
            (rows.FirstOrDefault(b => b.Classes.Contains("chosen")) ?? rows.FirstOrDefault())?.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void CloseList()
    {
        if (!ListLayer.IsVisible) return;
        ListLayer.IsVisible = false;
        PeerButton.Focus();
    }

    private Button[] Rows() => [.. ListLayer.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("device") && b.IsEffectivelyVisible)];

    private void List_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Escape) CloseList();
        else if (e.Key is Avalonia.Input.Key.Down or Avalonia.Input.Key.Up)
        {
            Button[] rows = Rows();
            int at = Array.FindIndex(rows, b => b.IsFocused), step = e.Key == Avalonia.Input.Key.Down ? 1 : -1;
            if (rows.Length > 0) rows[(Math.Max(at, step > 0 ? -1 : 0) + step + rows.Length) % rows.Length].Focus(NavigationMethod.Directional);
        }
        else return;
        e.Handled = true;
    }

    private void Device_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is DeviceItemViewModel device) App.MainVm.Pick(device);
        CloseList();
    }

    // ----- Sürükle bırak -----

    /// <summary>
    /// Uzak bir fenerin üstüne bırakılırsa o cihaz, başka yere bırakılırsa karşı kıyıdaki. Olayın kaynağı
    /// AllowDrop açık olan görünümün kendisi olabilir: hedef konumdan bulunur.
    /// </summary>
    private DeviceItemViewModel? TargetOf(DragEventArgs e)
    {
        FarLabel? far = _far.FirstOrDefault(f => f.Box.IsVisible && f.DeviceId is not null &&
                                                 new Rect(f.Button.Bounds.Size).Contains(e.GetPosition(f.Button)));
        return DeviceById(far?.DeviceId) ?? (App.MainVm.SelectedDevice is { IsOnline: true } device ? device : null);
    }

    private void ShowDropTarget(DeviceItemViewModel? target)
    {
        FooterContent.IsVisible = target is null;
        DropText.IsVisible = target is not null;
        if (target is not null) DropText.Text = Loc.Format("Str_DropHereFormat", target.Name);
        _scene!.Update((timeline, now) => timeline.SetDropTarget(target?.DeviceId, now));
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        DeviceItemViewModel? target = e.DataTransfer.Contains(DataFormat.File) ? TargetOf(e) : null;
        e.DragEffects = target is null ? DragDropEffects.None : DragDropEffects.Copy;
        ShowDropTarget(target);
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DeviceItemViewModel? target = TargetOf(e);
        ShowDropTarget(null);
        if (target is not null)
            AppFlows.SendPaths(target.Device, AppFlows.LocalPaths(e.DataTransfer.TryGetFiles() ?? []));
        e.Handled = true;
    }
}
