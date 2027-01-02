using SimPedals.App.Services;
using SimPedals.App.ViewModels;
using SimPedals.Core.Services;

namespace SimPedals.App;

/// <summary>Baut die Seiten der Hauptnavigation in der angezeigten Reihenfolge.</summary>
public static class PageFactory
{
    public static IReadOnlyList<PageViewModel> Create(AppCore core, IAppServices services)
    {
        return new PageViewModel[]
        {
            new DashboardViewModel(core),
            new CalibrationViewModel(core, services),
            new MotorsViewModel(core),
            new TelemetryViewModel(core),
            new ControllerViewModel(core, services),
            new ScopeViewModel(core, services),
            new StatisticsViewModel(core, services),
            new ProfilesViewModel(core, services),
            new SettingsViewModel(core, services),
        };
    }
}
