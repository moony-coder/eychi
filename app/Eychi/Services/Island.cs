using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Eychi.Controls;

namespace Eychi.Services;

/// <summary>
/// Eychi's floating OpenSky Dynamic Island indicator (top-center) and result card (top-right).
/// Neither ever steals focus.
///  - Honest states: "Starting" shows a spinner until the first real PCM frame arrives;
///    VoiceWave is shown ONLY during live active capture and strictly driven by real mic levels.
///  - Exact mathematically centered badges (tick, X, minus) inside a 20x20 canvas.
///  - CPU-friendly layered shadow + pure translate/opacity glide (zero DropShadowEffect / ScaleTransform stalls).
/// </summary>
public static class Island
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);

    private static readonly Dictionary<string, SolidColorBrush> HexCache = new(StringComparer.OrdinalIgnoreCase);
    private static Window? _pill, _card;
    private static Grid? _pillRoot;
    private static Border? _pillSurface, _closeBtn, _badgeHost, _brandHost, _meterHost, _meterFill;
    private static TextBlock? _label, _hint;
    private static VoiceWave? _wave;
    private static ProgressRing? _spinner;
    private static System.Windows.Shapes.Path? _badgeGlyph;
    private static TranslateTransform? _pillShift;
    private static DispatcherTimer? _clock, _flashTimer, _cardTimer, _busyDelay;
    private static DateTime _started;
    private static string? _flash, _flashColor;
    private static string? _voice, _voiceColor, _task;
    private static string? _pendingVoice, _pendingColor;
    private static bool _pendingStarting;
    private static string _flashKind = "ok"; // ok | fail | note | meter
    private static int _meterPercent = -1;
    private static bool _voiceStarting;
    private static bool _hiding;

    private static SolidColorBrush Hex(string c)
    {
        if (HexCache.TryGetValue(c, out var b)) return b;
        b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
        b.Freeze();
        HexCache[c] = b;
        return b;
    }
    private static Brush Res(string key, string fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? Hex(fallback);

    private static bool IsStep(string? t) =>
        t != null && t is not ("Eshityapman" or "Tushunyapman…" or "O‘ylayapman…" or "Mikrofon ochilmoqda…");

    public static void Voice(string? text, string color = "#66D7FF", bool starting = false)
    {
        if (text == "O‘ylayapman…" && IsStep(_voice)) return;
        bool incomingBusy = starting || text is "Tushunyapman…" or "Mikrofon ochilmoqda…";
        bool currentlyListening = _pill is { IsVisible: true } && !_hiding && _flash == null && _task == null && !_voiceStarting && _voice == Strings.ListeningWord;

        // Avoid jarring sub-180ms spinner flickers when switching briefly from live listening (e.g. short silence decode).
        if (incomingBusy && currentlyListening)
        {
            _pendingVoice = text;
            _pendingColor = color;
            _pendingStarting = starting;
            _busyDelay ??= new DispatcherTimer(TimeSpan.FromMilliseconds(180), DispatcherPriority.Background, (_, _) =>
            {
                _busyDelay?.Stop();
                if (_pendingVoice == null) return;
                _voice = _pendingVoice; _voiceColor = _pendingColor; _voiceStarting = _pendingStarting;
                _pendingVoice = null;
                Render();
            }, Dispatcher.CurrentDispatcher);
            _busyDelay.Interval = TimeSpan.FromMilliseconds(180);
            _busyDelay.Stop();
            _busyDelay.Start();
            return;
        }

        _busyDelay?.Stop();
        _pendingVoice = null;
        _voice = text;
        _voiceColor = color;
        _voiceStarting = starting;
        Render();
    }

    public static void Task(string? text)
    {
        if (text != null) { _busyDelay?.Stop(); _pendingVoice = null; }
        if (text != null && _task == null) { _started = DateTime.UtcNow; _flash = null; }
        _task = text;
        _clock ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Render(), Dispatcher.CurrentDispatcher);
        if (text != null) _clock.Start(); else _clock.Stop();
        Render();
    }

    private static DateTime _meterShownAt = DateTime.MinValue;

    public static void Flash(bool ok)
    {
        // Do not overwrite a freshly displayed volume/brightness HUD meter with a generic "Tayyor" flash.
        if (ok && _flashKind == "meter" && DateTime.UtcNow - _meterShownAt < TimeSpan.FromSeconds(1.8))
            return;
        _flashKind = ok ? "ok" : "fail";
        _meterPercent = -1;
        Show(ok ? "Tayyor" : "Bajarilmadi", ok ? "#4FE0B0" : "#FF8D85", 1600);
    }

    public static void Note(string text, int ms = 2800)
    {
        _flashKind = "note";
        _meterPercent = -1;
        Show(text, "#FFC861", ms);
    }

    /// <summary>Live visual HUD bar for hardware settings (brightness, volume) right on the Dynamic Island.</summary>
    public static void Meter(string label, int percent, string color = "#66D7FF", int ms = 2200)
    {
        _flashKind = "meter";
        _meterPercent = Math.Clamp(percent, 0, 100);
        _meterShownAt = DateTime.UtcNow;
        Show($"{label}  {_meterPercent}%", color, ms);
    }

    private static void Show(string text, string color, int ms)
    {
        _busyDelay?.Stop();
        _pendingVoice = null;
        _flash = text;
        _flashColor = color;
        _flashTimer?.Stop();
        _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        _flashTimer.Tick += (_, _) => { _flashTimer?.Stop(); _flash = null; Render(); };
        _flashTimer.Start();
        Render();
    }

    public static void Dismiss()
    {
        _busyDelay?.Stop();
        _pendingVoice = null;
        _voice = _task = _flash = null;
        _voiceStarting = false;
        _clock?.Stop();
        _flashTimer?.Stop();
        _wave?.Reset();
        CloseCard();
        Render();
    }

    private static string Short(string t)
    {
        int cut = t.IndexOfAny(['\n', '\r', '[']);
        if (cut > 0) t = t[..cut];
        t = t.Trim();
        return t.Length <= 42 ? t : t[..41].TrimEnd(' ', ',') + "…";
    }

    /// <summary>Feeds real normalized microphone energy (0..1) into the ridge waveform. Never simulated.</summary>
    public static void Level(double v)
    {
        if (_pill == null || _task != null || _flash != null || _voiceStarting) return;
        _wave?.PushLevel(v);
    }

    private static Window Make(UIElement content, int extraStyle)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            FontFamily = Motion.Ui,
            Content = content
        };
        TextOptions.SetTextFormattingMode(w, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(w, TextRenderingMode.Grayscale);
        var h = new WindowInteropHelper(w).EnsureHandle();
        SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80 | extraStyle);
        // Left out of screenshots (idea from DeskDive's HUD exclusion): the ticking banner must not look like a screen change.
        // Some PCs refuse this for see-through windows; then screenshots are simply sent as before.
        if (!SetWindowDisplayAffinity(h, 0x11)) Diagnostics.Note("voice.log", "island: capture exclusion refused");
        return w;
    }

    private static UIElement BrandMark(double size)
    {
        var border = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            ClipToBounds = true,
            Background = Hex("#FF0A1B3D"),
            BorderBrush = Hex("#36FFFFFF"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        try
        {
            var img = new Image
            {
                Source = new BitmapImage(new Uri("pack://application:,,,/Eychi;component/Assets/eychi.png")),
                Stretch = Stretch.UniformToFill
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            border.Child = img;
        }
        catch
        {
            border.Child = new Ellipse { Width = size * 0.42, Height = size * 0.42, Fill = Res("AccentTextBrush", "#66D7FF") };
        }
        return border;
    }

    /// <summary>
    /// Builds a floating glass surface with 3 concentric translucent shadow layers instead of DropShadowEffect.
    /// Zero per-frame Gaussian blur shader -> silky 60fps even on CPU-only / integrated-GPU laptops.
    /// </summary>
    private static (Grid Root, Border Surface) MakeSurface(UIElement child, double radius, Thickness pad, Thickness margin, bool floatingPill = false)
    {
        var fallbackBg = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#F722365F"),
            (Color)ColorConverter.ConvertFromString("#FA101C3A"),
            new Point(0.5, 0), new Point(0.5, 1));
        fallbackBg.Freeze();
        var bg = Application.Current?.TryFindResource("FloatingSurfaceBrush") as Brush ?? fallbackBg;
        var edge = Res("GlassEdgeBrush", "#52D3E3FA");

        var surface = new Border
        {
            Child = child,
            Background = bg,
            BorderBrush = edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = pad
        };

        var root = new Grid { Margin = margin };
        // Soft ambient drop shadow (outer -> inner), offset downward for natural top-edge lighting
        var sPad = floatingPill ? new[] { 6.0, 3.5, 1.5 } : new[] { 8.0, 4.5, 2.0 };
        var sColors = new[] { "#0D01040E", "#1A01040E", "#2801040E" };
        for (int i = 0; i < 3; i++)
        {
            double spread = sPad[i];
            root.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(radius + spread * 0.8),
                Background = Hex(sColors[i]),
                Margin = new Thickness(-spread, -spread * 0.25 + (i + 1) * 0.6, -spread, -spread + (3 - i) * 1.1),
                IsHitTestVisible = false
            });
        }
        root.Children.Add(surface);
        return (root, surface);
    }

    private static Border MakeCircleClose(Action onClick)
    {
        var canvas = new Canvas { Width = 24, Height = 24, IsHitTestVisible = false };
        var x = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M8,8 L16,16 M16,8 L8,16"),
            Stroke = Res("DimBrush", "#D9D3E3FA"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            SnapsToDevicePixels = false
        };
        canvas.Children.Add(x);

        var btn = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Background = Hex("#14FFFFFF"),
            BorderBrush = Hex("#22FFFFFF"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Yopish",
            Child = canvas
        };
        Motion.AttachCardPhysics(btn, hoverScale: 1.06, pressScale: 0.90);
        btn.MouseEnter += (_, _) => { btn.Background = Hex("#28FFFFFF"); x.Stroke = Res("InkBrush", "#FFFFFF"); };
        btn.MouseLeave += (_, _) => { btn.Background = Hex("#14FFFFFF"); x.Stroke = Res("DimBrush", "#D9D3E3FA"); };
        btn.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        return btn;
    }

    private static void EnsurePill()
    {
        if (_pill != null) return;

        _brandHost = new Border { Child = BrandMark(26), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };

        _label = new TextBlock
        {
            FontSize = 13.5,
            FontWeight = FontWeights.Medium,
            Foreground = Res("InkBrush", "#FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 300,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _wave = new VoiceWave
        {
            Width = 68,
            Height = 22,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ActiveBrush = Res("ListeningBrush", "#66D7FF"),
            SecondaryBrush = Hex("#D9FFFFFF")
        };

        _hint = new TextBlock
        {
            FontSize = 12,
            Foreground = Res("MutedBrush", "#B8C9DCF8"),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(_hint, FontNumeralAlignment.Tabular);

        _spinner = new ProgressRing
        {
            Width = 17,
            Height = 17,
            Thickness = 1.9,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            StrokeBrush = Res("AccentTextBrush", "#66D7FF"),
            TrackBrush = Hex("#33D3E3FA"),
            Visibility = Visibility.Collapsed
        };

        // Exact 20x20 inner canvas (22x22 Border minus 1px border on all sides) — mathematical center (10.0, 10.0)
        var badgeCanvas = new Canvas { Width = 20, Height = 20, IsHitTestVisible = false };
        _badgeGlyph = new System.Windows.Shapes.Path
        {
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            SnapsToDevicePixels = false
        };
        badgeCanvas.Children.Add(_badgeGlyph);
        _badgeHost = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = badgeCanvas
        };

        _meterFill = new Border
        {
            Height = 7,
            CornerRadius = new CornerRadius(3.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Hex("#66D7FF"),
            Width = 0
        };
        _meterHost = new Border
        {
            Width = 96,
            Height = 7,
            CornerRadius = new CornerRadius(3.5),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Hex("#2EFFFFFF"),
            ClipToBounds = true,
            Visibility = Visibility.Collapsed,
            Child = _meterFill
        };

        _closeBtn = MakeCircleClose(() => ((App)Application.Current).Dismiss());
        _closeBtn.Margin = new Thickness(10, 0, 0, 0);

        var row = new Grid { MinHeight = 26 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_brandHost, 0); row.Children.Add(_brandHost);
        Grid.SetColumn(_label, 1); row.Children.Add(_label);

        var indicator = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        indicator.Children.Add(_wave);
        indicator.Children.Add(_spinner);
        indicator.Children.Add(_badgeHost);
        indicator.Children.Add(_meterHost);
        Grid.SetColumn(indicator, 3); row.Children.Add(indicator);

        Grid.SetColumn(_hint, 4); row.Children.Add(_hint);
        Grid.SetColumn(_closeBtn, 5); row.Children.Add(_closeBtn);

        (_pillRoot, _pillSurface) = MakeSurface(row, radius: 22, pad: new Thickness(8, 7, 8, 7), margin: new Thickness(12, 8, 12, 14), floatingPill: true);
        _pillSurface.MinWidth = 244;
        _pillSurface.MaxWidth = 500;

        _pillShift = new TranslateTransform(0, 0);
        _pillRoot.RenderTransform = _pillShift;

        _pill = Make(_pillRoot, 0);
        _pill.SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            _pill.Left = area.Left + (area.Width - _pill.ActualWidth) / 2;
        };
        _pill.Top = SystemParameters.WorkArea.Top + 2;
    }

    private static void Render()
    {
        var raw = _task == Strings.ControlBannerText && IsStep(_voice) ? _voice
                : _flash != null ? _flash
                : _voice == Strings.ListeningWord ? _voice
                : _task ?? _voice;

        if (raw == null)
        {
            HideAnimated();
            return;
        }

        EnsurePill();
        bool layoutChanged = false;
        var text = Short(raw);
        if (_label!.Text != text)
        {
            _label.Text = text;
            layoutChanged = true;
            if (_pill!.IsVisible && !_hiding)
            {
                var textFade = new DoubleAnimation(0.62, 1, TimeSpan.FromMilliseconds(120))
                {
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                };
                Timeline.SetDesiredFrameRate(textFade, 60);
                _label.BeginAnimation(UIElement.OpacityProperty, textFade);
            }
            else
            {
                _label.BeginAnimation(UIElement.OpacityProperty, null);
                _label.Opacity = 1;
            }
        }

        bool isFlash = _flash != null;
        bool isMeter = isFlash && _flashKind == "meter" && _meterPercent >= 0;
        bool isTask = _task != null && !isFlash;
        bool isBusy = !isFlash && !isTask && (_voiceStarting || raw == Strings.Thinking || raw == "O‘ylayapman…" || raw == "Tushunyapman…" || raw == "Ishlayapman…" || raw == "Mikrofon ochilmoqda…");
        bool isListening = !isFlash && !isTask && !isBusy;

        var waveVis = isListening ? Visibility.Visible : Visibility.Collapsed;
        if (_wave!.Visibility != waveVis) { _wave.Visibility = waveVis; layoutChanged = true; }
        if (!isListening) _wave.Reset();
        else
        {
            var vColor = _voiceColor ?? "#66D7FF";
            _wave.ActiveBrush = Hex(vColor);
            _wave.SecondaryBrush = vColor.Equals("#FFC861", StringComparison.OrdinalIgnoreCase)
                ? Hex("#B3FFE3A8")
                : Hex("#D9FFFFFF");
        }

        var spinVis = (isTask || isBusy) ? Visibility.Visible : Visibility.Collapsed;
        if (_spinner!.Visibility != spinVis) { _spinner.Visibility = spinVis; layoutChanged = true; }
        _spinner.IsSpinning = isTask || isBusy;

        var badgeVis = (isFlash && !isMeter) ? Visibility.Visible : Visibility.Collapsed;
        if (_badgeHost!.Visibility != badgeVis) { _badgeHost.Visibility = badgeVis; layoutChanged = true; }
        if (isFlash && !isMeter)
        {
            var fc = _flashColor ?? "#4FE0B0";
            _badgeHost.Background = _flashKind switch
            {
                "ok"   => Hex("#284FE0B0"),
                "fail" => Hex("#2CFF8D85"),
                _      => Hex("#2AFFC861")
            };
            _badgeHost.BorderBrush = Hex(fc);
            _badgeHost.BorderThickness = new Thickness(1);
            _badgeGlyph!.Stroke = Hex(fc);
            // Exact geometric centers at (10.0, 10.0) inside the 20x20 inner canvas
            _badgeGlyph.Data = Geometry.Parse(_flashKind switch
            {
                "ok"   => "M5.3,10.3 L8.6,13.6 L14.7,6.6",
                "fail" => "M6.5,6.5 L13.5,13.5 M13.5,6.5 L6.5,13.5",
                _      => "M5.8,10.0 L14.2,10.0"
            });
        }

        var meterVis = isMeter ? Visibility.Visible : Visibility.Collapsed;
        if (_meterHost!.Visibility != meterVis) { _meterHost.Visibility = meterVis; layoutChanged = true; }
        if (isMeter)
        {
            var mc = _flashColor ?? "#66D7FF";
            _meterFill!.Background = Hex(mc);
            double targetW = 96.0 * Math.Clamp(_meterPercent, 0, 100) / 100.0;
            var anim = new DoubleAnimation(targetW, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            _meterFill.BeginAnimation(FrameworkElement.WidthProperty, anim);
        }

        _pillSurface!.BorderBrush = isFlash
            ? Hex(_flashKind == "ok" ? "#664FE0B0" : _flashKind == "fail" ? "#66FF8D85" : _flashKind == "meter" ? "#6666D7FF" : "#66FFC861")
            : isListening && string.Equals(_voiceColor, "#FFC861", StringComparison.OrdinalIgnoreCase)
                ? Hex("#66FFC861")
                : Res("GlassEdgeBrush", "#52D3E3FA");

        var closeVis = _task == null ? Visibility.Visible : Visibility.Collapsed;
        if (_closeBtn!.Visibility != closeVis) { _closeBtn.Visibility = closeVis; layoutChanged = true; }
        var h = new WindowInteropHelper(_pill!).Handle;
        var style = GetWindowLong(h, -20);
        SetWindowLong(h, -20, _task == null ? style & ~0x20 : style | 0x20);

        var hintVis = isTask ? Visibility.Visible : Visibility.Collapsed;
        var hintText = isTask ? $"{(int)(DateTime.UtcNow - _started).TotalSeconds} s · Esc" : "";
        if (_hint!.Visibility != hintVis) { _hint.Visibility = hintVis; layoutChanged = true; }
        if (_hint.Text != hintText) { _hint.Text = hintText; layoutChanged = true; }

        if (layoutChanged)
        {
            _label.InvalidateMeasure();
            _hint.InvalidateMeasure();
            _wave.InvalidateMeasure();
            _spinner.InvalidateMeasure();
            _badgeHost.InvalidateMeasure();
            _meterHost.InvalidateMeasure();
            _pillSurface.InvalidateMeasure();
            _pillRoot!.InvalidateMeasure();
        }

        if (!_pill!.IsVisible || _hiding)
        {
            _hiding = false;
            ShowAnimated();
        }
    }

    /// <summary>Ultra-lightweight MacBook-style top-bezel glide (pure TranslateY + Opacity, zero blur/scale stall).</summary>
    private static void ShowAnimated()
    {
        if (_pill == null || _pillRoot == null || _pillShift == null) return;

        _pillRoot.BeginAnimation(UIElement.OpacityProperty, null);
        _pillShift.BeginAnimation(TranslateTransform.YProperty, null);

        _pillRoot.Opacity = 0;
        _pillShift.Y = -16;

        if (!_pill.IsVisible) _pill.Show();

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var slide = new DoubleAnimation(-16, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(fade, 60);
        Timeline.SetDesiredFrameRate(slide, 60);

        _pillRoot.BeginAnimation(UIElement.OpacityProperty, fade);
        _pillShift.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private static void HideAnimated()
    {
        if (_pill == null || !_pill.IsVisible || _hiding || _pillRoot == null || _pillShift == null) return;
        _hiding = true;
        var smooth = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(115)) { EasingFunction = smooth };
        var slide = new DoubleAnimation(0, -11, TimeSpan.FromMilliseconds(115)) { EasingFunction = smooth };
        Timeline.SetDesiredFrameRate(fade, 60);
        Timeline.SetDesiredFrameRate(slide, 60);
        fade.Completed += (_, _) =>
        {
            if (_hiding) { _pill?.Hide(); _hiding = false; }
        };
        _pillRoot.BeginAnimation(UIElement.OpacityProperty, fade);
        _pillShift.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    public static void Card(string title, string text, List<(string Label, Action Run)>? actions = null)
    {
        CloseCard();
        if (((App)Application.Current).InLesson) return;

        var body = new StackPanel { Width = 336 };

        var header = new Grid { Margin = new Thickness(0, 0, 0, text.Length > 0 ? 10 : 4) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var mark = BrandMark(22);
        mark.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
        Grid.SetColumn(mark, 0);
        header.Children.Add(mark);

        var titleBlock = new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("InkBrush", "#FFFFFF"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(titleBlock, 1);
        header.Children.Add(titleBlock);

        var close = MakeCircleClose(CloseCard);
        close.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(close, 2);
        header.Children.Add(close);

        body.Children.Add(header);

        if (text.Length > 0)
        {
            body.Children.Add(new Border
            {
                Height = 1,
                Background = Res("LineBrush", "#1FFFFFFF"),
                Margin = new Thickness(0, 0, 0, 10)
            });
            body.Children.Add(new ScrollViewer
            {
                MaxHeight = 290,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBlock
                {
                    Text = text,
                    FontSize = 13.5,
                    LineHeight = 20.5,
                    Foreground = Res("DimBrush", "#D9D3E3FA"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        if (actions is { Count: > 0 })
        {
            var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            for (int i = 0; i < actions.Count; i++)
            {
                var (label, run) = actions[i];
                bool primary = i == 0;
                var b = new Border
                {
                    Background = primary ? Res("PrimaryCtaBrush", "#FFFFFF") : Res("FillBrush", "#1CFFFFFF"),
                    BorderBrush = primary ? Brushes.Transparent : Res("LineStrongBrush", "#36FFFFFF"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(15),
                    Padding = new Thickness(13, 6, 13, 6),
                    Margin = new Thickness(0, 0, 8, 6),
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = label,
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = primary ? Res("OnLightBrush", "#0A2350") : Res("InkBrush", "#FFFFFF")
                    }
                };
                Motion.AttachCardPhysics(b, hoverScale: 1.02, pressScale: 0.96);
                b.MouseEnter += (_, _) => b.Background = primary ? Res("PrimaryCtaHoverBrush", "#D7E7FA") : Res("FillHoverBrush", "#30FFFFFF");
                b.MouseLeave += (_, _) => b.Background = primary ? Res("PrimaryCtaBrush", "#FFFFFF") : Res("FillBrush", "#1CFFFFFF");
                b.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseCard(); run(); };
                buttons.Children.Add(b);
            }
            body.Children.Add(buttons);
        }

        body.Children.Add(new TextBlock
        {
            Text = "Bosing: nusxa olish va yopish",
            FontSize = 11.5,
            Foreground = Res("MutedBrush", "#B8C9DCF8"),
            Margin = new Thickness(0, 10, 0, 0)
        });

        var (cardRoot, card) = MakeSurface(body, radius: 18, pad: new Thickness(16, 14, 16, 14), margin: new Thickness(14, 10, 14, 16), floatingPill: false);
        card.Cursor = Cursors.Hand;
        card.MouseLeftButtonUp += (_, _) =>
        {
            try { Clipboard.SetText(text.Length > 0 ? text : title); }
            catch (COMException) { return; }
            CloseCard();
        };

        var w = _card = Make(cardRoot, 0);
        w.SizeChanged += (_, _) => w.Left = SystemParameters.WorkArea.Right - w.ActualWidth;
        w.Top = SystemParameters.WorkArea.Top + 44;

        var slide = new TranslateTransform(20, 0);
        cardRoot.RenderTransform = slide;
        cardRoot.Opacity = 0;
        w.Show();
        var cFade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = Motion.Smooth };
        var cSlide = new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = Motion.Out };
        Timeline.SetDesiredFrameRate(cFade, 60);
        Timeline.SetDesiredFrameRate(cSlide, 60);
        cardRoot.BeginAnimation(UIElement.OpacityProperty, cFade);
        slide.BeginAnimation(TranslateTransform.XProperty, cSlide);

        _cardTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(6 + text.Length / 25, 6, 30)) };
        _cardTimer.Tick += (_, _) => { if (!w.IsMouseOver) CloseCard(); };
        _cardTimer.Start();
    }

    public static void CloseCard()
    {
        _cardTimer?.Stop();
        _cardTimer = null;
        var w = _card;
        _card = null;
        w?.Close();
    }
}
