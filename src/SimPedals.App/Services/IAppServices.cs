namespace SimPedals.App.Services;

/// <summary>
/// Alles, was die ViewModels von der Windows-Oberflaeche brauchen (Dialoge, Dateiauswahl, Theme, Autostart).
/// Die Implementierung <c>WpfAppServices</c> liegt getrennt; so bleiben die ViewModels testbar und WPF-frei.
/// </summary>
public interface IAppServices
{
    bool Confirm(string title, string message);
    void ShowMessage(string title, string message);

    /// <summary>Einzeiliger Texteingabedialog. null = abgebrochen.</summary>
    string? Prompt(string title, string label, string initial);

    /// <param name="filter">Windows-Dateifilter, z. B. "Profil (*.json)|*.json".</param>
    string? PickOpenFile(string filter);
    string? PickSaveFile(string filter, string defaultName);

    void OpenFolder(string path);

    /// <summary>Oeffnet die Windows-Systemsteuerung "Gamecontroller" (joy.cpl).</summary>
    void OpenGameControllerPanel();

    void ApplyTheme(bool dark);
    void SetStartWithWindows(bool enabled);
}
