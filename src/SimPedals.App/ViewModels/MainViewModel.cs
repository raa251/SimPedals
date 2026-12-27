using System.ComponentModel;
using SimPedals.Core.Localization;
using SimPedals.Core.Services;

namespace SimPedals.App.ViewModels;

/// <summary>Hauptfenster: Navigation, Statusleiste, Hinweisbanner. Die Seiten werden von aussen uebergeben.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AppCore _core;
    private PageViewModel? _selectedPage;
    private string _profileText = "";
    private IReadOnlyList<Notice>? _lastNotices;
    private IReadOnlyList<NoticeItem> _notices = Array.Empty<NoticeItem>();
    private bool _languageDirty;

    public MainViewModel(AppCore core, IEnumerable<PageViewModel> pages)
    {
        _core = core;
        Pages = pages.ToList();
        Chips = new[]
        {
            Esp32 = new StatusChip("chip.esp32"),
            Port = new StatusChip("chip.port"),
            Controller = new StatusChip("chip.controller"),
            Hx711 = new StatusChip("chip.hx711"),
            Telemetry = new StatusChip("chip.telemetry"),
        };

        foreach (var page in Pages) page.Selected += OnPageSelected;
        if (Pages.Count > 0) Pages[0].IsSelected = true;

        Loc.Instance.PropertyChanged += OnLocChanged;
        _core.ProfileChanged += OnProfileChanged;
    }

    public IReadOnlyList<PageViewModel> Pages { get; }
    public string VersionText { get; } = "v" + AppVersion.Text;
    public IReadOnlyList<StatusChip> Chips { get; }
    public StatusChip Esp32 { get; }
    public StatusChip Port { get; }
    public StatusChip Controller { get; }
    public StatusChip Hx711 { get; }
    public StatusChip Telemetry { get; }

    /// <summary>Kompakte Pedalanzeige im Kopfbereich, auf jeder Seite sichtbar.</summary>
    public PedalGaugeViewModel Gas { get; } = new("gauge.gas");
    public PedalGaugeViewModel Brake { get; } = new("gauge.brake");
    public PedalGaugeViewModel Clutch { get; } = new("gauge.clutch");

    public PageViewModel? SelectedPage
    {
        get => _selectedPage;
        private set => Set(ref _selectedPage, value);
    }

    /// <summary>Z. B. "Profil: ACC GT3".</summary>
    public string ProfileText
    {
        get => _profileText;
        private set => Set(ref _profileText, value);
    }

    public IReadOnlyList<NoticeItem> Notices
    {
        get => _notices;
        private set
        {
            if (Set(ref _notices, value)) Raise(nameof(HasNotices));
        }
    }

    public bool HasNotices => _notices.Count > 0;

    /// <summary>Ca. 30x pro Sekunde vom UI-Timer aufgerufen.</summary>
    public void Refresh()
    {
        var s = _core.Snapshot;

        if (_languageDirty)
        {
            _languageDirty = false;
            foreach (var chip in Chips) chip.LanguageChanged();
            foreach (var page in Pages) page.OnLanguageChanged();
            Gas.LanguageChanged();
            Brake.LanguageChanged();
            Clutch.LanguageChanged();
            _lastNotices = null;
            Raise(nameof(Pages));
        }

        Esp32.Update(StatusFormatter.Connection(s));
        Port.Update(StatusFormatter.Port(s));
        Controller.Update(StatusFormatter.Controller(s));
        Hx711.Update(StatusFormatter.Hx711(s));
        Telemetry.Update(StatusFormatter.Telemetry(s));
        ProfileText = Loc.Instance.T("profile.active", s.ActiveProfile);

        var live = s.HasPedalData;
        Gas.Update(live, s.GasPercent, "", "", "");
        Brake.Update(live && s.Hx711Ready, s.BrakePercent, "", "", "");
        Clutch.Update(live && s.ClutchPresent && _core.Profiles.Active.ClutchEnabled, s.ClutchPercent, "", "", "");

        if (!ReferenceEquals(s.Notices, _lastNotices))
        {
            _lastNotices = s.Notices;
            Notices = StatusFormatter.Notices(s.Notices);
        }

        SelectedPage?.Refresh(s);
    }

    private void OnPageSelected(PageViewModel page)
    {
        if (ReferenceEquals(page, _selectedPage)) return;
        _selectedPage?.OnHidden();
        foreach (var p in Pages)
            if (!ReferenceEquals(p, page)) p.IsSelected = false;

        SelectedPage = page;
        page.OnShown();
    }

    private void OnProfileChanged()
    {
        foreach (var page in Pages) page.OnProfileChanged();
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Loc.Language)) _languageDirty = true;
    }
}
