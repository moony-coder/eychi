using System.Drawing;
using System.Windows.Forms;

namespace Eychi.Services;

/// <summary>The small icon next to the clock, paired with an OpenSky night context menu.</summary>
public sealed class Tray : IDisposable
{
    private readonly NotifyIcon _icon;

    private sealed class OpenSkyColors : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(0x10, 0x1C, 0x3A);
        private static readonly Color Border = Color.FromArgb(0x2E, 0x4A, 0x80);
        private static readonly Color Hover = Color.FromArgb(0x17, 0x63, 0xE6);
        private static readonly Color Sep = Color.FromArgb(0x24, 0x3A, 0x68);

        public override Color ToolStripDropDownBackground => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Color.FromArgb(0x66, 0xD7, 0xFF);
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color SeparatorDark => Sep;
        public override Color SeparatorLight => Color.Transparent;
    }

    public Tray(Action show, Action settings, Action privacy, Action pricing, Action welcome, Action folder, Action quit)
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Renderer = new ToolStripProfessionalRenderer(new OpenSkyColors()),
            Font = new Font("Segoe UI", 9.5f),
            Padding = new Padding(4, 6, 4, 6),
            ForeColor = Color.FromArgb(0xFF, 0xFF, 0xFF),
            BackColor = Color.FromArgb(0x10, 0x1C, 0x3A)
        };

        void Item(string text, Action act, bool danger = false)
        {
            var mi = new ToolStripMenuItem(text)
            {
                ForeColor = danger ? Color.FromArgb(0xFF, 0x8D, 0x85) : Color.FromArgb(0xFF, 0xFF, 0xFF),
                Padding = new Padding(8, 4, 16, 4)
            };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }

        Item(Strings.MenuShow, show);
        menu.Items.Add(new ToolStripSeparator());
        Item(Strings.MenuFolder, folder);
        Item(Strings.MenuSettings, settings);
        Item(Strings.MenuPrivacy, privacy);
        Item(Strings.MenuPricing, pricing);
        Item("O‘qituvchi paneli", () => TeacherWindow.Open());
        Item(Strings.MenuWelcome, welcome);
        menu.Items.Add(new ToolStripSeparator());
        Item(Strings.Quit, quit, danger: true);

        _icon = new NotifyIcon
        {
            Icon = MakeIcon(),
            Text = "Eychi — Ctrl + Alt",
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) show(); };
    }

    public void Balloon(string title, string text) => _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.None);

    private static Icon MakeIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Eychi;component/Assets/eychi.ico");
            using var s = System.Windows.Application.GetResourceStream(uri)?.Stream;
            if (s != null) return new Icon(s, 32, 32);
        }
        catch { /* fall back to a drawn OpenSky emblem */ }
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var sky = new SolidBrush(Color.FromArgb(0x17, 0x63, 0xE6));
            g.FillEllipse(sky, 3, 3, 26, 26);
            using var core = new SolidBrush(Color.FromArgb(0x0A, 0x14, 0x2C));
            g.FillEllipse(core, 11, 11, 10, 10);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }
}
