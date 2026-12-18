using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CellPilot.Helpers;
using CellPilot.Models;

namespace CellPilot.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _showHideItem;
    private readonly ToolStripMenuItem _taskbarModeItem;
    private readonly ToolStripMenuItem _miniModeItem;
    private readonly ToolStripMenuItem _expandItem;
    private readonly ToolStripMenuItem _profilesMenu;
    private readonly ToolStripMenuItem _optimizerItem;
    private readonly ToolStripMenuItem _alwaysOnTopItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _setupItem;
    private readonly ToolStripMenuItem _exitItem;

    private Icon? _currentIcon;
    private int _lastBars = -1;
    private ConnectionHealth _lastHealth = (ConnectionHealth)(-1);
    private bool _lastUnread;

    public event Action? ToggleVisibilityRequested;
    public event Action<bool>? TaskbarModeToggled;
    public event Action<bool>? MiniModeToggled;
    public event Action? ToggleExpandRequested;
    public event Action<RadioProfile>? ProfileSelected;
    public event Action? OptimizerRequested;
    public event Action<bool>? AlwaysOnTopToggled;
    public event Action<bool>? PauseToggled;
    public event Action? SetupRequested;
    public event Action? ExitRequested;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public TrayIconService()
    {
        _showHideItem = new ToolStripMenuItem("Show / Hide Widget", null, (_, _) => ToggleVisibilityRequested?.Invoke());
        _taskbarModeItem = new ToolStripMenuItem("Taskbar Mode (Left Pill)") { CheckOnClick = true, Checked = false };
        _taskbarModeItem.Click += (_, _) => TaskbarModeToggled?.Invoke(_taskbarModeItem.Checked);

        _miniModeItem = new ToolStripMenuItem("Mini Mode (Dynamic Island)") { CheckOnClick = true, Checked = false };
        _miniModeItem.Click += (_, _) => MiniModeToggled?.Invoke(_miniModeItem.Checked);

        _expandItem = new ToolStripMenuItem("Expand / Collapse Details", null, (_, _) => ToggleExpandRequested?.Invoke());
        _profilesMenu = new ToolStripMenuItem("Switch Profile");
        _optimizerItem = new ToolStripMenuItem("Auto-Optimize Bands & PCI...", null, (_, _) => OptimizerRequested?.Invoke());

        _alwaysOnTopItem = new ToolStripMenuItem("Always on Top") { CheckOnClick = true, Checked = true };
        _alwaysOnTopItem.Click += (_, _) => AlwaysOnTopToggled?.Invoke(_alwaysOnTopItem.Checked);

        _pauseItem = new ToolStripMenuItem("Pause Polling") { CheckOnClick = true, Checked = false };
        _pauseItem.Click += (_, _) => PauseToggled?.Invoke(_pauseItem.Checked);

        _setupItem = new ToolStripMenuItem("Modem Connection...", null, (_, _) => SetupRequested?.Invoke());
        _exitItem = new ToolStripMenuItem("Exit", null, (_, _) => ExitRequested?.Invoke());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_showHideItem);
        menu.Items.Add(_taskbarModeItem);
        menu.Items.Add(_expandItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_profilesMenu);
        menu.Items.Add(_optimizerItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_alwaysOnTopItem);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(_setupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Text = "CellPilot — Connecting...",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ToggleVisibilityRequested?.Invoke();
        };

        UpdateIcon(0, ConnectionHealth.Connecting, hasUnreadSms: false);
    }

    public void UpdateProfilesMenu(IReadOnlyList<RadioProfile> profiles, string? activeProfileId)
    {
        _profilesMenu.DropDownItems.Clear();
        foreach (var profile in profiles)
        {
            var captured = profile;
            var item = new ToolStripMenuItem(profile.DisplayTitle)
            {
                Checked = string.Equals(profile.Id, activeProfileId, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => ProfileSelected?.Invoke(captured);
            _profilesMenu.DropDownItems.Add(item);
        }
    }

    public void UpdateMenuLocalization(bool isPersian, bool alwaysOnTop, bool isPaused, bool isMiniMode = false, bool isTaskbarMode = false)
    {
        _alwaysOnTopItem.Checked = alwaysOnTop;
        _pauseItem.Checked = isPaused;
        _miniModeItem.Checked = isMiniMode;
        _taskbarModeItem.Checked = isTaskbarMode;

        if (isPersian)
        {
            _showHideItem.Text = "نمایش / مخفی کردن ویجت";
            _taskbarModeItem.Text = "حالت تسک‌بار (Taskbar Pill)";
            _miniModeItem.Text = "حالت کپسول مینی (Dynamic Island)";
            _expandItem.Text = "باز / بسته کردن جزئیات";
            _profilesMenu.Text = "تغییر پروفایل شبکه";
            _optimizerItem.Text = "بهینه‌سازی خودکار باند و PCI...";
            _alwaysOnTopItem.Text = "همیشه روی پنجره‌ها (Always on Top)";
            _pauseItem.Text = "توقف موقت دریافت اطلاعات";
            _setupItem.Text = "تنظیمات اتصال مودم...";
            _exitItem.Text = "خروج";
        }
        else
        {
            _showHideItem.Text = "Show / Hide Widget";
            _taskbarModeItem.Text = "Taskbar Mode (Left Pill)";
            _miniModeItem.Text = "Mini Mode (Dynamic Island)";
            _expandItem.Text = "Expand / Collapse Details";
            _profilesMenu.Text = "Switch Radio Profile";
            _optimizerItem.Text = "Auto-Optimize Bands & PCI...";
            _alwaysOnTopItem.Text = "Always on Top";
            _pauseItem.Text = "Pause Polling";
            _setupItem.Text = "Modem Connection...";
            _exitItem.Text = "Exit";
        }
    }

    public void UpdateFromSnapshot(ModemSnapshot s)
    {
        UpdateIcon(s.SignalBars, s.Health, s.SmsUnread > 0);

        string tip = s.Health == ConnectionHealth.Online
            ? $"CellPilot {s.NetworkType} • ↓{FormatHelper.FormatSpeed(s.DownloadBytesPerSec)} ↑{FormatHelper.FormatSpeed(s.UploadBytesPerSec)}\nRSRP {s.LteRsrp} | Ping {(s.PingMs.HasValue ? s.PingMs + "ms" : "—")}"
            : $"CellPilot — {s.Health}";

        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    public void ShowNotification(string title, string message, bool isWarning = false)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(4500, title, message, isWarning ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
        catch { }
    }

    private void UpdateIcon(int bars, ConnectionHealth health, bool hasUnreadSms)
    {
        if (bars == _lastBars && health == _lastHealth && hasUnreadSms == _lastUnread)
            return;

        _lastBars = bars;
        _lastHealth = health;
        _lastUnread = hasUnreadSms;

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(235, 24, 28, 38));
            using var bgPath = CreateRoundedRect(new Rectangle(1, 1, 30, 30), 7);
            g.FillPath(bgBrush, bgPath);

            Color activeColor = health switch
            {
                ConnectionHealth.Online => bars >= 3 ? Color.FromArgb(45, 212, 191) : Color.FromArgb(251, 191, 36),
                ConnectionHealth.SessionConflict => Color.FromArgb(251, 191, 36),
                ConnectionHealth.Offline => Color.FromArgb(248, 113, 113),
                _ => Color.FromArgb(96, 165, 250)
            };

            Color dimColor = Color.FromArgb(80, 148, 163, 184);
            int activeCount = health == ConnectionHealth.Online ? Math.Clamp((int)Math.Ceiling(bars * 4.0 / 5.0), 1, 4) : 0;
            int[] heights = { 6, 11, 16, 21 };
            for (int i = 0; i < 4; i++)
            {
                int x = 5 + i * 6;
                int h = heights[i];
                int y = 26 - h;
                using var barBrush = new SolidBrush(i < activeCount ? activeColor : dimColor);
                g.FillRectangle(barBrush, x, y, 4, h);
            }

            if (hasUnreadSms)
            {
                using var smsBrush = new SolidBrush(Color.FromArgb(244, 63, 94));
                g.FillEllipse(smsBrush, 4, 4, 7, 7);
            }
        }

        IntPtr hIcon = bmp.GetHicon();
        var newIcon = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);

        var old = _currentIcon;
        _currentIcon = newIcon;
        _notifyIcon.Icon = newIcon;
        old?.Dispose();
    }

    private static GraphicsPath CreateRoundedRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentIcon?.Dispose();
    }
}
