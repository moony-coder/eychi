using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Eychi.Services;

namespace Eychi.Controls;

/// <summary>
/// Embeddable OpenSky classroom toolkit view with 10 tactile animated tool cards and
/// a translucent back-row-readable stage (Timer, Picker, Speaking, Team Score).
/// Hosted inside <see cref="HomeWindow"/> so no separate window pops up.
/// </summary>
public sealed class TeacherPanel : UserControl
{
    private static string _names = "";
    private readonly TextBox _topic;
    private readonly ScrollViewer _gridView;
    private readonly StackPanel _page;
    private readonly Grid _stage;
    private readonly StackPanel _stageContent;
    private readonly TextBlock _big;
    private readonly StackPanel _controls = new()
    {
        Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 28, 0, 0)
    };
    private readonly DispatcherTimer _timer = new();
    private Func<bool>? _tick;
    private bool _hooked;
    private DateTime _countdownEnd;
    private Action? _countdownDone;

    /// <summary>Raised when an AI prompt tool starts a task so the host can switch to Chat if desired.</summary>
    public Action<string>? RunPrompt { get; set; }

    public bool IsInStage => _stage.Visibility == Visibility.Visible;

    private static App? EychiApp => Application.Current as App;
    private Brush Res(string key) => (Brush)FindResource(key);
    private Style St(string key) => (Style)FindResource(key);
    private FontFamily IconFont => (FontFamily)FindResource("IconFont");

    public TeacherPanel()
    {
        _topic = new TextBox
        {
            FontSize = 15.5,
            Padding = new Thickness(18, 12, 18, 12),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Res("InkBrush"),
            CaretBrush = Res("AccentTextBrush"),
            SelectionBrush = Res("SelectionBrush"),
            VerticalContentAlignment = VerticalAlignment.Center
        };

        _big = new TextBlock
        {
            Foreground = Res("InkBrush"),
            FontSize = 72,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 860
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(_big, FontNumeralAlignment.Tabular);

        _stageContent = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _big, _controls }
        };

        _stage = new Grid
        {
            Background = Res("StageBgBrush"),
            Visibility = Visibility.Collapsed
        };

        var backBtn = StageBtn("← Orqaga", GoBack);
        backBtn.HorizontalAlignment = HorizontalAlignment.Left;
        backBtn.VerticalAlignment = VerticalAlignment.Top;
        backBtn.Margin = new Thickness(28, 22, 0, 0);

        _stage.Children.Add(_stageContent);
        _stage.Children.Add(backBtn);

        // Part 17: Three primary teacher actions on the front (timer & classroom games moved out of the front into a collapsed drawer).
        var primaryCards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-6, 18, -6, 0) };
        primaryCards.Children.Add(Tile("\uE73E", "#268BFF", TeacherKit.FrontActions[0].Title, TeacherKit.FrontActions[0].Hint, () => RunTask(TeacherKit.CheckPapersPrompt(_topic.Text))));
        primaryCards.Children.Add(Tile("\uE80A", "#4FE0B0", TeacherKit.FrontActions[1].Title, TeacherKit.FrontActions[1].Hint, () => RunTask(TeacherKit.FillJournalPrompt(_topic.Text))));
        primaryCards.Children.Add(Tile("\uE8A5", "#FFC861", TeacherKit.FrontActions[2].Title, TeacherKit.FrontActions[2].Hint, () => RunTask(TeacherKit.MakeMaterialsPrompt(_topic.Text))));

        var moreCards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(-6, 10, -6, 0) };
        void Card(string glyph, string tint, string name, string hint, Action run) =>
            moreCards.Children.Add(Tile(glyph, tint, name, hint, run));

        Card("\uE916", "#66D7FF", "Taymer", "Imtihon va mashqlar",
            () => StartTimer(int.TryParse(_topic.Text, out var m) && m is > 0 and < 181 ? m : 5));
        Card("\uE716", "#FFC861", "Kim javob beradi?", "Ismlar vergul bilan", Pick);
        Card("\uE720", "#4FE0B0", "IELTS Speaking", "1 daq tayyor · 2 daq nutq", Speaking);
        Card("\uE734", "#FFD580", "Jamoalar hisobi", "Ikki jamoa o‘yini", Score);
        Card("\uE82D", "#8EC5FF", "SAT savoli", "Savol va izoh", () => Ask(TeacherKit.Sat));
        Card("\uE70F", "#B6A8FF", "IELTS Writing", "Inshoni nusxalab bosing", () =>
        {
            if (Clipboard.ContainsText()) RunTask(TeacherKit.Writing(Clipboard.GetText()));
            else { _topic.Text = "Avval inshoni nusxalang (Ctrl+C)"; _topic.SelectAll(); _topic.Focus(); }
        });
        Card("\uE8A5", "#FF9F8F", "Dars rejasi", "45 daqiqalik reja", () => Ask(TeacherKit.Plan));
        Card("\uE73E", "#268BFF", "Tezkor test", "Mavzudan 5 savol", () => Ask(TeacherKit.Quiz));

        var extras = new Expander
        {
            Header = "Qo‘shimcha vositalar",
            IsExpanded = false,
            Margin = new Thickness(0, 18, 0, 0),
            Foreground = Res("MutedBrush"),
            Content = moreCards
        };

        _page = new StackPanel
        {
            Margin = new Thickness(36, 30, 36, 32),
            MaxWidth = 880,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var title = new TextBlock { Text = "O‘qituvchi paneli", Style = St("H1"), FontSize = 28 };
        var sub = new TextBlock
        {
            Text = "Mavzu, daqiqa yoki ismlarni yozing va asbobni tanlang.",
            Style = St("P"),
            Margin = new Thickness(0, 4, 0, 18)
        };
        _page.Children.Add(title);
        _page.Children.Add(sub);

        var hintText = new TextBlock
        {
            Text = "Masalan: 5-sinf kasrlar, 10, yoki Ali, Vali, Malika…",
            FontSize = 14.5,
            Foreground = Res("MutedBrush"),
            Margin = new Thickness(18, 0, 18, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _topic.TextChanged += (_, _) => hintText.Visibility = _topic.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var fieldGrid = new Grid();
        fieldGrid.Children.Add(hintText);
        fieldGrid.Children.Add(_topic);

        var topicBox = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = Res("WellBrush"),
            BorderBrush = Res("LineStrongBrush"),
            BorderThickness = new Thickness(1),
            Child = fieldGrid
        };
        _topic.GotKeyboardFocus += (_, _) => topicBox.BorderBrush = Res("AccentTextBrush");
        _topic.LostKeyboardFocus += (_, _) => topicBox.BorderBrush = Res("LineStrongBrush");
        _page.Children.Add(topicBox);
        _page.Children.Add(primaryCards);
        _page.Children.Add(extras);

        _gridView = new ScrollViewer
        {
            Content = _page,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };

        var root = new Grid { Background = Brushes.Transparent };
        root.Children.Add(_gridView);
        root.Children.Add(_stage);
        Content = root;

        Unloaded += (_, _) => _timer.Stop();
    }

    public void StopTimer() => _timer.Stop();

    public void StartTimer(int minutes)
    {
        int seconds = Math.Clamp(minutes, 1, 180) * 60;
        ShowStage("", 172,
            StageBtn("+1 daqiqa", AddMinute, primary: true),
            StageBtn("To‘xtatish", () => _timer.Stop()));
        Count(seconds, () => _big.Text = "Vaqt tugadi");
    }

    /// <summary>Extends the active countdown in place with zero stage rebuild, text wipe, or opacity flash.</summary>
    private void AddMinute()
    {
        var baseTime = _timer.IsEnabled && _countdownEnd > DateTime.UtcNow ? _countdownEnd : DateTime.UtcNow;
        var nextEnd = baseTime.AddSeconds(60);
        int left = Math.Max(1, (int)Math.Ceiling((nextEnd - DateTime.UtcNow).TotalSeconds));
        _countdownEnd = nextEnd;
        _big.Foreground = left <= 10 ? Res("DangerBrush") : Res("InkBrush");
        _big.Text = $"{left / 60:00}:{left % 60:00}";
        if (!_timer.IsEnabled) Count(left, _countdownDone ?? (() => _big.Text = "Vaqt tugadi"));
    }

    public void GoBack()
    {
        _timer.Stop();
        if (_stage.Visibility != Visibility.Visible) return;
        _stage.Visibility = Visibility.Collapsed;
        _gridView.Visibility = Visibility.Visible;
        Motion.Reveal(_gridView, 0, 165);
        Motion.Lift(_page, 8, 175);
    }

    public void ResetView(bool animate = true)
    {
        _timer.Stop();
        bool wasInStage = _stage.Visibility == Visibility.Visible || _gridView.Visibility != Visibility.Visible;
        if (!wasInStage) return;
        _stage.Visibility = Visibility.Collapsed;
        _gridView.Visibility = Visibility.Visible;
        if (animate)
        {
            Motion.Reveal(_gridView, 0, 165);
            Motion.Lift(_page, 8, 175);
        }
        else
        {
            _gridView.BeginAnimation(OpacityProperty, null);
            _gridView.Opacity = 1;
        }
    }

    private void StartSeconds(int seconds)
    {
        if (seconds <= 0) seconds = 60;
        ShowStage("", 172,
            StageBtn("+1 daqiqa", () => StartSeconds(SecondsShown() + 60), primary: true),
            StageBtn("To‘xtatish", () => _timer.Stop()));
        Count(seconds, () => _big.Text = "Vaqt tugadi");
    }

    private Border Tile(string glyph, string tintHex, string name, string hint, Action run)
    {
        var tint = (Color)ColorConverter.ConvertFromString(tintHex);
        var defaultEdge = Res("CardEdgeBrush");
        var hoverEdge = new SolidColorBrush(Color.FromArgb(0x99, tint.R, tint.G, tint.B));
        hoverEdge.Freeze();

        var badge = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(0x28, tint.R, tint.G, tint.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x5A, tint.R, tint.G, tint.B)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = 17,
                Foreground = new SolidColorBrush(tint),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var pressGlow = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromArgb(0x24, tint.R, tint.G, tint.B)),
            Opacity = 0,
            IsHitTestVisible = false
        };

        var body = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                badge,
                new TextBlock
                {
                    Text = name,
                    FontSize = 14.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Res("InkBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 14, 0, 4)
                },
                new TextBlock
                {
                    Text = hint,
                    FontSize = 12,
                    LineHeight = 16.5,
                    Foreground = Res("DimBrush"),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };

        var layers = new Grid();
        layers.Children.Add(pressGlow);
        layers.Children.Add(body);

        var tile = new Border
        {
            Height = 152,
            Margin = new Thickness(6),
            CornerRadius = new CornerRadius(16),
            Background = Res("PanelBrush"),
            BorderBrush = defaultEdge,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Focusable = true,
            Child = layers
        };

        // Crisp, instant tactile hover + press release (no rubber wobble)
        Motion.AttachCardPhysics(tile, hoverScale: 1.016, pressScale: 0.972);

        tile.MouseEnter += (_, _) =>
        {
            tile.Background = Res("PanelHoverBrush");
            tile.BorderBrush = hoverEdge;
            pressGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.26, TimeSpan.FromMilliseconds(100)) { EasingFunction = Motion.Out });
        };
        tile.MouseLeave += (_, _) =>
        {
            tile.Background = Res("PanelBrush");
            tile.BorderBrush = defaultEdge;
            pressGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { EasingFunction = Motion.Out });
        };
        tile.PreviewMouseLeftButtonDown += (_, _) =>
            pressGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.60, TimeSpan.FromMilliseconds(45)));
        tile.MouseLeftButtonUp += (_, _) =>
        {
            pressGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)) { EasingFunction = Motion.Out });
            run();
        };
        tile.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space) { run(); e.Handled = true; }
        };
        return tile;
    }

    private Button StageBtn(string text, Action run, bool primary = false)
    {
        var b = new Button
        {
            Content = text,
            Style = St(primary ? "PrimaryButton" : "GhostButton"),
            FontSize = 15,
            Padding = new Thickness(24, 11, 24, 11),
            MinHeight = 44,
            Margin = new Thickness(8, 0, 8, 0)
        };
        b.Click += (_, _) => run();
        return b;
    }

    private void ShowStage(string text, double size, params Button[] buttons)
    {
        _timer.Stop();
        _big.Text = text;
        _big.FontSize = size;
        _big.Foreground = Res("InkBrush");
        _controls.Children.Clear();
        foreach (var b in buttons) _controls.Children.Add(b);
        _gridView.Visibility = Visibility.Collapsed;
        _stage.Visibility = Visibility.Visible;
        _stage.BeginAnimation(OpacityProperty, null);
        _stage.Opacity = 0;
        _stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(165)) { EasingFunction = Motion.Smooth });
        Motion.Lift(_stageContent, 8, 175);
    }

    private void Every(double ms, Func<bool> step)
    {
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMilliseconds(ms);
        _tick = step;
        if (!_hooked) { _timer.Tick += (_, _) => { if (_tick?.Invoke() == false) _timer.Stop(); }; _hooked = true; }
        _timer.Start();
    }

    private void Count(int seconds, Action done)
    {
        _countdownEnd = DateTime.UtcNow.AddSeconds(seconds);
        _countdownDone = done;
        _big.Foreground = seconds <= 10 ? Res("DangerBrush") : Res("InkBrush");
        _big.Text = $"{seconds / 60:00}:{seconds % 60:00}";
        Every(200, () =>
        {
            int left = Math.Max(0, (int)Math.Ceiling((_countdownEnd - DateTime.UtcNow).TotalSeconds));
            _big.Text = $"{left / 60:00}:{left % 60:00}";
            _big.Foreground = left <= 10 ? Res("DangerBrush") : Res("InkBrush");
            if (left > 0) return true;
            System.Media.SystemSounds.Exclamation.Play();
            _countdownDone?.Invoke();
            return false;
        });
    }

    private int SecondsShown() =>
        _big.Text.Split(':') is [var m, var s] && int.TryParse(m, out var a) && int.TryParse(s, out var b)
            ? a * 60 + b : 0;

    private void Pick()
    {
        if (_topic.Text.Contains(',')) _names = _topic.Text;
        var names = _names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length < 2) { _topic.Text = "Ali, Vali, Malika"; _topic.SelectAll(); _topic.Focus(); return; }
        ShowStage("", 102, StageBtn("Yana", Pick, primary: true));
        int turns = 18;
        Every(90, () =>
        {
            _big.Text = names[Random.Shared.Next(names.Length)];
            if (--turns > 0) return true;
            _big.Foreground = Res("WarnBrush");
            return false;
        });
    }

    private void Speaking()
    {
        var cue = TeacherKit.Cues[Random.Shared.Next(TeacherKit.Cues.Length)];
        void Phase(int seconds) { ShowStage("", 140); Count(seconds, () => _big.Text = "Vaqt tugadi"); }
        ShowStage(cue, 30,
            StageBtn("Tayyorgarlik 1:00", () => Phase(60), primary: true),
            StageBtn("Nutq 2:00", () => Phase(120)),
            StageBtn("Boshqa savol", Speaking));
    }

    private void Score()
    {
        int a = 0, b = 0;
        void Show() => _big.Text = $"{a}  :  {b}";
        ShowStage("", 168,
            StageBtn("A +1", () => { a++; Show(); }, primary: true),
            StageBtn("A −1", () => { a--; Show(); }),
            StageBtn("B +1", () => { b++; Show(); }, primary: true),
            StageBtn("B −1", () => { b--; Show(); }));
        Show();
    }

    private void Topic(Action<string> run)
    {
        var t = _topic.Text.Trim();
        if (t.Length == 0) { _topic.Text = "Mavzu yozing"; _topic.SelectAll(); _topic.Focus(); return; }
        run(t);
    }

    private void RunTask(string prompt)
    {
        if (RunPrompt != null) RunPrompt(prompt);
        else EychiApp?.RunTeacherTask(prompt);
    }

    private void Ask(Func<string, string> prompt) => Topic(t => RunTask(prompt(t)));
}
