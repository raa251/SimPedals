using System.Drawing;
using System.Runtime.InteropServices;
using SimPedals.Core.Localization;
using Forms = System.Windows.Forms;

namespace SimPedals.App.Wpf;

/// <summary>Symbol im Infobereich (Systemtray) mit "Oeffnen" und "Beenden".</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Icon _image;
    private bool _hintShown;

    public TrayIcon(Action open, Action exit)
    {
        var openItem = new Forms.ToolStripMenuItem();
        openItem.Click += (_, _) => open();
        openItem.Font = new Font(openItem.Font, FontStyle.Bold);
        var exitItem = new Forms.ToolStripMenuItem();
        exitItem.Click += (_, _) => exit();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(openItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);
        // Texte erst beim Oeffnen setzen, damit ein Sprachwechsel wirkt
        menu.Opening += (_, _) => SetTexts();

        _image = CreateImage();
        _icon = new Forms.NotifyIcon { Icon = _image, Text = "SimPedals", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) open();
        };
        SetTexts();

        void SetTexts()
        {
            openItem.Text = Loc.Instance.T("tray.open");
            exitItem.Text = Loc.Instance.T("tray.exit");
        }
    }

    /// <summary>Einmal pro Programmlauf darauf hinweisen, dass die Anwendung weiterlaeuft.</summary>
    public void ShowHintOnce()
    {
        if (_hintShown) return;
        _hintShown = true;
        _icon.ShowBalloonTip(3000, "SimPedals", Loc.Instance.T("tray.hint"), Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        var handle = _image.Handle;
        _image.Dispose();
        DestroyIcon(handle);
    }

    /// <summary>Drei Pedalbalken (Kupplung, Bremse, Gas), zur Laufzeit gezeichnet.</summary>
    private static Icon CreateImage()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.FromArgb(24, 26, 32));
            g.FillRectangle(Brushes.DodgerBlue, 4, 14, 6, 14);
            g.FillRectangle(Brushes.OrangeRed, 13, 4, 6, 24);
            g.FillRectangle(Brushes.LimeGreen, 22, 10, 6, 18);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
