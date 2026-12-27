using System.Windows;
using System.Windows.Controls;
using SimPedals.App.ViewModels;

namespace SimPedals.App.Views;

public partial class ScopeView : UserControl
{
    private ScopeViewModel? _vm;

    public ScopeView()
    {
        InitializeComponent();
        Chart.Viewer = Scroller;
        Axis.Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0);
        Scroller.ScrollChanged += (_, _) => Chart.InvalidateVisual();
        Loaded += (_, _) => Attach(DataContext as ScopeViewModel);
        Unloaded += (_, _) => Attach(null);
        DataContextChanged += (_, _) => { if (IsLoaded) Attach(DataContext as ScopeViewModel); };
    }

    private void Attach(ScopeViewModel? vm)
    {
        if (_vm != null) _vm.Invalidated -= Redraw;
        _vm = vm;
        Chart.Model = vm;
        Axis.Model = vm;
        if (vm == null) return;
        vm.Invalidated += Redraw;
        Redraw();
    }

    private void Redraw()
    {
        Chart.Redraw();
        Axis.InvalidateVisual();
    }
}
