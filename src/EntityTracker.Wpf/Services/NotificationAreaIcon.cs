using EntityTracker.Application.Diagnostics;
using Microsoft.Extensions.Logging;

using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace EntityTracker.Wpf.Services;

/// <summary>What the notification area icon's menu items do. Set up by the app, which owns the window.</summary>
public sealed record NotificationAreaActions(
    Action Open,
    Func<Task> SyncNow,
    Func<Task> OpenProjectDashboard,
    Func<Task> OpenOverview,
    Func<Task> OpenSettings,
    Func<Task> OpenHelp,
    Func<Task<UpdateCheckOutcome>> CheckForUpdates,
    Func<Task> InstallUpdate,
    Action OpenDataFolder,
    Action OpenLogFolder,
    Action Exit);

/// <summary>
/// EntityTracker's icon in the notification area (the hidden icons by the clock), shown while the Settings ›
/// General notification area choice is on. Clicking it opens the window; right-clicking it shows a menu in the
/// app's light or dark colours. This is the only place WinForms is used: WPF has no notification area icon.
/// </summary>
public sealed class NotificationAreaIcon : IDisposable
{
    private static readonly ILogger Logger = AppLogging.CreateLogger<NotificationAreaIcon>();
    private const string IconUri = "pack://application:,,,/Assets/v2/EntityTracker.ico";

    private readonly Func<NotificationAreaStatus> _readStatus;
    private readonly NotificationAreaActions _actions;
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _lastSynced;
    private readonly Forms.ToolStripMenuItem _syncNow;
    private readonly Forms.ToolStripMenuItem _projectDashboard;
    private readonly Forms.ToolStripMenuItem _overview;
    private readonly Forms.ToolStripMenuItem _update;
    private readonly Forms.ToolStripMenuItem _exit;
    private Drawing.Icon? _iconImage;
    private readonly Drawing.Icon _plainIcon;
    // The icon with the update dot, made the first time an update is waiting.
    private Drawing.Icon? _badgedIcon;
    private NotificationAreaMenuState? _state;
    private UpdateCheckState _updateCheck = UpdateCheckState.Idle;
    // Check for updates keeps the menu open, so Install update can be chosen as soon as the check finds one.
    private bool _keepOpen;
    private bool _disposed;

    public NotificationAreaIcon(Func<NotificationAreaStatus> readStatus, NotificationAreaActions actions, bool dark)
    {
        ArgumentNullException.ThrowIfNull(readStatus);
        ArgumentNullException.ThrowIfNull(actions);
        _readStatus = readStatus;
        _actions = actions;

        _menu = new Forms.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false };
        _lastSynced = new Forms.ToolStripMenuItem { Enabled = false, Padding = new Forms.Padding(0, 3, 0, 3) };
        _syncNow = Item(NotificationAreaMenuModel.SyncNowText, () => Run(_actions.SyncNow, "Sync now"));
        _projectDashboard = Item(NotificationAreaMenuModel.ProjectDashboardText,
            () => Run(_actions.OpenProjectDashboard, "Project dashboard"));
        _overview = Item(NotificationAreaMenuModel.OverviewText, () => Run(_actions.OpenOverview, "Overview"));
        _update = Item(NotificationAreaMenuModel.CheckForUpdatesText, OnUpdateClicked);
        _exit = Item(NotificationAreaMenuModel.ExitText, _actions.Exit);
        Forms.ToolStripMenuItem open = Item(NotificationAreaMenuModel.OpenText, _actions.Open);
        open.Font = new Drawing.Font(_menu.Font, Drawing.FontStyle.Bold);
        _menu.Items.AddRange(
        [
            open,
            new Forms.ToolStripSeparator(),
            _lastSynced,
            _syncNow,
            new Forms.ToolStripSeparator(),
            _projectDashboard,
            _overview,
            Item(NotificationAreaMenuModel.SettingsText, () => Run(_actions.OpenSettings, "Settings")),
            Item(NotificationAreaMenuModel.HelpText, () => Run(_actions.OpenHelp, "Help")),
            new Forms.ToolStripSeparator(),
            _update,
            Item(NotificationAreaMenuModel.OpenDataFolderText, _actions.OpenDataFolder),
            Item(NotificationAreaMenuModel.OpenLogFolderText, _actions.OpenLogFolder),
            new Forms.ToolStripSeparator(),
            _exit
        ]);
        _menu.Opening += (_, _) => Refresh();
        _menu.ItemClicked += (_, e) => _keepOpen = e.ClickedItem == _update && _state?.HasUpdate != true;
        _menu.Closing += (_, e) =>
        {
            if (e.CloseReason == Forms.ToolStripDropDownCloseReason.ItemClicked && _keepOpen) e.Cancel = true;
            _keepOpen = false;
        };
        _menu.Closed += (_, _) =>
        {
            // The check's result is said while the menu is open; the next time, the item offers a new check.
            if (_updateCheck != UpdateCheckState.Checking) _updateCheck = UpdateCheckState.Idle;
        };
        ApplyTheme(dark);

