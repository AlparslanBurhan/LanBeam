using System.Collections.ObjectModel;
using LanBeam.Core.Network;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;

namespace LanBeam.Ui.ViewModels;

/// <param name="Detail">Bu yolda görünen cihazlar ve bu bilgisayarın adresi.</param>
/// <param name="Adapter">İşletim sistemindeki bağdaştırıcı adı; ipucunda gösterilir.</param>
public sealed record LinkRow(LinkKind Kind, string KindText, string Detail, string Speed, string Adapter);

public sealed record DiagnosticStep(string Number, string Text);

public sealed class DiagnosticRow
{
    public DiagnosticRow(DiagnosticItem item)
    {
        Item = item;
        // Core bazı değerleri ham bit/sn verebilir; eksik değer metni bozmasın.
        object[] args = [.. Enumerable.Range(0, 4).Select(i =>
            i >= item.Args.Count || item.Args[i].Length == 0 ? Loc.Get("Str_Unknown")
            : long.TryParse(item.Args[i], out long bits) && bits >= 1_000_000 ? Format.LinkSpeed(bits)
            : item.Args[i])];

        Title = Loc.Has($"Str_Diag_{item.Code}_Title") ? Loc.Format($"Str_Diag_{item.Code}_Title", args) : item.Code;
        string body = Loc.Has($"Str_Diag_{item.Code}_Body")
            ? Loc.Format($"Str_Diag_{item.Code}_Body", args) : string.Join(", ", item.Args);

        var steps = new List<DiagnosticStep>();
        var intro = new List<string>();
        foreach (string line in body.Split('\n'))
        {
            if (line.Length > 3 && char.IsAsciiDigit(line[0]) && line[1] == '.')
                steps.Add(new DiagnosticStep(line[..1], line[3..]));
            else
                intro.Add(line);
        }
        Intro = string.Join("\n", intro);
        Steps = steps;
    }

    public DiagnosticItem Item { get; }
    public string Title { get; }
    public string Intro { get; }
    public bool HasIntro => Intro.Length > 0;
    public IReadOnlyList<DiagnosticStep> Steps { get; }
    public string SeverityText => Loc.Get($"Str_Severity_{Item.Severity}");
    public bool IsOk => Item.Severity == DiagnosticSeverity.Ok;
    public bool IsInfo => Item.Severity == DiagnosticSeverity.Info;
    public bool IsWarning => Item.Severity == DiagnosticSeverity.Warning;
    public bool IsProblem => Item.Severity == DiagnosticSeverity.Problem;
    public bool HasFix => Item.Fix != DiagnosticFix.None;
    public string FixText => HasFix ? Loc.Get($"Str_Fix_{Item.Fix}") : "";
}

/// <summary>Bağlantılar ekranı: çalışan arayüzler, yol modu ve sorun giderme.</summary>
public sealed class LinksViewModel(MainViewModel main) : ObservableObject
{
    private bool _checking, _troubleshooting;
    private string _status = "";
    private IReadOnlyList<DiagnosticItem> _items = [];
    private CancellationTokenSource? _run;

    public ObservableCollection<LinkRow> Links { get; } = [];
    public ObservableCollection<DiagnosticRow> Results { get; } = [];
    /// <summary>Sorun giderme açıldı; açılana kadar sayfada yalnız düğmesi durur.</summary>
    public bool IsTroubleshooting { get => _troubleshooting; private set { Set(ref _troubleshooting, value); OnPropertyChanged(nameof(CheckText)); } }
    public string CheckText => Loc.Get(IsTroubleshooting ? "Str_RunCheck" : "Str_OpenTroubleshoot");
    public bool NoLinks => Links.Count == 0;

    public bool IsChecking { get => _checking; private set { Set(ref _checking, value); OnPropertyChanged(nameof(CanCheck)); } }
    public bool CanCheck => !IsChecking;
    public string Status { get => _status; private set { Set(ref _status, value); OnPropertyChanged(nameof(HasStatus)); } }
    public bool HasStatus => Status.Length > 0;

    public bool IsAuto { get => main.PathMode == PathMode.Auto; set { if (value) main.PathMode = PathMode.Auto; } }
    public bool IsFastestOnly { get => main.PathMode == PathMode.FastestOnly; set { if (value) main.PathMode = PathMode.FastestOnly; } }
    public bool IsCombined { get => main.PathMode == PathMode.Combined; set { if (value) main.PathMode = PathMode.Combined; } }

    public void Refresh()
    {
        Links.ReplaceWith([.. main.Session.Links
            .OrderBy(l => l.Kind switch { LinkKind.Usb4 => 0, LinkKind.Virtual => 2, _ => 1 })
            .ThenByDescending(l => l.SpeedBitsPerSecond)
            .Select(l =>
            {
                string[] names = [.. main.Devices
                    .Where(d => d.Paths.Any(p => p.Local.InterfaceId == l.InterfaceId)).Select(d => d.Name)];
                return new LinkRow(l.Kind, Format.LinkName(l.Kind),
                    $"{(names.Length > 0 ? string.Join(", ", names) : Loc.Get("Str_LinkSeesNone"))} · {l.Address}",
                    Format.LinkSpeed(l.SpeedBitsPerSecond),
                    l.Description.Length == 0 || l.Description == l.Name ? l.Name : $"{l.Name} · {l.Description}");
            })]);
        OnPropertyChanged(nameof(NoLinks));
        OnPropertyChanged(nameof(IsAuto));
        OnPropertyChanged(nameof(IsFastestOnly));
        OnPropertyChanged(nameof(IsCombined));
    }

    public void RefreshTexts()
    {
        Refresh();
        OnPropertyChanged(nameof(CheckText));
        if (IsTroubleshooting && !IsChecking) ShowResults();
    }

    public async Task CheckAsync()
    {
        _run?.Cancel();
        var run = _run = new CancellationTokenSource();
        IsTroubleshooting = true;
        IsChecking = true;
        Status = Loc.Get("Str_Checking");
        try
        {
            IReadOnlyList<DiagnosticItem> items = await main.Session.DiagnoseAsync(run.Token);
            if (run != _run) return;
            _items = items;
            ShowResults();
        }
        catch (OperationCanceledException) when (run != _run) { }
        catch (Exception ex)
        {
            Results.Clear();
            Status = Loc.Format("Str_CheckFailedFormat", ex.Message);
        }
        finally
        {
            if (run == _run) IsChecking = false;
        }
    }

    private void ShowResults()
    {
        Results.Clear();
        foreach (DiagnosticItem item in _items) Results.Add(new DiagnosticRow(item));
        Status = _items.Count == 0 ? Loc.Get("Str_NothingFound") : "";
    }
}
