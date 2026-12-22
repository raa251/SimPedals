using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using SimPedals.App.Services;
using SimPedals.Core.Localization;

namespace SimPedals.App.Wpf;

/// <summary>Windows-Implementierung der Dialoge und Systemfunktionen.</summary>
public sealed class WpfAppServices : IAppServices
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SimPedals";

    private static Window? Owner => Application.Current?.MainWindow;

    public bool Confirm(string title, string message) =>
        Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void ShowMessage(string title, string message) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } owner
            ? MessageBox.Show(owner, message, title, buttons, image)
            : MessageBox.Show(message, title, buttons, image);

    public string? Prompt(string title, string label, string initial)
    {
        var dialog = new PromptWindow(title, label, initial) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    public string? PickOpenFile(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        return (Owner is { } o ? dialog.ShowDialog(o) : dialog.ShowDialog()) == true ? dialog.FileName : null;
    }

    public string? PickSaveFile(string filter, string defaultName)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = defaultName, OverwritePrompt = true };
        return (Owner is { } o ? dialog.ShowDialog(o) : dialog.ShowDialog()) == true ? dialog.FileName : null;
    }

    public void OpenFolder(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // Explorer nicht startbar: ignorieren
        }
    }

    public void OpenGameControllerPanel()
    {
        try
        {
            Process.Start(new ProcessStartInfo("control.exe", "joy.cpl") { UseShellExecute = true });
        }
        catch
        {
            // ignorieren
        }
    }

    public void ApplyTheme(bool dark)
    {
        var uri = new Uri($"/SimPedals;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative);
        var merged = Application.Current.Resources.MergedDictionaries;
        var dictionary = new ResourceDictionary { Source = uri };
        if (merged.Count > 0) merged[0] = dictionary;
        else merged.Add(dictionary);
    }

    public void SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) key.SetValue(RunValue, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Registry nicht schreibbar (Richtlinie): Einstellung wirkt dann nicht
        }
    }
}

/// <summary>Kleiner Texteingabedialog (ohne XAML).</summary>
internal sealed class PromptWindow : Window
{
    private readonly TextBox _box = new();

    public PromptWindow(string title, string label, string initial)
    {
        Title = title;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        _box.Text = initial;
        panel.Children.Add(_box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 84 };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = Loc.Instance.T("common.cancel"), IsCancel = true, MinWidth = 84, Margin = new Thickness(0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    public string Value => _box.Text.Trim();
}
