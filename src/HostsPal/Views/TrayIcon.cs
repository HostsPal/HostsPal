using System.Drawing;
using System.Drawing.Imaging;
using HostsPal.Infrastructure;
using WinForms = System.Windows.Forms;

namespace HostsPal.Views;

/// <summary>Icon in the notification area (Windows Forms NotifyIcon).</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _protection;
    private readonly WinForms.ToolStripMenuItem _update;
    private readonly WinForms.ToolStripMenuItem _pause5;
    private readonly WinForms.ToolStripMenuItem _pause60;
    private readonly Icon _onIcon;
    private readonly Icon _offIcon;

    public event Action? OpenRequested;
    public event Action? ToggleRequested;
    public event Action<int>? PauseRequested;
    public event Action? UpdateRequested;
    public event Action? ExitRequested;
    public event Action? AboutRequested;

    public TrayIcon()
    {
        var size = WinForms.SystemInformation.SmallIconSize;
        using (var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/hostspal.ico")).Stream)
            _onIcon = new Icon(stream, size);
        _offIcon = CreateGrayIcon(_onIcon);

        _menu = new WinForms.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        ApplyTheme();
        Theme.Changed += ApplyTheme;
        var header = new WinForms.ToolStripMenuItem($"HostsPal {AppState.Version}") { Enabled = false };
        _protection = new WinForms.ToolStripMenuItem(Loc.T("Tray.Protection"));
        _protection.Click += (_, _) => ToggleRequested?.Invoke();
        _pause5 = new WinForms.ToolStripMenuItem(Loc.T("Pause.5"));
        _pause5.Click += (_, _) => PauseRequested?.Invoke(5);
        _pause60 = new WinForms.ToolStripMenuItem(Loc.T("Pause.60"));
        _pause60.Click += (_, _) => PauseRequested?.Invoke(60);
        var open = new WinForms.ToolStripMenuItem(Loc.T("Tray.Open"));
        open.Font = new Font(open.Font, System.Drawing.FontStyle.Bold);
        open.Click += (_, _) => OpenRequested?.Invoke();
        _update = new WinForms.ToolStripMenuItem(Loc.T("Tray.Update"));
        _update.Click += (_, _) => UpdateRequested?.Invoke();
        var about = new WinForms.ToolStripMenuItem(Loc.T("Tray.About"));
        about.Click += (_, _) => AboutRequested?.Invoke();
        var exit = new WinForms.ToolStripMenuItem(Loc.T("Tray.Exit"));
        exit.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.AddRange(new WinForms.ToolStripItem[]
        {
            header, new WinForms.ToolStripSeparator(), _protection, _pause5, _pause60, new WinForms.ToolStripSeparator(),
            open, _update, new WinForms.ToolStripSeparator(), about, exit
        });

        _icon = new WinForms.NotifyIcon
        {
            Icon = _onIcon,
            Text = "HostsPal",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) OpenRequested?.Invoke(); };
    }

    private void ApplyTheme()
    {
        if (Theme.IsDark) _menu.Renderer = new DarkMenuRenderer();
        else _menu.RenderMode = WinForms.ToolStripRenderMode.ManagerRenderMode;
    }

    /// <summary>Shows the current state in icon, tooltip and menu.</summary>
    public void Update(bool protectionOn, bool busy, string tooltip)
    {
        _icon.Icon = protectionOn ? _onIcon : _offIcon;
        _protection.Checked = protectionOn;
        _protection.Enabled = !busy;
        _pause5.Visible = _pause60.Visible = protectionOn;
        _pause5.Enabled = _pause60.Enabled = !busy;
        _update.Enabled = !busy;
        // Windows shows at most 127 characters
        _icon.Text = tooltip.Length > 127 ? tooltip[..126] + "…" : tooltip;
    }

    public void ShowBalloon(string title, string text, bool warning = false) =>
        _icon.ShowBalloonTip(5000, title, text, warning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);

    /// <summary>Gray logo for "protection off".</summary>
    private static Icon CreateGrayIcon(Icon source)
    {
        using var bmp = source.ToBitmap();
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * data.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                // BGRA → luminance, a bit lighter, 70 % opacity
                int gray = (int)(pixels[i] * 0.114 + pixels[i + 1] * 0.587 + pixels[i + 2] * 0.299);
                gray = Math.Min(255, gray + 40);
                pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)gray;
                pixels[i + 3] = (byte)(pixels[i + 3] * 0.7);
            }
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        var handle = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint handle);

    public void Dispose()
    {
        Theme.Changed -= ApplyTheme;
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _onIcon.Dispose();
        _offIcon.Dispose();
    }
}

/// <summary>Tray menu in the colors of Themes\Dark.xaml.</summary>
internal sealed class DarkMenuRenderer() : WinForms.ToolStripProfessionalRenderer(new Colors())
{
    private static readonly Color Back = Color.FromArgb(0x2F, 0x2F, 0x2F);
    private static readonly Color Hover = Color.FromArgb(0x42, 0x42, 0x42);
    private static readonly Color Line = Color.FromArgb(0x48, 0x48, 0x48);
    private static readonly Color Text = Color.FromArgb(0xF2, 0xF2, 0xF2);
    private static readonly Color Disabled = Color.FromArgb(0x9A, 0x9A, 0x9A);

    protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e) =>
        WinForms.TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.Item.Enabled ? Text : Disabled, e.TextFormat);

    protected override void OnRenderItemCheck(WinForms.ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        using var pen = new Pen(e.Item.Enabled ? Text : Disabled, Math.Max(1.5f, r.Width / 10f));
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(pen,
        [
            new PointF(r.X + r.Width * 0.2f, r.Y + r.Height * 0.52f),
            new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.74f),
            new PointF(r.X + r.Width * 0.82f, r.Y + r.Height * 0.28f)
        ]);
    }

    private sealed class Colors : WinForms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Back;
    }
}
