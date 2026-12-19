using System.Drawing;
using System.Windows.Forms;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;

namespace TinyVoice.App.Services;

/// <summary>
/// Manages the Windows notification area (system tray) icon and quick context menu.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _dictateItem;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _modelsSubMenu;
    private readonly ToolStripMenuItem _soundToggleItem;
    private bool _disposed;

    public event EventHandler? ToggleDictationRequested;
    public event EventHandler? OpenMainWindowRequested;
    public event EventHandler? OpenModelsRequested;
    public event EventHandler<string>? SwitchModelRequested;
    public event EventHandler? ToggleSoundCuesRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _menu = new ContextMenuStrip();

        _statusItem = new ToolStripMenuItem($"TinyVoice {AppVersionInfo.Display} — Ready") { Enabled = false };
        _dictateItem = new ToolStripMenuItem("Start Dictation", null, (_, _) => ToggleDictationRequested?.Invoke(this, EventArgs.Empty));
        _modelsSubMenu = new ToolStripMenuItem("Switch Model");
        _soundToggleItem = new ToolStripMenuItem("Sound Cues", null, (_, _) => ToggleSoundCuesRequested?.Invoke(this, EventArgs.Empty))
        {
            CheckOnClick = false
        };

        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_dictateItem);
        _menu.Items.Add(_modelsSubMenu);
        _menu.Items.Add(new ToolStripMenuItem("Manage Models…", null, (_, _) => OpenModelsRequested?.Invoke(this, EventArgs.Empty)));
        _menu.Items.Add(_soundToggleItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Open TinyVoice", null, (_, _) => OpenMainWindowRequested?.Invoke(this, EventArgs.Empty)));
        _menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty)));

        _notifyIcon = new NotifyIcon
        {
            Text = $"TinyVoice {AppVersionInfo.Display} — Offline Voice Typing",
            Icon = LoadAppIcon(),
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateState(DictationState state, string statusText, bool soundCuesEnabled)
    {
        _statusItem.Text = statusText.Length > 60 ? statusText[..60] + "…" : statusText;
        _dictateItem.Text = state == DictationState.Listening ? "Stop Dictation" : "Start Dictation";
        _dictateItem.Enabled = state is DictationState.Idle or DictationState.Listening or DictationState.Error;
        _soundToggleItem.Checked = soundCuesEnabled;

        var tooltip = state switch
        {
            DictationState.Listening => "TinyVoice — Listening…",
            DictationState.Finalizing => "TinyVoice — Finalizing…",
            DictationState.LoadingModel => "TinyVoice — Loading model…",
            DictationState.NoModel => "TinyVoice — No model installed",
            _ => "TinyVoice — Ready"
        };
        _notifyIcon.Text = tooltip;
    }

    public void UpdateInstalledModels(IReadOnlyList<(string Id, string Name, bool IsActive)> models)
    {
        _modelsSubMenu.DropDownItems.Clear();
        if (models.Count == 0)
        {
            _modelsSubMenu.DropDownItems.Add(new ToolStripMenuItem("(No models downloaded)") { Enabled = false });
            return;
        }

        foreach (var (id, name, isActive) in models)
        {
            var capturedId = id;
            var item = new ToolStripMenuItem(name, null, (_, _) => SwitchModelRequested?.Invoke(this, capturedId))
            {
                Checked = isActive
            };
            _modelsSubMenu.DropDownItems.Add(item);
        }
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        _notifyIcon.ShowBalloonTip(3000, title, message, icon);
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(new Uri("Assets/app.ico", UriKind.Relative));
            if (streamInfo?.Stream is not null)
            {
                return new Icon(streamInfo.Stream);
            }
        }
        catch
        {
            // Fallback to system icon if resource isn't embedded
        }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }
}
