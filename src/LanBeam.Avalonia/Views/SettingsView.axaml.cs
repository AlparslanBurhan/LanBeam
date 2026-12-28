using System.Reflection;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LanBeam.Core.Settings;
using LanBeam.Ui.Controls;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.Services.Windows;

namespace LanBeam.Ui.Views;

public sealed record TrustedItem(string DeviceId, string Name, string Fingerprint);

public partial class SettingsView : UserControl
{
    private bool _loading = true;

    private static AppSettings Current => App.Node.Settings.Current;

    public SettingsView()
    {
        InitializeComponent();
        WindowsOnly.IsVisible = OperatingSystem.IsWindows();
        BuildPresets();
        LoadSettings();
        App.Node.TrustedDevices.Changed += () => Dispatcher.UIThread.Post(RefreshTrusted);
        Loc.LanguageChanged += RefreshTexts;
        Look.Changed += RefreshMotionHint;
    }

    private void LoadSettings()
    {
        DeviceNameBox.Text = Current.DeviceName;
        DownloadFolderBox.Text = Current.DownloadFolder;
        AlwaysAskBox.IsChecked = Current.AlwaysAskDestination;
        StreamSlider.Value = Current.StreamCount;
        StreamCountText.Text = Current.StreamCount.ToString();
        PortBox.Text = Current.TcpPort.ToString();
        TrayBox.IsChecked = Current.MinimizeToTray;
        ShowAutoStart();
        Choose(LanguageChoices, Loc.CurrentLanguage == "en" ? 1 : 0);
        Choose(ThemeChoices, (int)Look.Settings.Theme);
        Choose(MotionChoices, (int)Look.Settings.Motion);
        RefreshTrusted();
        RefreshAvatar();
        RefreshTexts();
        RefreshMotionHint();
        _loading = false;
    }

    /// <summary>Kutuyu kayıt defterindeki gerçek duruma getirir; demo kayıt defterini okumaz.</summary>
    private void ShowAutoStart() =>
        AutoStartBox.IsChecked = OperatingSystem.IsWindows() && !App.Session.IsDemo && AutoStartHelper.IsEnabled();

    /// <summary>"Sistemi izle" seçiliyken sahnenin neden durduğu görünsün.</summary>
    private void RefreshMotionHint() =>
        MotionHint.IsVisible = Look.Settings.Motion == MotionMode.System && !Look.IsMotionOn;

    /// <summary>Kod tarafında kurulan metinler; gerisi DynamicResource ile kendiliğinden değişir.</summary>
    private void RefreshTexts()
    {
        Version? v = Assembly.GetExecutingAssembly().GetName().Version;
        AboutText.Text = Loc.Format("Str_AboutFormat", v is null ? "" : $"{v.Major}.{v.Minor}.{v.Build}");
        DataFolderText.Text = Loc.Format("Str_DataFolderFormat", App.Session.IsDemo ? "%APPDATA%\\LanBeam" : FriendlyPath(App.Node.Settings.DataDirectory));
        // %APPDATA% gibi adlar yalnız Windows'ta anlamlı.
        DataFolderText.IsVisible = OperatingSystem.IsWindows();
        FingerprintText.Text = Loc.Format("Str_FingerprintFormat", App.Node.CertFingerprint);
        foreach (Control preset in PresetPanel.Children) ToolTip.SetTip(preset, Loc.Get("Str_UseThisAvatar"));
        RefreshContextMenuButton();
    }

