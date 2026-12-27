using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Eychi.Controls;
using Eychi.Models;
using Eychi.Services;

namespace Eychi;

/// <summary>Primary OpenSky workspace window: live sky backdrop, unified animated sidebar, chat, embedded teacher panel, and hosted pages.</summary>
public sealed class HomeWindow : ShellWindow
{
    private readonly MainWindow _core;
    private readonly SkyHost _sky;
    private readonly StackPanel _feed = new() { MaxWidth = 740, Margin = new Thickness(0, 18, 0, 28) };
    private readonly StackPanel _past = new(), _hero = new() { MaxWidth = 740, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _input;
    private readonly Grid _chat = new();
    private readonly Border _teacherHost = new() { Visibility = Visibility.Collapsed };
    private readonly TeacherPanel _teacher;
    private readonly Border _settingsHost = new() { Visibility = Visibility.Collapsed };
    private SettingsWindow? _settings;
    private readonly Border _pageHost = new() { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
    private PricingWindow? _pricing;
    private UIElement? _pricingView;
    private WelcomeWindow? _welcome;
    private Border? _status;
    private TextBlock? _statusTitle, _statusBody;
    private Border? _statusDot;
    private readonly RadioButton _navChat, _navTeacher, _navPricing, _navSettings;
    private readonly Dictionary<string, RadioButton> _skyPills = new();
    private readonly Border _composerBorder;
    private bool _syncingNav, _syncingSky;
    private string _currentView = "chat";
    private string _currentSettingsTab = "general";
    private string _lastPastSig = "\0";

    private static App? EychiApp => Application.Current as App;
    private Brush Res(string key) => (Brush)FindResource(key);
    private Style St(string key) => (Style)FindResource(key);
    private FontFamily IconFont => (FontFamily)FindResource("IconFont");

    private TextBlock Text(string s, double size, string brushKey = "InkBrush", FontWeight? weight = null)
    {
        var t = new TextBlock
        {
            Text = s,
            FontSize = size,
            Foreground = Res(brushKey),
            TextWrapping = TextWrapping.Wrap
        };
        if (weight is { } w) t.FontWeight = w;
        return t;
    }

    private Border BrandMark(double size)
    {
        var frame = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x1B, 0x3D)),
            BorderBrush = Res("LineStrongBrush"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        var img = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Eychi;component/Assets/eychi.png")),
            Stretch = Stretch.UniformToFill
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        frame.Child = img;
        return frame;
    }

    private StackPanel IconLabel(string glyph, string label, string iconBrushKey = "DimBrush", double glyphSize = 14.5)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = glyphSize,
            Foreground = Res(iconBrushKey),
            Width = label.Length > 0 ? 22 : double.NaN,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (label.Length > 0)
            row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private StackPanel CapabilityTile(string glyph, string title, string example)
    {
        var badge = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(11),
            Background = Res("AccentSoftBrush"),
            BorderBrush = Res("AccentBorderBrush"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = 17,
                Foreground = Res("AccentTextBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var box = new StackPanel();
        box.Children.Add(badge);
        var head = Text(title, 15, "InkBrush", FontWeights.SemiBold);
        head.Margin = new Thickness(0, 14, 0, 5);
        box.Children.Add(head);
        var body = Text(example, 13, "DimBrush");
        body.LineHeight = 19;
        box.Children.Add(body);
        return box;
    }

    private Button MakeButton(object content, Action act, string styleKey, string? a11yName = null)
    {
        var b = new Button { Content = content, Style = St(styleKey) };
        if (string.IsNullOrEmpty(a11yName) && content is StackPanel sp)
            a11yName = string.Join(" ", sp.Children.OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t) && t.Any(char.IsLetterOrDigit)));
        if (!string.IsNullOrEmpty(a11yName))
            System.Windows.Automation.AutomationProperties.SetName(b, a11yName);
        b.Click += (_, _) => act();
        return b;
    }

    private RadioButton MakeNav(string glyph, string label, Action onPick)
    {
        var rb = new RadioButton
        {
            Style = St("NavItem"),
            GroupName = "mainnav",
            Content = IconLabel(glyph, label)
        };
        System.Windows.Automation.AutomationProperties.SetName(rb, label);
        rb.Checked += (_, _) => { if (!_syncingNav) onPick(); };
        return rb;
    }

    private void SelectNav(RadioButton? active)
    {
        _syncingNav = true;
        foreach (var rb in new[] { _navChat, _navTeacher, _navPricing, _navSettings })
            rb.IsChecked = rb == active;
        _syncingNav = false;
    }

    public HomeWindow(MainWindow core)
    {
        _core = core;
        Title = "Eychi";
        Width = 1160;
        Height = 760;
        MinWidth = 820;
        MinHeight = 560;
        WindowState = WindowState.Maximized;

        _input = new TextBox
        {
            FontSize = 15,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Res("InkBrush"),
            CaretBrush = Res("AccentTextBrush"),
            SelectionBrush = Res("SelectionBrush"),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 132,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // GPU-cached OpenSky layers: switching scenes crossfades Opacity only (zero CPU OnRender lag)
        _sky = new SkyHost();
        _sky.Register("night", SkyScene.NightMountains, 0.20);
        _sky.Register("space", SkyScene.DeepSpace, 0.10);
        _sky.Register("twilight", SkyScene.TwilightPeaks, 0.26);
        _sky.Register("clouds", SkyScene.CloudSummit, 0.26);
        Grid.SetColumnSpan(_sky, 2);
        root.Children.Add(_sky);

        var scrim = new Border { Background = Res("AmbientScrimBrush"), IsHitTestVisible = false };
        Grid.SetColumnSpan(scrim, 2);
        root.Children.Add(scrim);

        // ───────────── Left Sidebar ─────────────
        var side = new DockPanel { Margin = new Thickness(14, 18, 14, 14) };

        var top = new StackPanel();
        var brandRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 6, 16), VerticalAlignment = VerticalAlignment.Center };
        brandRow.Children.Add(BrandMark(28));
        var brandText = Text("Eychi", 18.5, "InkBrush", FontWeights.SemiBold);
        brandText.Margin = new Thickness(10, 0, 8, 0);
        brandText.VerticalAlignment = VerticalAlignment.Center;
        brandRow.Children.Add(brandText);
        var betaBadge = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = Res("AccentSoftBrush"),
            BorderBrush = Res("AccentBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Text("Beta", 10.5, "AccentTextBrush", FontWeights.SemiBold)
        };
        brandRow.Children.Add(betaBadge);
        top.Children.Add(brandRow);

        var newBtn = MakeButton(IconLabel("\uE710", "Yangi vazifa", "OnLightBrush", 13.5), NewTask, "PrimaryButton", "Yangi vazifa");
        newBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        newBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
        newBtn.Padding = new Thickness(14, 9, 14, 9);
        newBtn.MinHeight = 38;
        top.Children.Add(newBtn);

        // Unified primary navigation with one shared sliding frosted-glass pill
        var navHost = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        var navPill = new Border { Style = St("SlidingPill") };
        var mainNav = new StackPanel();
        _navChat = MakeNav("\uE8BD", "Chat", ShowChat);
        _navTeacher = MakeNav("\uE7BE", "O‘qituvchi paneli", () => OpenTeacher(0));
        _navPricing = MakeNav("\uE8C7", "Tariflar", OpenPricing);
        _navSettings = MakeNav("\uE713", "Sozlamalar", () => OpenSettings(_currentSettingsTab));
        mainNav.Children.Add(_navChat);
        mainNav.Children.Add(_navTeacher);
        mainNav.Children.Add(_navPricing);
        mainNav.Children.Add(_navSettings);
        navHost.Children.Add(navPill);
        navHost.Children.Add(mainNav);
        Motion.AttachSlidingPill(navHost, mainNav, navPill);
        top.Children.Add(navHost);

        var recentLabel = Text("SO‘NGGI VAZIFALAR", 11, "MutedBrush", FontWeights.SemiBold);
        recentLabel.Margin = new Thickness(10, 18, 0, 6);
        top.Children.Add(recentLabel);
        DockPanel.SetDock(top, Dock.Top);
        side.Children.Add(top);

        // Bottom utility actions (Doska removed from visible UI; remains available in background)
        var bottomActions = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        bottomActions.Children.Add(new Border { Height = 1, Background = Res("LineBrush"), Margin = new Thickness(6, 0, 6, 8) });
        var reportBtn = MakeButton(IconLabel("\uE8C8", "Xatolik hisoboti", "MutedBrush"), CopyReport, "SidebarRow", "Xatolik hisoboti");
        reportBtn.Foreground = Res("MutedBrush");
        bottomActions.Children.Add(reportBtn);
        DockPanel.SetDock(bottomActions, Dock.Bottom);
        side.Children.Add(bottomActions);

        side.Children.Add(new ScrollViewer { Content = _past, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

        var sidebarBorder = new Border
        {
            Background = Res("SidebarBrush"),
            BorderBrush = Res("LineBrush"),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = side
        };
        Grid.SetColumn(sidebarBorder, 0);
        root.Children.Add(sidebarBorder);

        // ───────────── Main Content Pane ─────────────
        var main = new Grid();
        Grid.SetColumn(main, 1);
        root.Children.Add(main);

        _chat.Margin = new Thickness(36, 16, 36, 26);
        _chat.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _chat.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _chat.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top-right quick sky scene switcher pill bar on Chat canvas
        var sceneStrip = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromArgb(0x70, 0x07, 0x10, 0x26)),
            BorderBrush = Res("LineBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 4, 0, 0),
            Margin = new Thickness(0, 0, 0, 4)
        };
        var sceneRow = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in new[]
        {
            ("auto", "Avto"),
            ("night", "Tog‘"),
            ("space", "Kosmos"),
            ("twilight", "Shafaq"),
            ("clouds", "Bulut")
        })
        {
            var pill = new RadioButton
            {
                Style = St("ScenePill"),
                GroupName = "homesky",
                Content = label,
                Tag = id,
                FontSize = 11.5,
                Padding = new Thickness(10, 4.5, 10, 4.5),
                Margin = new Thickness(0, 0, 4, 4)
            };
            pill.Checked += (_, _) =>
            {
                if (_syncingSky) return;
                SetSkyTheme(id);
            };
            _skyPills[id] = pill;
            sceneRow.Children.Add(pill);
        }
        sceneStrip.Child = sceneRow;
        Grid.SetRow(sceneStrip, 0);
        _chat.Children.Add(sceneStrip);

        var scroll = new ScrollViewer
        {
            Content = _feed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
            Padding = new Thickness(0, 4, 0, 8)
        };
        Grid.SetRow(scroll, 1);
        _chat.Children.Add(scroll);

        // Empty-state Hero
        var heroMark = BrandMark(44);
        heroMark.HorizontalAlignment = HorizontalAlignment.Left;
        heroMark.Margin = new Thickness(0, 0, 0, 18);
        _hero.Children.Add(heroMark);

        var hello = Text("Bugun nima qilamiz?", 38, "InkBrush", FontWeights.SemiBold);
        hello.Margin = new Thickness(0, 0, 0, 8);
        _hero.Children.Add(hello);

        var sub = Text("Yozing yoki ayting. Muhim amaldan oldin doim so‘rayman.", 15.5, "DimBrush");
        sub.Margin = new Thickness(0, 0, 0, 26);
        _hero.Children.Add(sub);

        var tiles = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 0) };
        foreach (var (glyph, title, idea) in new[]
        {
            ("\uE8A5", "Test va hujjat", "3-sinf uchun 10 ta savolli test yarat"),
            ("\uE80A", "Jadval", "Excel’da baholar jadvali tuz"),
            ("\uE774", "Internet", "YouTube’da Ronaldo qidirib, birinchi videoni och")
        })
        {
            var tile = MakeButton(CapabilityTile(glyph, title, idea), () => Fill(idea), "TileButton", $"{title}: {idea}");
            tile.Margin = new Thickness(6, 0, 6, 0);
            tile.MinHeight = 148;
            tiles.Children.Add(tile);
        }
        _hero.Children.Add(tiles);

        // OpenSky light keycaps (deep navy OnLightBrush ink)
        var cueRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
        cueRow.Children.Add(new Border { Style = St("Keycap"), Padding = new Thickness(9, 3.5, 9, 3.5), Child = Text("Ctrl", 11.5, "OnLightBrush", FontWeights.SemiBold) });
        var plus = Text("+", 12, "MutedBrush");
        plus.Margin = new Thickness(6, 0, 6, 0);
        plus.VerticalAlignment = VerticalAlignment.Center;
        cueRow.Children.Add(plus);
        cueRow.Children.Add(new Border { Style = St("Keycap"), Padding = new Thickness(9, 3.5, 9, 3.5), Child = Text("Alt", 11.5, "OnLightBrush", FontWeights.SemiBold) });
        var cueText = Text("Ovozli suhbat · Esc: to‘xtatish", 12.5, "DimBrush");
        cueText.Margin = new Thickness(12, 0, 0, 0);
        cueText.VerticalAlignment = VerticalAlignment.Center;
        cueRow.Children.Add(cueText);
        _hero.Children.Add(cueRow);

        Grid.SetRow(_hero, 1);
        _chat.Children.Add(_hero);

        // Floating OpenSky Composer
        var hint = Text("Vazifani yozing…", 15, "MutedBrush");
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(2, 0, 0, 0);
        hint.IsHitTestVisible = false;
        _input.TextChanged += (_, _) => hint.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Grid { VerticalAlignment = VerticalAlignment.Center };
        field.Children.Add(hint);
        field.Children.Add(_input);

        var mic = MakeButton(IconLabel("\uE720", "Ovoz", "InkBrush", 13.5), _core.Listen, "GhostButton", "Ovoz");
        var stop = MakeButton("To‘xtatish", _core.StopTask, "DangerButton", "To‘xtatish");
        var send = MakeButton("Bajarish", Run, "PrimaryButton", "Bajarish");
        stop.Visibility = Visibility.Collapsed;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var b in new[] { mic, stop, send })
        {
            b.Margin = new Thickness(8, 0, 0, 0);
            b.MinHeight = 36;
            b.Padding = new Thickness(16, 7, 16, 7);
            buttons.Children.Add(b);
        }

        var bar = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(field);

        _composerBorder = new Border
        {
            Child = bar,
            MaxWidth = 740,
            Background = Res("FloatingSurfaceBrush"),
            BorderBrush = Res("GlassEdgeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(22, 10, 10, 10),
            Effect = (Effect)FindResource("ComposerShadow")
        };
        _input.GotKeyboardFocus += (_, _) => _composerBorder.BorderBrush = Res("AccentBorderBrush");
        _input.LostKeyboardFocus += (_, _) => _composerBorder.BorderBrush = Res("GlassEdgeBrush");
        Grid.SetRow(_composerBorder, 2);
        _chat.Children.Add(_composerBorder);

        // Embedded Teacher Panel (zero pop-up window!)
        _teacher = new TeacherPanel
        {
            RunPrompt = prompt =>
            {
                ShowChat();
                _core.RunTask(prompt);
            }
        };
        _teacherHost.Child = _teacher;

        main.Children.Add(_chat);
        main.Children.Add(_teacherHost);
        main.Children.Add(_settingsHost);
        main.Children.Add(_pageHost);

        _pageHost.CommandBindings.Add(new CommandBinding(ApplicationCommands.Close, (_, e) => { ShowChat(); e.Handled = true; }));
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_teacherHost.Visibility == Visibility.Visible && _teacher.IsInStage)
            {
                _teacher.GoBack();
                e.Handled = true;
            }
            else if (_chat.Visibility != Visibility.Visible)
            {
                ShowChat();
                e.Handled = true;
            }
        };

        Content = root;
        _input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                Run();
            }
        };

        void OnFeed(EychiState s, string title, string detail)
        {
            mic.Content = s == EychiState.Listening
                ? IconLabel("\uE71A", "Tugatish", "ListeningBrush", 12)
                : IconLabel("\uE720", "Ovoz", "InkBrush", 13.5);

            bool busy = s is EychiState.Thinking or EychiState.Working or EychiState.Approval;
            stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            send.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;

            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(detail)) return;

            if (_status == null)
            {
                _statusDot = new Border
                {
                    Width = 8,
                    Height = 8,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                _statusTitle = Text("", 13.5, "InkBrush", FontWeights.SemiBold);
                _statusBody = Text("", 14, "DimBrush");
                _statusBody.LineHeight = 21;
                _statusBody.Margin = new Thickness(0, 6, 0, 0);

                var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                head.Children.Add(_statusDot);
                head.Children.Add(_statusTitle);

                var stack = new StackPanel();
                stack.Children.Add(head);
                stack.Children.Add(_statusBody);

                _status = new Border
                {
                    Child = stack,
                    Background = Res("PanelBrush"),
                    BorderBrush = Res("CardEdgeBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(16, 16, 16, 6),
                    Padding = new Thickness(18, 14, 18, 14),
                    Margin = new Thickness(0, 0, 0, 14),
                    MaxWidth = 640,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                _feed.Children.Add(_status);
                Motion.Reveal(_status, 10, 200);
                _hero.Visibility = Visibility.Collapsed;
            }

            _statusTitle!.Text = string.IsNullOrWhiteSpace(title) ? "Eychi" : title;
            _statusBody!.Text = detail;
            _statusBody.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
            _statusBody.Foreground = Res(s == EychiState.Done ? "InkBrush" : "DimBrush");

            (_status.Background, _status.BorderBrush, _statusDot!.Background) = s switch
            {
                EychiState.Done     => (Res("SuccessSoftBrush"), Res("SuccessBorderBrush"), Res("SuccessBrush")),
                EychiState.Error    => (Res("DangerSoftBrush"), Res("DangerBorderBrush"), Res("DangerBrush")),
                EychiState.Stopped  => (Res("WarnSoftBrush"), Res("WarnBorderBrush"), Res("WarnBrush")),
                EychiState.Approval => (Res("WarnSoftBrush"), Res("WarnBorderBrush"), Res("WarnBrush")),
                _                   => (Res("PanelBrush"), Res("CardEdgeBrush"), Res("AccentTextBrush"))
            };

            if (!busy) _status = null;
            scroll.ScrollToEnd();
            ShowPast();
        }

        void OnHeard(string t) { Bubble(t); scroll.ScrollToEnd(); }
        _core.Feed += OnFeed;
        _core.Heard += OnHeard;
        Closed += (_, _) => { _core.Feed -= OnFeed; _core.Heard -= OnHeard; _teacher.StopTimer(); };
        Activated += (_, _) => _core.Yield();

        SelectNav(_navChat);
        ApplySkyTheme(EychiApp?.Settings.SkyTheme ?? "auto", animate: false);
        Loaded += (_, _) => { ShowPast(); _input.Focus(); };
    }

    // ───────────── OpenSky Theme Orchestration ─────────────

    public void SetSkyTheme(string themeId)
    {
        if (EychiApp is { } app)
        {
            app.Settings.SkyTheme = themeId;
            app.Settings.Save();
        }
        ApplySkyTheme(themeId, animate: true);
        _settings?.SyncSkySelection(themeId);
    }

    public void ApplySkyTheme(string? id, bool animate = true)
    {
        var key = (id ?? "auto").ToLowerInvariant();
        if (key is not ("auto" or "night" or "space" or "twilight" or "clouds")) key = "auto";

        _syncingSky = true;
        foreach (var (k, pill) in _skyPills) pill.IsChecked = k == key;
        _syncingSky = false;

        var sceneKey = ResolveSceneKey(key);
        _sky.Show(sceneKey, animate, ms: 220);
    }

    /// <summary>Instant GPU-cached sky switch (useful for initial startup and offscreen renders).</summary>
    public void SetSkyImmediate(SkyScene scene, double dimmer = 0.24, string? pillKey = null)
    {
        var key = scene switch
        {
            SkyScene.DeepSpace     => "space",
            SkyScene.TwilightPeaks => "twilight",
            SkyScene.CloudSummit   => "clouds",
            _                      => "night"
        };
        _sky.Show(key, animate: false);
        if (pillKey != null)
        {
            _syncingSky = true;
            foreach (var (k, pill) in _skyPills) pill.IsChecked = k == pillKey;
            _syncingSky = false;
        }
    }

    private string ResolveSceneKey(string themeKey) => themeKey switch
    {
        "night"    => "night",
        "space"    => "space",
        "twilight" => "twilight",
        "clouds"   => "clouds",
        _ => _currentView switch
        {
            "teacher"  => "twilight",
            "pricing"  => "clouds",
            "settings" => _currentSettingsTab is "privacy" or "about" ? "space" : "night",
            _          => "night",
        }
    };

    // ───────────── Navigation & View Switching ─────────────

    private void Fill(string t) { ShowChat(); _input.Text = t; _input.CaretIndex = t.Length; _input.Focus(); }

    public void ShowChat()
    {
        bool changed = _currentView != "chat" || _chat.Visibility != Visibility.Visible;
        _currentView = "chat";
        _teacher.StopTimer();
        SelectNav(_navChat);
        if (!changed) return;

        _teacherHost.Visibility = Visibility.Collapsed;
        _settingsHost.Visibility = Visibility.Collapsed;
        _pageHost.Visibility = Visibility.Collapsed;
        _chat.Visibility = Visibility.Visible;
        ApplySkyTheme(EychiApp?.Settings.SkyTheme ?? "auto", animate: true);
        Motion.Reveal(_chat, 6, 175);
    }

    public void OpenTeacher(int minutes = 0)
    {
        bool changed = _currentView != "teacher" || _teacherHost.Visibility != Visibility.Visible;
        _currentView = "teacher";
        _chat.Visibility = Visibility.Collapsed;
        _settingsHost.Visibility = Visibility.Collapsed;
        _pageHost.Visibility = Visibility.Collapsed;
        _teacherHost.Visibility = Visibility.Visible;
        SelectNav(_navTeacher);
        if (changed) ApplySkyTheme(EychiApp?.Settings.SkyTheme ?? "auto", animate: true);
        if (minutes > 0) _teacher.StartTimer(minutes);
        else _teacher.ResetView(animate: !changed);
        if (changed) Motion.Reveal(_teacherHost, 6, 175);
    }

    /// <summary>Pricing and Welcome are written as windows, hosted seamlessly inside this shell.</summary>
    private void ShowPage(UIElement view, RadioButton? activeNav, string viewName)
    {
        bool changed = _currentView != viewName || _pageHost.Visibility != Visibility.Visible || !ReferenceEquals(_pageHost.Child, view);
        _currentView = viewName;
        _teacher.StopTimer();
        SelectNav(activeNav);
        if (!changed) return;

        Flatten(view);
        _pageHost.Child = view;
        _chat.Visibility = Visibility.Collapsed;
        _teacherHost.Visibility = Visibility.Collapsed;
        _settingsHost.Visibility = Visibility.Collapsed;
        _pageHost.Visibility = Visibility.Visible;
        ApplySkyTheme(EychiApp?.Settings.SkyTheme ?? "auto", animate: true);
        Motion.Reveal(_pageHost, 6, 175);
    }

    public void OpenPricing()
    {
        if (_pricing == null)
        {
            _pricing = new PricingWindow();
            _pricing.SetHosted(true);
            var view = (UIElement)_pricing.Content;
            _pricing.Content = null;
            _pricingView = view;
        }
        ShowPage(_pricingView!, _navPricing, "pricing");
    }

    public void OpenWelcome()
    {
        _welcome = new WelcomeWindow();
        _welcome.Finished = ShowChat;
        if (_welcome.FindName("Backdrop") is SkyHost host) host.CornerRadius = 0;
        var view = (UIElement)_welcome.Content;
        _welcome.Content = null;
        ShowPage(view, null, "welcome");
    }

    private static void Flatten(UIElement view)
    {
        if (view is Grid g) g.Margin = new Thickness(0);
        var card = (Style)Application.Current.FindResource("WindowCard");
        foreach (var b in Borders(view))
        {
            if (b.Style == card)
            {
                b.Style = null;
                b.Background = Brushes.Transparent;
                b.BorderThickness = new Thickness(0);
                b.CornerRadius = new CornerRadius(0);
                b.Effect = null;
            }
            else if (b.CornerRadius is { TopLeft: 20, BottomLeft: 20, TopRight: 0 } or { TopLeft: 26, BottomLeft: 26, TopRight: 0 })
            {
                b.CornerRadius = new CornerRadius(0);
            }
        }
    }

    private static IEnumerable<Border> Borders(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Border b) yield return b;
            foreach (var inner in Borders(child)) yield return inner;
        }
    }

    private void NewTask()
    {
        if (_core.Busy) return;
        bool wasInChat = _currentView == "chat" && _chat.Visibility == Visibility.Visible;
        bool hadConversation = _feed.Children.Count > 0 || _hero.Visibility != Visibility.Visible;
        bool hadText = _input.Text.Length > 0;

        _core.NewTask();
        if (hadConversation)
        {
            _feed.Children.Clear();
            _status = null;
            _hero.Visibility = Visibility.Visible;
        }
        if (hadText) _input.Clear();

        if (!wasInChat)
        {
            ShowChat();
        }
        else if (hadConversation)
        {
            // Keep chrome, sky, and composer rock-steady; only glide the fresh hero in cleanly.
            Motion.Reveal(_hero, 6, 175);
        }
        _input.Focus();
    }

    public void OpenSettings(string page)
    {
        if (_settings == null)
        {
            _settings = new SettingsWindow();
            _settings.SetHosted(true);
            _settings.TabChanged += tab =>
            {
                _currentSettingsTab = tab;
                if (_currentView == "settings")
                    ApplySkyTheme(EychiApp?.Settings.SkyTheme ?? "auto", animate: true);
            };
            _settings.SkyThemePicked += themeId => SetSkyTheme(themeId);
            var view = (UIElement)_settings.Content;
            _settings.Content = null;
            Flatten(view);
            _settingsHost.Child = view;
            _settingsHost.CommandBindings.Add(new CommandBinding(ApplicationCommands.Close, (_, e) => { ShowChat(); e.Handled = true; }));
        }
        bool changed = _currentView != "settings" || _settingsHost.Visibility != Visibility.Visible;
        _currentView = "settings";
        _currentSettingsTab = page;
        _teacher.StopTimer();
        SelectNav(_navSettings);
        _settings.GoTo(page, animate: !changed);
        if (changed)
        {
            _chat.Visibility = Visibility.Collapsed;
            _teacherHost.Visibility = Visibility.Collapsed;
            _pageHost.Visibility = Visibility.Collapsed;
            _settingsHost.Visibility = Visibility.Visible;
            ApplySkyTheme(EychiApp?.Settings.SkyTheme ?? "auto", animate: true);
            Motion.Reveal(_settingsHost, 6, 175);
        }
        _ = _settings.Refresh();
    }

    private void Bubble(string t)
    {
        ShowChat();
        _hero.Visibility = Visibility.Collapsed;
        var mine = new Border
        {
            Child = Text(t, 14.5, "InkBrush"),
            Background = Res("AccentSoftBrush"),
            BorderBrush = Res("AccentBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18, 18, 6, 18),
            Padding = new Thickness(16, 11, 16, 11),
            Margin = new Thickness(0, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 540
        };
        _feed.Children.Add(mine);
        Motion.Reveal(mine, 10, 190);
    }

    private void Run()
    {
        var t = _input.Text.Trim();
        if (t.Length == 0 || _core.Busy) return;
        _input.Clear();
        _status = null;
        Bubble(t);
        _core.RunTask(t);
    }

    private void ShowPast()
    {
        var sig = string.Join("\u0001", _core.History.Items.Select(h => $"{h.WhenUtc.Ticks}|{h.Outcome}|{h.Text}"));
        if (sig == _lastPastSig) return;
        _lastPastSig = sig;
        _past.Children.Clear();
        foreach (var h in _core.History.Items)
        {
            var dotColor = h.Outcome == Strings.OutcomeDone ? "SuccessBrush"
                         : h.Outcome == Strings.OutcomeError ? "DangerBrush"
                         : h.Outcome == Strings.OutcomeStopped ? "WarnBrush"
                         : "MutedBrush";

            var rowPanel = new Grid();
            rowPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var dot = new Ellipse
            {
                Width = 5.5,
                Height = 5.5,
                Fill = Res(dotColor),
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(dot, 0);
            rowPanel.Children.Add(dot);

            var label = new TextBlock
            {
                Text = h.Text,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(label, 1);
            rowPanel.Children.Add(label);

            var row = MakeButton(rowPanel, () => Fill(h.Text), "SidebarRow", h.Text);
            row.Padding = new Thickness(10, 7, 10, 7);
            row.FontWeight = FontWeights.Normal;
            row.ToolTip = $"{h.WhenUtc.ToLocalTime():dd.MM HH:mm}  ·  {h.Outcome}";
            _past.Children.Add(row);
        }
    }

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(Diagnostics.Report());
            MessageBox.Show("Hisobot nusxalandi. Ctrl+V bilan qo‘ying. Yuborishdan oldin o‘qib chiqing.", "Eychi");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show("Nusxalab bo‘lmadi. logs.bat ni ishga tushiring.", "Eychi");
        }
    }
}
