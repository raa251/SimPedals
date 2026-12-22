using System.Windows;
using System.Windows.Threading;
using SimPedals.App.ViewModels;

namespace SimPedals.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _timer;
    private int _errors;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        // Die Oberflaeche liest nur den fertigen Snapshot (30 Hz); die Echtzeitschleife laeuft auf einem eigenen Thread.
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) =>
        {
            try
            {
                _vm.Refresh();
            }
            catch
            {
                // Die ersten Fehler an den globalen Handler (Protokoll) weiterreichen, danach still weiterlaufen,
                // damit ein dauerhafter Anzeigefehler das Protokoll nicht mit 30 Eintraegen pro Sekunde flutet.
                if (++_errors <= 3) throw;
            }
        };
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }
}
