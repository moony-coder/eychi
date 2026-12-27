using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Eychi.Controls;

namespace Eychi.Services;

/// <summary>
/// Premium full-screen OpenSky classroom board: live mountain sky frame, dot-grid studio sheet,
/// quick-draw template chips, crisp zero-blur layered framing, and floating command dock.
/// Keys: Esc close, Ctrl+Z undo, Ctrl+Y redo, Ctrl+S save PNG.
/// </summary>
public sealed class BoardWindow : ShellWindow
{
    private readonly LessonSession _lesson;
    private readonly Canvas _canvas = new() { Width = BoardState.Width, Height = BoardState.Height, ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Dictionary<string, FrameworkElement> _shown = new();
    private readonly Border _heardPill;
    private readonly TextBlock _heard;
    private readonly TextBox _input;
    private BoardState _state = BoardState.Empty;

    private Brush Res(string key) => (Brush)FindResource(key);
    private Style St(string key) => (Style)FindResource(key);

    private static DrawingBrush DotGridBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xFA, 0xFC, 0xFB)), null, new RectangleGeometry(new Rect(0, 0, 32, 32))));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xD3, 0xDE, 0xEB)), null, new EllipseGeometry(new Point(16, 16), 1.25, 1.25)));
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 32, 32),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private Button ToolBtn(string label, Action run, bool primary = false, string? tooltip = null)
    {
        var b = new Button
        {
            Content = label,
            Style = St(primary ? "PrimaryButton" : "PillButton"),
            Height = 34,
            MinHeight = 34,
            Padding = new Thickness(14, 0, 14, 0),
            FontSize = 13,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = tooltip
        };
        b.Click += (_, _) => run();
        return b;
    }

    private Button QuickChip(string label, string command)
    {
        var b = new Button
        {
            Content = label,
            Style = St("PillButton"),
            Height = 29,
            MinHeight = 29,
            Padding = new Thickness(12, 0, 12, 0),
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 0)
        };
        b.Click += (_, _) => _lesson.OnFinal(command);
        return b;
    }

    public BoardWindow(LessonSession lesson)
    {
        _lesson = lesson;
        Title = "Eychi doska";
        WindowState = WindowState.Maximized;
        MinWidth = 760;
        MinHeight = 520;

        _heard = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            Foreground = Res("InkBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var heardDot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = Res("ListeningBrush"),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var heardRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heardRow.Children.Add(heardDot);
        heardRow.Children.Add(_heard);
        _heardPill = new Border
        {
            Child = heardRow,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x0A, 0x16, 0x33)),
            BorderBrush = Res("LineStrongBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 5, 14, 5),
            Margin = new Thickness(24, 0, 24, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed
        };

        _input = new TextBox
        {
            FontSize = 14.5,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Res("InkBrush"),
            CaretBrush = Res("AccentTextBrush"),
            SelectionBrush = Res("SelectionBrush"),
            Padding = new Thickness(4, 2, 4, 2),
            VerticalContentAlignment = VerticalAlignment.Center
        };

        var rootBg = new Grid();
        var sky = new SkyBackdrop { Dimmer = 0.50 };
        sky.SetSceneImmediate(SkyScene.NightMountains);
        rootBg.Children.Add(sky);

        var root = new DockPanel();

        // Bottom floating command composer dock
        var hint = new TextBlock
        {
            Text = "Doskaga ayting yoki yozing — masalan: «to‘g‘ri burchakli uchburchak 3 va 4 chiz»…",
            FontSize = 14,
            Foreground = Res("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            IsHitTestVisible = false
        };
        _input.TextChanged += (_, _) => hint.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Grid { VerticalAlignment = VerticalAlignment.Center };
        field.Children.Add(hint);
        field.Children.Add(_input);

        var sendBtn = ToolBtn("Chizish", SubmitInput, primary: true, tooltip: "Enter");
        sendBtn.Height = 36;
        sendBtn.MinHeight = 36;
        sendBtn.Margin = new Thickness(12, 0, 0, 0);
        sendBtn.Padding = new Thickness(18, 0, 18, 0);

        var composerRow = new DockPanel();
        DockPanel.SetDock(sendBtn, Dock.Right);
        composerRow.Children.Add(sendBtn);
        composerRow.Children.Add(field);

        var inputBar = new Border
        {
            Margin = new Thickness(24, 2, 24, 18),
            MaxWidth = 920,
            Padding = new Thickness(18, 7, 8, 7),
            CornerRadius = new CornerRadius(24),
            Background = Res("FloatingSurfaceBrush"),
            BorderBrush = Res("GlassEdgeBrush"),
            BorderThickness = new Thickness(1),
            Child = composerRow
        };
        _input.GotKeyboardFocus += (_, _) => inputBar.BorderBrush = Res("AccentBorderBrush");
        _input.LostKeyboardFocus += (_, _) => inputBar.BorderBrush = Res("GlassEdgeBrush");

        DockPanel.SetDock(inputBar, Dock.Bottom);
        DockPanel.SetDock(_heardPill, Dock.Bottom);
        root.Children.Add(inputBar);
        root.Children.Add(_heardPill);

        // Top OpenSky glass toolbar + live badge
        var header = new DockPanel { Margin = new Thickness(22, 10, 22, 10) };
        var brandLockup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var markFrame = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x1B, 0x3D)),
            BorderBrush = Res("LineStrongBrush"), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 10, 0)
        };
        var markImg = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Eychi;component/Assets/eychi.png")), Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(markImg, BitmapScalingMode.HighQuality);
        markFrame.Child = markImg;
        brandLockup.Children.Add(markFrame);
        brandLockup.Children.Add(new TextBlock
        {
            Text = "Eychi doska",
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("InkBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var liveBadge = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Res("SuccessSoftBrush"),
            BorderBrush = Res("SuccessBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Ellipse { Width = 6, Height = 6, Fill = Res("SuccessBrush"), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "Jonli", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("SuccessBrush") }
                }
            }
        };
        brandLockup.Children.Add(liveBadge);
        DockPanel.SetDock(brandLockup, Dock.Left);
        header.Children.Add(brandLockup);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bar.Children.Add(ToolBtn("↶ Ortga", () => _lesson.Undo(), tooltip: "Ctrl+Z"));
        bar.Children.Add(ToolBtn("↷ Qayta", () => _lesson.Redo(), tooltip: "Ctrl+Y"));
        bar.Children.Add(ToolBtn("Tozalash", () => _lesson.OnFinal("tozala"), tooltip: "Doskani tozalash"));
        bar.Children.Add(ToolBtn("Saqlash", Save, primary: true, tooltip: "PNG sifatida saqlash (Ctrl+S)"));
        bar.Children.Add(ToolBtn("Yopish", Close, tooltip: "Esc"));
        header.Children.Add(bar);

        var topStrip = new Border
        {
            Background = Res("BoardHeaderBrush"),
            BorderBrush = Res("LineBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = header
        };
        DockPanel.SetDock(topStrip, Dock.Top);
        root.Children.Add(topStrip);

        // Quick-draw template chip bar
        var chipRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        chipRow.Children.Add(QuickChip("Uchburchak", "to‘g‘ri burchakli uchburchak 3 va 4 chiz"));
        chipRow.Children.Add(QuickChip("Aylana", "aylana chiz"));
        chipRow.Children.Add(QuickChip("y = x^2", "y = x^2 grafigini chiz"));
        chipRow.Children.Add(QuickChip("Yer qatlamlari", "Yer qatlamlarini chiz"));
        chipRow.Children.Add(QuickChip("Kompas", "kompas chiz"));
        chipRow.Children.Add(QuickChip("Yangi sahifa", "yangi sahifa"));
        var chipHost = new Border
        {
            Child = chipRow,
            Margin = new Thickness(24, 12, 24, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        DockPanel.SetDock(chipHost, Dock.Top);
        root.Children.Add(chipHost);

        // Framed dot-grid studio sheet (zero DropShadowEffect for crisp CPU-friendly performance)
        _canvas.Background = DotGridBrush();
        var outerGlow = new Border
        {
            Margin = new Thickness(22, 10, 22, 10),
            Padding = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0x28, 0x01, 0x04, 0x0E)),
            Child = new Border
            {
                CornerRadius = new CornerRadius(19),
                Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFC, 0xFB)),
                BorderBrush = Res("GlassEdgeBrush"),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Child = new Viewbox { Child = _canvas, Stretch = Stretch.Uniform }
            }
        };
        root.Children.Add(outerGlow);

        rootBg.Children.Add(root);
        Content = rootBg;

        _input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            SubmitInput();
        };
        PreviewKeyDown += (_, e) =>
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Z) { _lesson.Undo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Y) { _lesson.Redo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.S) { Save(); e.Handled = true; }
        };
    }

    private void SubmitInput()
    {
        var t = _input.Text.Trim();
        if (t.Length == 0) return;
        _lesson.OnFinal(t);
        _input.Clear();
    }

    public void Say(string message) => Dispatcher.BeginInvoke(() =>
    {
        _heard.Text = message;
        _heardPill.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    });
    public void Heard(string words) => Dispatcher.BeginInvoke(() =>
    {
        _heard.Text = "Eshitildi: " + words;
        _heardPill.Visibility = string.IsNullOrWhiteSpace(words) ? Visibility.Collapsed : Visibility.Visible;
    });

    /// <summary>Called from any thread. Never blocks the caller.</summary>
    public void SaveNow() => Dispatcher.BeginInvoke(() => Save());
    public void Render(BoardState state, bool preview) => Dispatcher.BeginInvoke(() => Draw(state, preview));

    private void Draw(BoardState state, bool preview)
    {
        var before = _state.Objects.SelectMany(o => o.Prims).ToHashSet();
        _state = state;
        var wanted = new Dictionary<string, (Prim? prim, string text, double size, Pt at, bool ghost)>();
        if (state.Title.Length > 0) wanted["title/" + state.Title] = (null, state.Title, 46, new Pt(800, 62), preview);
        foreach (var o in state.Objects)
            for (int i = 0; i < o.Prims.Count; i++)
            {
                var p = o.Prims[i];
                var key = $"{o.Id}/{i}/{p.Text}/{p.Color}/{p.Highlight}/{p.Points.Length}/{p.Points[0]}/{p.Points[^1]}/{p.Width}";
                wanted[key] = (p, "", 0, default, preview && !before.Contains(p));
            }
        if (state.Caption.Length > 0) wanted["say/" + state.Caption] = (null, state.Caption, 32, new Pt(800, 862), preview);

        foreach (var key in _shown.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
        {
            _canvas.Children.Remove(_shown[key]);
            _shown.Remove(key);
        }

        double delay = 0;
        foreach (var (key, w) in wanted)
        {
            double opacity = w.ghost ? 0.35 : 1;
            if (_shown.TryGetValue(key, out var old))
            {
                if (Math.Abs((double)old.Tag - opacity) > 0.01)
                {
                    old.Tag = opacity;
                    old.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(160)));
                }
                continue;
            }
            var element = w.prim == null ? Words(w.text, w.size, w.at, Paint(w.size > 40 ? "ink" : "green"), false)
                        : w.prim.Text != null ? Words(w.prim.Text, w.prim.Size, w.prim.Points[0], Paint(w.prim.Color), w.prim.Highlight)
                        : Stroke(w.prim, w.ghost ? 0 : delay);
            element.Tag = opacity;
            element.Opacity = 0;
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, opacity, TimeSpan.FromMilliseconds(120)) { BeginTime = TimeSpan.FromMilliseconds(w.ghost ? 0 : delay) });
            if (!w.ghost) delay = Math.Min(delay + (w.prim is { Text: null } ? 90 : 50), 1500);
            _shown[key] = element;
            _canvas.Children.Add(element);
        }
    }

    private static Brush Paint(string color) => (Brush)new BrushConverter().ConvertFromString(BoardSvg.Colour(color))!;

    private static FrameworkElement Words(string text, double size, Pt at, Brush brush, bool highlight)
    {
        var t = new TextBlock { Text = text, FontSize = size, Foreground = brush, Background = highlight ? new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x4D)) : null, FontWeight = size > 40 ? FontWeights.Bold : FontWeights.Normal };
        t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(t, at.X - t.DesiredSize.Width / 2);
        Canvas.SetTop(t, at.Y - t.DesiredSize.Height / 2);
        return t;
    }

    private static FrameworkElement Stroke(Prim p, double delayMs)
    {
        var line = new Polyline
        {
            Points = new PointCollection(p.Points.Select(q => new Point(q.X, q.Y))),
            Stroke = Paint(p.Color),
            StrokeThickness = p.Width,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeDashCap = PenLineCap.Round
        };
        double length = 0;
        for (int i = 1; i < p.Points.Length; i++) length += (p.Points[i] - p.Points[i - 1]).Length;
        double dash = length / p.Width + 1;
        line.StrokeDashArray = new DoubleCollection { dash, dash };
        line.StrokeDashOffset = dash;
        line.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(dash, 0, TimeSpan.FromMilliseconds(Math.Clamp(length * 0.6, 120, 500))) { EasingFunction = new SineEase(), BeginTime = TimeSpan.FromMilliseconds(delayMs) });
        if (!p.Highlight) return line;
        var group = new Canvas();
        group.Children.Add(new Polyline { Points = line.Points, Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x4D)), StrokeThickness = p.Width + 14, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        group.Children.Add(line);
        return group;
    }

    private static void DrawText(DrawingContext dc, string text, double size, Pt at, Brush brush, bool highlight, FontWeight weight)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Inter, Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            size, brush, 1.0);
        var origin = new Point(at.X - ft.Width / 2, at.Y - ft.Height / 2);
        if (highlight) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x4D)), null, new Rect(origin.X - 4, origin.Y - 2, ft.Width + 8, ft.Height + 4));
        dc.DrawText(ft, origin);
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Paths.Output);
            var file = System.IO.Path.Combine(Paths.Output, $"doska-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)BoardState.Width, (int)BoardState.Height, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                // Draw directly from _state so PNG export is complete even if stroke animations are still running.
                var area = new Rect(0, 0, BoardState.Width, BoardState.Height);
                dc.DrawRectangle(Brushes.White, null, area);
                if (_state.Title.Length > 0) DrawText(dc, _state.Title, 46, new Pt(800, 62), Paint("ink"), false, FontWeights.Bold);
                foreach (var o in _state.Objects)
                    foreach (var p in o.Prims)
                    {
                        if (p.Text != null) DrawText(dc, p.Text, p.Size, p.Points[0], Paint(p.Color), p.Highlight, FontWeights.Normal);
                        else if (p.Points.Length >= 2)
                        {
                            var geo = new StreamGeometry();
                            using (var ctx = geo.Open())
                            {
                                ctx.BeginFigure(new Point(p.Points[0].X, p.Points[0].Y), false, false);
                                ctx.PolyLineTo(p.Points.Skip(1).Select(q => new Point(q.X, q.Y)).ToList(), true, true);
                            }
                            if (p.Highlight)
                            {
                                var glow = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x4D)), p.Width + 14) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                                dc.DrawGeometry(null, glow, geo);
                            }
                            var pen = new Pen(Paint(p.Color), p.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                            dc.DrawGeometry(null, pen, geo);
                        }
                    }
                if (_state.Caption.Length > 0) DrawText(dc, _state.Caption, 32, new Pt(800, 862), Paint("green"), false, FontWeights.Normal);
            }
            image.Render(visual);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using (var stream = File.Create(file)) png.Save(stream);
            Say("Saqlandi: " + file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("Saqlab bo‘lmadi: " + e.Message); }
    }
}
