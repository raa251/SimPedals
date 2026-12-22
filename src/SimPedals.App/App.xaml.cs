using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using SimPedals.App.ViewModels;
using SimPedals.App.Wpf;
using SimPedals.Core.Logging;
using SimPedals.Core.Services;

namespace SimPedals.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private AppCore? _core;
    private int _unhandledCount;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Zahlen/Datum in Eingabefeldern nach den Windows-Regionseinstellungen (z. B. Komma als Dezimaltrenner)
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            _core?.Log.Error("Unbehandelte Ausnahme", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _core?.Log.Error("Unbeobachtete Task-Ausnahme", args.Exception);
            args.SetObserved();
        };

        // Zwei Instanzen wuerden um COM-Port und vJoy-Geraet konkurrieren.
        _singleInstance = new Mutex(true, @"Local\SimPedals.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("SimPedals läuft bereits.\nSimPedals is already running.", "SimPedals", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        try
        {
            var ui = new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher);
            _core = new AppCore(uiContext: ui);
            _core.Start();

            var services = new WpfAppServices();
            services.ApplyTheme(_core.Settings.DarkTheme);
            services.SetStartWithWindows(_core.Settings.StartWithWindows);

            var main = new MainViewModel(_core, PageFactory.Create(_core, services));
            var window = new MainWindow(main);
            if (_core.Settings.StartMinimized) window.WindowState = WindowState.Minimized;
            window.Show();
        }
        catch (Exception ex)
        {
            _core?.Log.Error("Start fehlgeschlagen", ex);
            MessageBox.Show("SimPedals konnte nicht gestartet werden:\n\n" + ex.Message, "SimPedals", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _core?.Dispose(); }
        catch { /* Beenden darf nicht scheitern */ }

        try { _singleInstance?.ReleaseMutex(); }
        catch { /* Mutex gehoert evtl. nicht diesem Thread */ }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Die Pedale muessen auch nach einem Oberflaechenfehler weiterlaufen: protokollieren, einmal melden, weitermachen.</summary>
    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        _core?.Log.Error("Fehler in der Oberfläche", e.Exception);
        e.Handled = true;
        if (++_unhandledCount == 1)
        {
            MessageBox.Show("Ein Fehler ist aufgetreten (Details im Fehlerprotokoll):\n\n" + e.Exception.Message,
                "SimPedals", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