    /// <summary>Kullanıcı klasörü ön eklerini ortam değişkeni adlarıyla değiştirir (kullanıcı adını gizler).</summary>
    private static string FriendlyPath(string full)
    {
        (Environment.SpecialFolder Folder, string Token)[] map =
        [
            (Environment.SpecialFolder.ApplicationData, "%APPDATA%"),
            (Environment.SpecialFolder.LocalApplicationData, "%LOCALAPPDATA%"),
            (Environment.SpecialFolder.UserProfile, "%USERPROFILE%"),
        ];
        foreach ((Environment.SpecialFolder folder, string token) in map)
        {
            string prefix = Environment.GetFolderPath(folder);
            if (prefix.Length > 0 && full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return token + full[prefix.Length..];
        }
        return full;
    }

    private void Save()
    {
        if (!_loading) App.Node.Settings.Save();
    }

    // ----- Görünüm -----

    private static void Choose(Panel choices, int index) => ((RadioButton)choices.Children[index]).IsChecked = true;

    /// <summary>Yeni seçilen düğmenin sırası; olay eski düğme kapanırken de gelir, o zaman -1.</summary>
    private int ChoiceOf(Panel choices, object? sender) =>
        !_loading && sender is RadioButton { IsChecked: true } button ? choices.Children.IndexOf(button) : -1;

    private void Language_Changed(object? sender, RoutedEventArgs e)
    {
        int i = ChoiceOf(LanguageChoices, sender);
        if (i < 0) return;
        Current.Language = i == 1 ? "en" : "tr";
        Save();
        Loc.Apply(Current.Language);
    }

    private void Theme_Changed(object? sender, RoutedEventArgs e)
    {
        int i = ChoiceOf(ThemeChoices, sender);
        if (i < 0) return;
        Look.Settings.Theme = (ThemeMode)i;
        Look.Settings.Save();
        Look.Apply();
    }

    private void Motion_Changed(object? sender, RoutedEventArgs e)
    {
        int i = ChoiceOf(MotionChoices, sender);
        if (i < 0) return;
        Look.Settings.Motion = (MotionMode)i;
        Look.Settings.Save();
        Look.Apply();
    }

    // ----- Avatar -----

    private void BuildPresets()
    {
        for (int i = 0; i < AvatarPalette.Count; i++)
        {
            string id = $"preset:{i}";
            (Geometry icon, IBrush brush) = AvatarPalette.Get(i);
            var button = new Button { Classes = { "preset" }, Tag = id, Content = new AvatarView { Width = 34, Height = 34, Glyph = icon, Fill = brush } };
            button.Click += (_, _) => UseAvatar(id);
            PresetPanel.Children.Add(button);
        }
    }

    private void UseAvatar(string id)
    {
        Current.AvatarId = id;
        Save();
        App.Node.RefreshAvatar();
        RefreshAvatar();
    }

    private void RefreshAvatar()
    {
        AvatarPalette.ShowSelf(AvatarPreview);
        foreach (Control preset in PresetPanel.Children) preset.Classes.Set("chosen", Equals(preset.Tag, App.Node.AvatarTag));
    }

    private async void PickPhoto_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        string[] paths = AppFlows.LocalPaths(await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Get("Str_PickAvatar"),
            FileTypeFilter = [new FilePickerFileType(Loc.Get("Str_Images"))
            {
                Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp"],
                AppleUniformTypeIdentifiers = ["public.image"],
            }],
        }));
        if (paths.Length == 0) return;

        try
        {
            File.WriteAllBytes(App.Node.CustomAvatarPath, AvatarImageHelper.ProcessToSquarePng(paths[0]));
            UseAvatar("custom");
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(Loc.Get("Str_Avatar"), Loc.Format("Str_PhotoFailedFormat", ex.Message));
        }
    }

    // ----- Alma ve aktarım -----

    private void DeviceName_LostFocus(object? sender, RoutedEventArgs e)
    {
        string name = (DeviceNameBox.Text ?? "").Trim();
        if (name.Length == 0) { DeviceNameBox.Text = Current.DeviceName; return; }
        Current.DeviceName = name;
        Save();
        App.MainVm.SelfChanged();
    }

    private async void ChangeFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (await AppFlows.PickFolder(this, Loc.Get("Str_ChooseDownloadFolder"), Current.DownloadFolder) is not { } path) return;
        Current.DownloadFolder = path;
        DownloadFolderBox.Text = path;
        Save();
    }

    private void AlwaysAsk_Changed(object? sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Current.AlwaysAskDestination = AlwaysAskBox.IsChecked == true;
        Save();
    }

    private void Stream_Changed(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        Current.StreamCount = (int)StreamSlider.Value;
        StreamCountText.Text = Current.StreamCount.ToString();
        Save();
    }

    private void Port_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (int.TryParse(PortBox.Text, out int port) && port is > 1024 and < 65536)
        {
            Current.TcpPort = port;
            Save();
        }
        else PortBox.Text = Current.TcpPort.ToString();
    }

    // ----- Sistem -----

    private void Tray_Changed(object? sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Current.MinimizeToTray = TrayBox.IsChecked == true;
        Save();
    }

    /// <summary>Kayıt defterine, diske ya da güvenlik duvarına yazan düğmeler demo'da yalnız ileti gösterir.</summary>
    [SupportedOSPlatformGuard("windows")]
    private static bool CanChangeSystem()
    {
        if (!App.Session.IsDemo) return OperatingSystem.IsWindows();
        _ = MessageWindow.ShowAsync("LanBeam", Loc.Get("Str_DemoOnly"));
        return false;
    }

    private async void AutoStart_Changed(object? sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool enabled = AutoStartBox.IsChecked == true;
        try
        {
            if (!CanChangeSystem()) return;
            AutoStartHelper.SetEnabled(enabled, App.ExePath);
            Current.AutoStart = enabled;
            Save();
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync("LanBeam", Loc.Format("Str_AutoStartFailedFormat", ex.Message));
        }
        finally
        {
            _loading = true;
            ShowAutoStart(); // yazılamadıysa kutu eski hâline döner
            _loading = false;
        }
    }

    private void RefreshContextMenuButton()
    {
        bool installed = OperatingSystem.IsWindows() && !App.Session.IsDemo && ExplorerIntegration.IsInstalled();
        ContextMenuButton.Content = Loc.Get(installed ? "Str_RemoveContextMenu" : "Str_AddContextMenu");
    }

    private async void ContextMenu_Click(object? sender, RoutedEventArgs e)
    {
        if (!CanChangeSystem()) return;
        try
        {
            if (ExplorerIntegration.IsInstalled()) ExplorerIntegration.Uninstall();
            else ExplorerIntegration.Install(App.ExePath);
            RefreshContextMenuButton();
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync("LanBeam", Loc.Format("Str_ContextMenuFailedFormat", ex.Message));
        }
    }

    private async void Install_Click(object? sender, RoutedEventArgs e)
    {
        if (!CanChangeSystem()) return;
        try
        {
            bool menu = ExplorerIntegration.IsInstalled();
            string installed = InstallHelper.Install(contextMenuEnabled: menu, autoStartEnabled: AutoStartHelper.IsEnabled());
            RefreshContextMenuButton();

            string body = Loc.Format("Str_InstalledFormat", installed);
            if (menu) body += "\n" + Loc.Get("Str_ContextMenuRedirected");
            if (!InstallHelper.IsRunningFromInstallDir()) body += "\n\n" + Loc.Get("Str_DeleteTempCopy");
            await MessageWindow.ShowAsync(Loc.Get("Str_InstallTitle"), body);
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(Loc.Get("Str_InstallTitle"), Loc.Format("Str_InstallFailedFormat", ex.Message));
        }
    }

    private async void Firewall_Click(object? sender, RoutedEventArgs e)
    {
        if (!CanChangeSystem()) return;
        bool ok = await DiagnosticFixes.AddFirewallRuleAsync();
        await MessageWindow.ShowAsync(Loc.Get("Str_FirewallTitle"), Loc.Get(ok ? "Str_FirewallAdded" : "Str_FirewallFailed"));
    }

    private void Licenses_Click(object? sender, RoutedEventArgs e) => new LicensesWindow().Show();

    // ----- Eşleştirilmiş cihazlar -----

    private void RefreshTrusted()
    {
        TrustedItem[] items = [.. App.Node.TrustedDevices.All().OrderBy(d => d.Name, StringComparer.Create(Loc.Culture, true))
            .Select(d => new TrustedItem(d.DeviceId, d.Name, d.CertFingerprint[..16] + "…"))];
        TrustedList.ItemsSource = items;
        NoTrustedText.IsVisible = items.Length == 0;
    }

    private void RemoveTrusted_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is string deviceId) App.Node.TrustedDevices.Remove(deviceId);
    }
}