        _plainIcon = LoadIcon();
        _icon = new Forms.NotifyIcon { ContextMenuStrip = _menu, Icon = _plainIcon, Text = "EntityTracker" };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _actions.Open();
        };
        _icon.BalloonTipClicked += (_, _) => _actions.Open();
    }

    /// <summary>Whether the icon is in the notification area.</summary>
    public bool IsVisible
    {
        get => _icon.Visible;
        set
        {
            if (_disposed || _icon.Visible == value) return;
            if (value) Refresh();
            _icon.Visible = value;
            Logger.LogInformation("The notification area icon is {State}.", value ? "shown" : "removed");
        }
    }

    /// <summary>Gives the menu the light or dark colours, to match the app.</summary>
    public void ApplyTheme(bool dark)
    {
        NotificationAreaMenuPalette palette = NotificationAreaMenuPalette.For(dark);
        _menu.Renderer = new MenuRenderer(palette);
        _menu.BackColor = ToColor(palette.Background);
        _menu.ForeColor = ToColor(palette.Text);
    }

    /// <summary>Reads the app's state again, for the tooltip and the menu's labels.</summary>
    public void Refresh() => Refresh(DateTimeOffset.UtcNow, TimeZoneInfo.Local);

    /// <summary>
    /// Draws the menu as it looks open, with the item at <paramref name="highlightedIndex"/> under the mouse, as a
    /// PNG: for the README screenshots, which can't open a real notification area menu. Nothing is shown.
    /// </summary>
    internal byte[] RenderMenuPng(DateTimeOffset now, TimeZoneInfo zone, int highlightedIndex)
    {
        Refresh(now, zone);
        _menu.CreateControl();
        _menu.PerformLayout();
        _menu.Size = _menu.GetPreferredSize(Drawing.Size.Empty);
        if (_menu.Items[highlightedIndex] is Forms.ToolStripMenuItem highlighted) highlighted.Select();
        using Drawing.Bitmap bitmap = new(_menu.Width, _menu.Height);
        _menu.DrawToBitmap(bitmap, new Drawing.Rectangle(0, 0, _menu.Width, _menu.Height));
        using System.IO.MemoryStream png = new();
        bitmap.Save(png, Drawing.Imaging.ImageFormat.Png);
        return png.ToArray();
    }

    private void Refresh(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (_disposed) return;
        NotificationAreaMenuState state = _state = NotificationAreaMenuModel.Build(_readStatus(), now, zone, _updateCheck);
        _icon.Text = state.ToolTip;
        _lastSynced.Text = state.LastSyncedText;
        _syncNow.Enabled = state.CanSyncNow;
        _projectDashboard.Enabled = state.CanOpenProjectDashboard;
        _overview.Enabled = state.CanOpenOverview;
        _exit.Text = state.ExitText;
        _update.Text = state.UpdateText;
        _update.Enabled = state.CanUseUpdate;
        ShowUpdateBadge(state.HasUpdate);
    }

    /// <summary>
    /// Installs a known update (in the window, which checks for open edits), or checks for one while the menu
    /// stays open: the item says it is checking, then that an update can be installed, or the result.
    /// </summary>
    private async void OnUpdateClicked()
    {
        if (_state?.HasUpdate == true)
        {
            Run(_actions.InstallUpdate, "Install update");
            return;
        }
        _updateCheck = UpdateCheckState.Checking;
        Refresh();
        UpdateCheckOutcome outcome;
        try
        {
            outcome = await _actions.CheckForUpdates();
        }
        catch (Exception error)
        {
            Logger.LogError(error, "The notification area menu's update check failed.");
            outcome = UpdateCheckOutcome.Failed;
        }
        _updateCheck = _menu.Visible ? NotificationAreaMenuModel.StateAfter(outcome) : UpdateCheckState.Idle;
        Refresh();
    }

    /// <summary>Shows a Windows notice from the icon; clicking it opens the window.</summary>
    public void ShowNotice(string title, string message)
    {
        if (_disposed || !_icon.Visible) return;
        _icon.ShowBalloonTip(5000, title, message, Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Hidden first, so Windows doesn't keep a dead icon until the mouse passes over it.
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _iconImage?.Dispose();
        _badgedIcon?.Dispose();
    }

    /// <summary>
    /// Puts the update dot on the icon while an update is waiting, as the sidebar's Settings has one: the same
    /// colour, at the icon's lower right.
    /// </summary>
    private void ShowUpdateBadge(bool show)
    {
        Drawing.Icon wanted = show ? _badgedIcon ??= CreateBadgedIcon(_plainIcon) : _plainIcon;
        if (!ReferenceEquals(_icon.Icon, wanted)) _icon.Icon = wanted;
    }

    /// <summary>The icon with a dot at its lower right, set off from the icon by a transparent ring.</summary>
    internal static Drawing.Icon CreateBadgedIcon(Drawing.Icon plain)
    {
        using Drawing.Bitmap bitmap = plain.ToBitmap();
        int size = Math.Min(bitmap.Width, bitmap.Height);
        float dot = size * 0.4f;
        float ring = Math.Max(1f, size / 16f);
        Drawing.RectangleF dotBounds = new(bitmap.Width - dot, bitmap.Height - dot, dot, dot);
        using (Drawing.Graphics graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            graphics.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceCopy;
            using Drawing.SolidBrush clear = new(Drawing.Color.Transparent);
            graphics.FillEllipse(clear, Drawing.RectangleF.Inflate(dotBounds, ring, ring));
            graphics.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceOver;
            using Drawing.SolidBrush fill = new(ToColor(EntityTracker.Theme.ColorScheme.App.Notification.Success));
            graphics.FillEllipse(fill, dotBounds);
        }
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Drawing.Icon borrowed = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    private static Forms.ToolStripMenuItem Item(string text, Action onClick)
    {
        Forms.ToolStripMenuItem item = new(text) { Padding = new Forms.Padding(0, 3, 0, 3) };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static async void Run(Func<Task> action, string name)
    {
        try
        {
            await action();
        }
        catch (Exception error)
        {
            Logger.LogError(error, "The notification area menu's {Item} failed.", name);
        }
    }

    private Drawing.Icon LoadIcon()
    {
        try
        {
            using System.IO.Stream stream = System.Windows.Application.GetResourceStream(new Uri(IconUri))?.Stream
                ?? throw new System.IO.IOException("The icon resource is missing.");
            _iconImage = new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
            return _iconImage;
        }
        catch (Exception exception) when (exception is System.IO.IOException or ArgumentException or InvalidOperationException or UriFormatException)
        {
            Logger.LogWarning(exception, "The notification area icon could not be read; the Windows default is used.");
            return Drawing.SystemIcons.Application;
        }
    }

    private static Drawing.Color ToColor(string hex) =>
        Drawing.ColorTranslator.FromHtml(hex);

    /// <summary>Draws the menu in the palette's colours, including text on disabled items.</summary>
    private sealed class MenuRenderer(NotificationAreaMenuPalette palette)
        : Forms.ToolStripProfessionalRenderer(new MenuColors(palette))
    {
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = ToColor(e.Item.Enabled ? palette.Text : palette.DisabledText);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            // A disabled item, such as Last synced, is information: it doesn't light up under the mouse.
            if (!e.Item.Enabled || !e.Item.Selected) return;
            Drawing.Rectangle bounds = new(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            using Drawing.SolidBrush hover = new(ToColor(palette.Hover));
            using Drawing.Drawing2D.GraphicsPath shape = RoundedRectangle(bounds, 4);
            Drawing.Drawing2D.SmoothingMode smoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillPath(hover, shape);
            e.Graphics.SmoothingMode = smoothing;
        }

        private static Drawing.Drawing2D.GraphicsPath RoundedRectangle(Drawing.Rectangle bounds, int radius)
        {
            int diameter = radius * 2;
            Drawing.Drawing2D.GraphicsPath path = new();
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private sealed class MenuColors(NotificationAreaMenuPalette palette) : Forms.ProfessionalColorTable
    {
        private readonly Drawing.Color _background = ToColor(palette.Background);
        private readonly Drawing.Color _hover = ToColor(palette.Hover);
        private readonly Drawing.Color _separator = ToColor(palette.Separator);
        private readonly Drawing.Color _border = ToColor(palette.Border);

        public override Drawing.Color ToolStripDropDownBackground => _background;
        public override Drawing.Color ImageMarginGradientBegin => _background;
        public override Drawing.Color ImageMarginGradientMiddle => _background;
        public override Drawing.Color ImageMarginGradientEnd => _background;
        public override Drawing.Color MenuBorder => _border;
        public override Drawing.Color MenuItemBorder => _hover;
        public override Drawing.Color MenuItemSelected => _hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => _hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => _hover;
        public override Drawing.Color SeparatorDark => _separator;
        public override Drawing.Color SeparatorLight => _background;
    }
}
