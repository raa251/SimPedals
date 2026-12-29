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
    private TrayIcon? _tray;
    private MainWindow? _window;
    private EventWaitHandle? _showRequest;
    private RegisteredWaitHandle? _showWait;
    private bool _exiting;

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
        // Ein zweiter Start (z. B. Desktop-Verknuepfung) holt das Fenster der laufenden Instanz nach vorne.
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SimPedals.Show");
        if (!isFirst)
        {
            _showRequest.Set();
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
            _window = window;
            _tray = new TrayIcon(ShowWindow, ExitApplication);
            window.Closing += OnWindowClosing;
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showRequest,
                (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);

            // Im Hintergrund starten: nur das Tray-Symbol, ohne Fenster
            if (!_core.Settings.StartMinimized) window.Show();
            else if (!_core.Settings.CloseToTray)
            {
                window.WindowState = WindowState.Minimized;
                window.Show();
            }
        }
        catch (Exception ex)
        {
            _core?.Log.Error("Start fehlgeschlagen", ex);
            MessageBox.Show("SimPedals konnte nicht gestartet werden:\n\n" + ex.Message, "SimPedals", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void ShowWindow()
    {
        if (_window == null || _exiting) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting || _core is not { Settings.CloseToTray: true }) return;
        e.Cancel = true;
        _window?.Hide();
        _tray?.ShowHintOnce();
    }

    private void ExitApplication()
    {
        _exiting = true;
        Shutdown();
    }

    /// <summary>Abmelden/Herunterfahren darf nicht am Tray-Verhalten haengen bleiben.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _exiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _showRequest?.Dispose();
        _tray?.Dispose();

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
