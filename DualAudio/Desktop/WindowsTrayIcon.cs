using System.Drawing;
using Forms = System.Windows.Forms;

namespace DualAudio.Desktop;

internal sealed class WindowsTrayIcon : ITrayIcon
{
    private readonly Forms.ContextMenuStrip _menu = new();
    private readonly Forms.ToolStripMenuItem _status = new() { Enabled = false };
    private readonly Forms.ToolStripMenuItem _toggle = new();
    private readonly Forms.NotifyIcon _icon = new();
    private readonly Icon _glyph = new(typeof(WindowsTrayIcon), "DualAudio.ico");

    public event Action<TrayCommand>? Command;

    public WindowsTrayIcon()
    {
        _menu.ShowImageMargin = false;
        _menu.Items.Add(_status);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Открыть", null, (_, _) => Command?.Invoke(TrayCommand.Open));
        _toggle.Click += (_, _) => Command?.Invoke(TrayCommand.ToggleRoute);
        _menu.Items.Add(_toggle);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Выход", null, (_, _) => Command?.Invoke(TrayCommand.Exit));
        _icon.Icon = _glyph;
        _icon.ContextMenuStrip = _menu;
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Command?.Invoke(TrayCommand.Open);
        };
    }

    public void Update(string toggleLabel, bool canToggle, string status)
    {
        _status.Text = status.Replace("&", "&&");
        _toggle.Text = toggleLabel;
        _toggle.Enabled = canToggle;
        string tip = $"DualAudio: {status}";
        // Stay within the legacy NotifyIcon tooltip limit.
        if (tip.Length > 63) tip = tip[..(char.IsHighSurrogate(tip[61]) ? 61 : 62)] + "…";
        _icon.Text = tip;
        _icon.Visible = true;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _glyph.Dispose();
    }
}
