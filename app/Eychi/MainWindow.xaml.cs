using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Eychi.Models;
using Eychi.Services;

namespace Eychi;

public partial class MainWindow : Window, IUserGate
{
    private const double WideWidth = 564;     // typing, results, permission cards
    private const double CompactWidth = 440;  // while Eychi works

    private readonly AgentEngine _engine;
    private readonly HistoryStore _history = new();
    private readonly HotkeyService _hotkey;
    private string? _outputPath;
    private bool _canUndo;
    private string _answer = "";
    private string _lastCommand = "";
    private RecoveryAction _fixAction = RecoveryAction.None;

    private EychiState _state = EychiState.Idle;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _approval;
    private Microphone? _mic;
    private DispatcherTimer? _noticeTimer;
    private bool _hiding, _running, _continuing;
    private readonly bool _glass = false; // the bar is solid dark, like the indicator. was: Glass.Supported // Windows 11 22H2+: real acrylic blur
    private DispatcherTimer? _elapsedTimer;
    private DateTime _busySince;
    private string _busyTitle = "", _busyDetail = "";

    private static readonly string[] Ideas =
    [
        "5-sinf matematikadan dars rejasi tuz",
        "Baholar jadvalini Excel’da yarat",
        "Mavzu bo‘yicha taqdimot tayyorla",
        "Test savollari yoz (javoblari bilan)",
        "Yuklamalar papkasini tartibga sol"
    ];

    public MainWindow()
    {
        InitializeComponent();
        if (_glass)
        {
            // a normal (non-layered) window so Windows can blur what is behind it; Windows draws the rounded corners, border and shadow
            AllowsTransparency = false;
            Width = WideWidth;
            Shell.Margin = new Thickness(0);
            Pill.Width = double.NaN; Pill.HorizontalAlignment = HorizontalAlignment.Stretch;
            Pill.CornerRadius = new CornerRadius(0); Pill.BorderThickness = new Thickness(0); Pill.Effect = null;
            Pill.Background = new SolidColorBrush(Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF)); // a milky tint keeps the dark text readable on any wallpaper
            SizeChanged += (_, _) => { var a = SystemParameters.WorkArea; Left = a.Left + (a.Width - ActualWidth) / 2; };
        }

        var tools = ToolRegistry.Standard();
        UiTools.Register(tools, Dispatcher);
        VolumeTool.OnChanged = (level, muted) => Dispatcher.BeginInvoke(() =>
        {
            var label = muted ? "Ovoz o‘chirilgan" : "Ovoz";
            var color = muted ? "#FFC861" : "#66D7FF";
            Island.Meter(label, muted ? 0 : level, color);
            HudOsd.Show(muted ? "muted" : "volume", label, muted ? 0 : level, color);
        });
        VolumeTool.Register(tools, new WindowsVolume());
        BrightnessTool.OnChanged = level => Dispatcher.BeginInvoke(() =>
        {
            Island.Meter("Yorug‘lik", level, "#FFC861");
            HudOsd.Show("brightness", "Yorug‘lik", level, "#FFC861");
        });
        BrightnessTool.Register(tools, new WindowsBrightness());
        SystemControlTool.Register(tools, new WindowsSystem());
        _engine = new AgentEngine(tools, this, screenTools: true);

        UiTools.OnTakeover = () => { HidePill(); ((App)Application.Current).StandAside(); };
        UiTools.OnRelease = () => ((App)Application.Current).ComeBack();
        UiTools.ShowOwnWindow = () => ((App)Application.Current).ShowForScreenshot();
        FileTools.Opened = () => UiTools.ShowedApp = true;

        _hotkey = new HotkeyService(this) { NeedsSpace = ((App)Application.Current).Settings.HotkeyWithSpace };
        _hotkey.Pressed += VoiceKey;
        _hotkey.EscPressed += () => ((App)Application.Current).CancelAll();
        HandsOff.Waiting += waiting => Dispatcher.InvokeAsync(() =>
        {
            _deskWait = waiting;
            EdgeRing.Show(ScreenEdge.For(_state, _deskWait, _dry));
            Island.Task(waiting ? "Kutyapman: sichqoncha va klaviaturani qo‘yib turing" : UiTools.Active ? Strings.ControlBannerText : null);
        });
        _hotkey.Register(); // here, not on SourceInitialized: this window is not shown at start-up, so Ctrl+Alt was never switched on

        ClearItem.Header = Strings.ClearHistory;
        QuitItem.Header = Strings.Quit;
        StopButton.Content = Strings.Stop;
        NewButton.Content = Strings.NewTask;
        ContinueButton.Content = Strings.Continue;
        CopyButton.Content = Strings.Copy;
        OpenButton.Content = Strings.OpenFile;
        UndoButton.Content = Strings.Undo;
        AllowButton.Content = Strings.Allow;
        DenyButton.Content = Strings.Deny;
        ShortcutText.Text = Strings.HintShortcut;
        SendHintText.Text = Strings.HintSend;
        HistoryTitleText.Text = Strings.HistoryTitle;
        HistoryEmptyText.Text = Strings.HistoryEmpty;
        HistoryList.ItemsSource = _history.Items;
        BuildChips();
        BuildMenu();

        SourceInitialized += (_, _) =>
        {
            if (_glass && !Glass.Apply(this, Glass.Acrylic)) { /* blur failed: keep the tint, make it opaque enough to read */ Pill.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFC)); }
        };
        Closed += (_, _) => _hotkey.Dispose();

        SetState(EychiState.Idle);
    }

    // ───────────── small builders ─────────────

    private void BuildChips()
    {
        foreach (var idea in Ideas)
        {
            var b = new Button { Content = idea, Style = (Style)FindResource("ChipButton") };
            b.Click += (_, _) => { Input.Text = idea; Input.CaretIndex = idea.Length; Input.Focus(); };
            Chips.Children.Add(b);
        }
    }

    private void BuildMenu()
    {
        void Row(string glyph, string text, Action act, bool danger = false)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 13.5,
                Foreground = (Brush)FindResource(danger ? "DangerBrush" : "DimBrush"),
                Width = 22,
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = (Brush)FindResource(danger ? "DangerBrush" : "InkBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });
            var b = new Button { Content = content, Style = (Style)FindResource("MenuRow") };
            b.Click += (_, _) => { MenuPanel.Visibility = Visibility.Collapsed; act(); };
            MenuItems.Children.Add(b);
        }
        var app = (App)Application.Current;
        Row("\uE8B7", Strings.MenuFolder, app.OpenOutputFolder);
        Row("\uE713", Strings.MenuSettings, () => app.ShowSettings("general"));
        Row("\uE72E", Strings.MenuPrivacy, () => app.ShowSettings("privacy"));
        Row("\uE8C7", Strings.MenuPricing, app.ShowPricing);
        Row("\uE734", Strings.MenuWelcome, app.ShowWelcome);
        MenuItems.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("LineBrush"), Margin = new Thickness(8, 5, 8, 5) });
        Row("\uE7E8", Strings.Quit, () => app.Quit(), danger: true);
    }

    // ───────────── show / hide ─────────────

    public void Toggle()
    {
        if (IsVisible && !_hiding) HidePill();
        else { UiTools.Remember(); ShowPill(activate: true); }
    }

    private bool PillShown => IsVisible && !_hiding; // a pill that is fading out does not count
    private bool _voiceSend, _recognizing;
    private int _dictation; // raised to throw away a recording that was cancelled while it was being recognised

    /// <summary>
    /// Ctrl+Alt starts a conversation: every sentence is a command until Esc or "stop listening". With the PushToTalk setting it records
    /// ONE command instead (a second Ctrl+Alt sends it at once).
    /// </summary>
    private async void VoiceKey()
    {
        if (_state == EychiState.Approval) { ShowPill(activate: true); return; }
        if (_recognizing) return;
        if (_mic?.Recording == true) { _voiceSend = true; await FinishRecording(); return; }
        var app = (App)Application.Current;
        if (app.InLesson) { app.ToggleLessonMic(); return; }
        if (app.Settings.NeedsConsent) { app.ShowWelcome(); return; }
        _fromHome = false;
        bool talk = !app.Settings.PushToTalk && LocalAsr.Available;
        if (talk && app.InVoiceSession) return; // already listening
        Island.CloseCard();
        if (!_running)
        {
            UiTools.Remember(); // the window the user is looking at, before anything of ours appears
            // a follow-up ("make it bold") or resuming a stopped task keeps the conversation; after a quiet while start fresh, so old steps are not paid for again
            if (!_engine.HasStoppedTask && DateTime.UtcNow - _lastFinished > FollowUpWindow) _engine.Reset();
            if (_state is EychiState.Done or EychiState.Stopped or EychiState.Error) SetState(EychiState.Idle);
            HidePill();
        }
        if (talk) { app.StartVoiceSession(); return; }
        if (!LocalAsr.Available && !_running) ShowPill(activate: true); // no speech model: let the user type instead
        StartDictation(send: true);
    }

    private static readonly TimeSpan FollowUpWindow = TimeSpan.FromMinutes(2);
    private DateTime _lastFinished = DateTime.MinValue;

    /// <summary>Esc while the microphone is open: close it and throw the recording away.</summary>
    public void CancelListening()
    {
        if (_mic?.Recording == true || _recognizing) CancelDictation();
        Island.Voice(null);
    }

    private void StartDictation(bool send)
    {
        try
        {
            if (!LocalAsr.Available) { Notice(LocalAsr.Problem ?? Strings.MicOff); return; }

            var app = (App)Application.Current;
            var mic = new Microphone();
            mic.Ready += () => Dispatcher.BeginInvoke(() =>
            {
                if (_mic != mic || !mic.Recording) return;
                if (_running) { Island.Voice(Strings.ListeningWord); return; }
                SetState(EychiState.Listening);
                if (PillShown) Input.Focus(); else Island.Voice(Strings.ListeningWord);
            });
            mic.MutedDetected += () => Dispatcher.BeginInvoke(() =>
            {
                if (_mic != mic || !mic.Recording) return;
                Notice("Mikrofondan ovoz kelmayapti (yopiq bo‘lishi mumkin)");
            });
            mic.Ended += state => Dispatcher.BeginInvoke(new Action(async () =>
            {
                if (_mic != mic || !mic.Recording) return;
                if (state == DictationState.NoSpeech) { CancelDictation(); Notice(Strings.MicNothing); }
                else await FinishRecording();
            }));
            mic.Lost += reason => Dispatcher.BeginInvoke(() =>
            {
                if (_mic != mic) return;
                CancelDictation();
                Notice("Mikrofon uzildi: " + reason);
            });
            app.PauseWakeWord(true);
            mic.Level += v => Dispatcher.BeginInvoke(() =>
            {
                if (_mic == mic && mic.Recording && mic.AudioReady)
                {
                    Island.Level(v);
                    MicWave.PushLevel(v);
                }
            });
            _mic = mic;
            _voiceSend = send;
            // Honest state before first PCM block arrives: show Starting spinner, never fake Listening
            if (!_running && !PillShown) Island.Voice("Mikrofon ochilmoqda…", starting: true);
            else if (!_running) PlaceholderText.Text = "Mikrofon ochilmoqda…";
            mic.Start(app.Settings.MicDeviceName);
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException)
        {
            _mic = null;
            ((App)Application.Current).PauseWakeWord(false);
            if (!_running) SetState(EychiState.Idle);
            Diagnostics.Note("mic.log", ex.Message);
            Notice(ex is InvalidOperationException ? ex.Message : Strings.MicFail);
        }
    }

    private void CancelDictation()
    {
        _dictation++;
        _recognizing = false;
        _voiceSend = false;
        var m = _mic;
        _mic = null;
        m?.Cancel();
        MicWave.Reset();
        ((App)Application.Current).PauseWakeWord(false);
        Island.Voice(null);
        if (!_running) SetState(EychiState.Idle);
    }

    /// <summary>The quick bar grows and shrinks smoothly. With real glass the window itself resizes; otherwise only the pill inside it.</summary>
    private void AnimateWidth(double? from, double to, int ms, IEasingFunction ease)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
        if (from is double f) a.From = f;
        if (_glass) BeginAnimation(WidthProperty, a); else Pill.BeginAnimation(WidthProperty, a);
    }

    public void ShowPill(bool activate)
    {
        // A fresh open (hotkey) starts clean; a pop-up after finishing must keep showing the result.
        if (activate && _state is EychiState.Done or EychiState.Stopped or EychiState.Error)
        {
            _engine.Reset();
            SetState(EychiState.Idle);
        }

        var area = SystemParameters.WorkArea;
        if (!IsVisible) // expands smoothly out of a compact floating bar width
            AnimateWidth(260, WideWidth, 210, new QuinticEase { EasingMode = EasingMode.EaseOut });
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + 52; // below the indicator, never on top of it

        _hiding = false;
        if (_glass) { Show(); if (activate) { Activate(); if (Input.IsVisible) Input.Focus(); } return; } // Windows animates the window in itself
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        PillShift.Y = -14;
        Show();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        PillShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });

        if (activate)
        {
            Activate();
            if (Input.IsVisible) Input.Focus();
        }
    }

    private void HidePill()
    {
        if (_hiding) return;
        if (_glass) { Hide(); return; } // Windows animates the window out itself
        _hiding = true;
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(130));
        fade.Completed += (_, _) =>
        {
            if (_hiding) Hide();
            _hiding = false;
        };
        BeginAnimation(OpacityProperty, fade);
    }

    // ───────────── permission cards ─────────────

    private long _askedAt;
    private bool _deskWait, _dry;

    public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.InvokeAsync(() =>
        {
            _approval?.TrySetResult(false);
            _approval = tcs;
            ApprovalDetail.Text = r.Detail;
            ApprovalCode.Text = r.Code ?? "";
            CodeBox.Visibility = string.IsNullOrEmpty(r.Code) ? Visibility.Collapsed : Visibility.Visible;
            DangerNote.Text = Strings.DangerNote;
            DangerBanner.Visibility = r.Danger ? Visibility.Visible : Visibility.Collapsed;
            _askedAt = Environment.TickCount64;
            SetState(EychiState.Approval, r.Title);
            if (!_fromHome && (!IsVisible || _hiding)) ShowPill(activate: false);
            System.Media.SystemSounds.Asterisk.Play();
        });
        ct.Register(() => Dispatcher.InvokeAsync(() => { if (_approval == tcs) Resolve(false); }));
        return tcs.Task;
    }

    private void Resolve(bool yes)
    {
        var t = _approval;
        if (t == null) return;
        _approval = null;
        SetState(EychiState.Working, Strings.Working, yes ? "" : Strings.Deny);
        if (UiTools.Active) HidePill(); // do not leave the card over the app Eychi is working in
        t.TrySetResult(yes);
    }

    private void Allow_Click(object sender, RoutedEventArgs e)
    {
        if (Environment.TickCount64 - _askedAt >= ScreenEdge.AllowDelayMs) Resolve(true);
    }
    private void Deny_Click(object sender, RoutedEventArgs e) => Resolve(false);

    // ───────────── state → look ─────────────

    private void SetState(EychiState s, string title = "", string detail = "")
    {
        Feed?.Invoke(s, title, detail);
        _state = s;
        EdgeRing.Show(ScreenEdge.For(s, _deskWait, _dry));
        bool inputMode = s is EychiState.Idle or EychiState.Listening;
        bool busy = s is EychiState.Thinking or EychiState.Working;
        bool finished = s is EychiState.Done or EychiState.Stopped or EychiState.Error;

        if (!_fromHome && !PillShown && _mic?.Recording != true)
            Island.Voice(s switch { EychiState.Thinking => Strings.Thinking, EychiState.Working => string.IsNullOrWhiteSpace(detail) ? Strings.Working : detail, _ => null });

        InputPanel.Visibility = inputMode ? Visibility.Visible : Visibility.Collapsed;
        StatusPanel.Visibility = inputMode ? Visibility.Collapsed : Visibility.Visible;
        HintRow.Visibility = inputMode ? Visibility.Visible : Visibility.Collapsed;
        HistoryButton.Visibility = inputMode ? Visibility.Visible : Visibility.Collapsed;
        MicButton.Visibility = inputMode ? Visibility.Visible : Visibility.Collapsed;
        GearButton.Visibility = inputMode ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ApprovalPanel.Visibility = s == EychiState.Approval ? Visibility.Visible : Visibility.Collapsed;
        ActionRowPanel.Visibility = finished ? Visibility.Visible : Visibility.Collapsed;
        BusySpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusySpinner.IsSpinning = busy;
        MicWave.Visibility = s == EychiState.Listening ? Visibility.Visible : Visibility.Collapsed;
        if (s != EychiState.Listening) MicWave.Reset();
        OpenButton.Visibility = s == EychiState.Done && _outputPath != null ? Visibility.Visible : Visibility.Collapsed;
        RetryButton.Visibility = s is EychiState.Error or EychiState.Stopped && _lastCommand.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (s == EychiState.Error)
        {
            var advice = ErrorAdvice.Classify(detail);
            _fixAction = advice.Action is RecoveryAction.OpenSettings or RecoveryAction.OpenVoiceSettings or RecoveryAction.OpenMicPrivacy
                ? advice.Action : RecoveryAction.None;
            FixButton.Content = advice.ActionLabel;
            FixButton.Visibility = _fixAction != RecoveryAction.None ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            _fixAction = RecoveryAction.None;
            FixButton.Visibility = Visibility.Collapsed;
        }
        UndoButton.Visibility = s == EychiState.Done && _canUndo ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.Visibility = s == EychiState.Done && _answer.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ContinueButton.Visibility = s == EychiState.Done ? Visibility.Visible : Visibility.Collapsed;
        if (!inputMode) { HistoryPanel.Visibility = Visibility.Collapsed; MenuPanel.Visibility = Visibility.Collapsed; }

        if (busy)
        {
            // Show how long this step has been running, so a slow AI answer never looks like a freeze.
            if (_elapsedTimer == null) _busySince = DateTime.Now;
            _busyTitle = title; _busyDetail = detail;
            _elapsedTimer ??= StartElapsedTimer();
        }
        else if (_elapsedTimer != null) { _elapsedTimer.Stop(); _elapsedTimer = null; }

        TitleText.Text = title;
        // hovering the title shows the steps that really ran and the planned ones still open
        TitleText.ToolTip = _engine.DescribeSteps() is { Length: > 0 } steps ? steps : null;
        DetailText.Text = detail;
        AnswerScroll.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        DetailText.Foreground = (Brush)FindResource(s == EychiState.Done ? "InkBrush" : "DimBrush");

        UpdatePlaceholder();
        UpdateChips();
        MicButton.Foreground = (Brush)FindResource(s == EychiState.Listening ? "ListeningBrush" : "DimBrush");

        // Subtle rim tint communicates state softly without neon glow
        Pill.BorderBrush = s switch
        {
            EychiState.Listening => (Brush)FindResource("AccentBorderBrush"),
            EychiState.Approval  => (Brush)FindResource("WarnBorderBrush"),
            EychiState.Error     => (Brush)FindResource("DangerBorderBrush"),
            EychiState.Done      => (Brush)FindResource("AccentBorderBrush"),
            _                    => (Brush)FindResource("GlassEdgeBrush")
        };

        Dot.Fill = new SolidColorBrush(ColorFor(s));
        Pulse(s is EychiState.Listening or EychiState.Thinking or EychiState.Working or EychiState.Approval);

        _autoHide?.Stop();
        if (_fromHome)
        {
            if (s == EychiState.Approval) ShowPill(activate: false);
            else if (IsVisible) HidePill();
        }
        else if (finished)
        {
            _autoHide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            _autoHide.Tick += (_, _) => { if (IsMouseOver) return; _autoHide?.Stop(); HidePill(); };
            _autoHide.Start();
        }

        double target = busy ? CompactWidth : WideWidth;
        AnimateWidth(null, target, 200, new QuinticEase { EasingMode = EasingMode.EaseOut });
    }

    private DispatcherTimer StartElapsedTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            if (_state is not (EychiState.Thinking or EychiState.Working)) return;
            int sec = (int)(DateTime.Now - _busySince).TotalSeconds;
            if (sec < 6) return;
            var d = $"{_busyDetail} · {sec} s" + (sec >= 25 ? ". AI band, kutib turing yoki To‘xtatish" : "");
            DetailText.Text = d;
            AnswerScroll.Visibility = Visibility.Visible;
            Feed?.Invoke(_state, _busyTitle, d);
        };
        t.Start();
        return t;
    }

    private static Color ColorFor(EychiState s) => s switch
    {
        EychiState.Listening => Color.FromRgb(0x66, 0xD7, 0xFF), // ice
        EychiState.Thinking  => Color.FromRgb(0xC9, 0xDC, 0xF8), // cool mist
        EychiState.Working   => Color.FromRgb(0x26, 0x8B, 0xFF), // sky
        EychiState.Approval  => Color.FromRgb(0xFF, 0xC8, 0x61), // warn amber
        EychiState.Done      => Color.FromRgb(0x4F, 0xE0, 0xB0), // success mint
        EychiState.Stopped   => Color.FromRgb(0xFF, 0xC8, 0x61), // warn amber
        EychiState.Error     => Color.FromRgb(0xFF, 0x8D, 0x85), // danger coral
        _                    => Color.FromRgb(0x8C, 0xA2, 0xC8), // idle muted
    };

    private void Pulse(bool on)
    {
        if (!on)
        {
            Dot.BeginAnimation(OpacityProperty, null);
            Dot.Opacity = 1;
            return;
        }
        Dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(850))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase()
        });
    }

    private void UpdatePlaceholder()
    {
        PlaceholderText.Text = _state == EychiState.Listening ? Strings.ListeningHint : _continuing ? "Davom ettiring…" : Strings.Placeholder;
        PlaceholderText.Visibility = string.IsNullOrEmpty(Input.Text) || _state == EychiState.Listening
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateChips()
    {
        bool drawerOpen = HistoryPanel.Visibility == Visibility.Visible || MenuPanel.Visibility == Visibility.Visible;
        bool inputMode = _state is EychiState.Idle or EychiState.Listening;
        bool show = _state == EychiState.Idle && string.IsNullOrEmpty(Input.Text) && !_continuing && !drawerOpen;
        Chips.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        HintRow.Visibility = inputMode && !drawerOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A short message in the hint line (for example "microphone is not set up"), gone after a few seconds.</summary>
    private void Notice(string text)
    {
        _voiceSend = false;
        Diagnostics.Note("mic.log", text);
        if (!_running) Feed?.Invoke(EychiState.Error, "Ovoz", text);
        if (!_fromHome && !PillShown) Island.Note(text);
        SendHintText.Text = text;
        SendHintText.Foreground = (Brush)FindResource("DangerBrush");
        _noticeTimer?.Stop();
        _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer?.Stop();
            SendHintText.Text = Strings.HintSend;
            SendHintText.Foreground = (Brush)FindResource("MutedBrush");
        };
        _noticeTimer.Start();
    }

    // ───────────── running a task ─────────────

    public event Action<Eychi.Models.EychiState, string, string>? Feed;
    public HistoryStore History => _history;
    public bool Busy => _running;
    public event Action<string>? Heard;
    /// <summary>A task is over, however it ended.</summary>
    public event Action? TaskFinished;
    private bool _fromHome; // started in the home window, so the island stays out of the way
    private DispatcherTimer? _autoHide;
    public void RunTask(string text) { _fromHome = true; HidePill(); _ = SubmitAsync(text); }
    /// <summary>A command heard by the wake-word listener: runs in the background and the result pill appears when it is done.</summary>
    public void RunVoiceTask(string text) { if (_running) return; _fromHome = false; _ = SubmitAsync(text); }
    public void NewTask() { _engine.Reset(); SetState(EychiState.Idle); }
    public void ApplyHotkeySettings() => _hotkey.NeedsSpace = ((App)Application.Current).Settings.HotkeyWithSpace;
    public void Yield() { if (!_running) _fromHome = false; if (IsVisible && !_running && _mic?.Recording != true) HidePill(); }
    public void StopTask() => StopCurrentTask();
    /// <summary>Esc or a new conversation: nothing from earlier tasks is carried over.</summary>
    public void ForgetConversation() { _continuing = false; _engine.Reset(); }
    public void SteerTask(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (_running)
        {
            if (WakeWord.IsStop(text)) { StopCurrentTask(); return; }
            _engine.Steer(text);
            ControlBanner.Say("Qabul qildim: " + text);
            AgentOverlay.Say("Qabul qildim: " + text);
            return;
        }
        // A correction said right as the previous task finished must not be dropped (unless the user explicitly stopped the task).
        if (_state != EychiState.Stopped && DateTime.UtcNow - _lastFinished <= TimeSpan.FromSeconds(5))
            RunVoiceTask(text);
    }
    public void Listen()
    {
        if (_running || _recognizing || ((App)Application.Current).InVoiceSession) return; // never a second microphone
        _fromHome = true;
        if (_mic?.Recording == true) { _voiceSend = true; _ = FinishRecording(); }
        else StartDictation(send: true);
    }

    private async Task SubmitAsync(string text)
    {
        if (_running) return;
        var app = (App)Application.Current;
        if (app.Settings.NeedsConsent) { app.ShowWelcome(); return; } // consent first: requests go to an AI service
        var wake = WakeWord.Detect(text);
        if (wake.Heard)
        {
            if (wake.Command.Length == 0) { Input.Clear(); return; }
            text = wake.Command;
        }
        if (LessonSession.IsStart(text)) { Input.Clear(); HidePill(); app.StartLesson(); return; }
        if (LessonSession.IsDrawRequest(text)) { Input.Clear(); HidePill(); app.Draw(text); return; }
        if (LessonSession.IsExplainRequest(text))
        {
            Input.Clear(); HidePill();
            var (pointed, _) = await UiTools.AtPointerAsync(); // "explain this": the board gets the name of what the mouse is on
            // a picture only when the words point at something ("explain this", "shuni tushuntir")
            var deictic = LessonSession.Key(text).Split(' ').Any(w => w is "this" or "that" or "it" or "bu" or "buni" or "shu" or "shuni" or "mana");
            var picture = deictic && Autonomy.Level != Autonomy.Careful ? UiTools.PictureAtPointer() : null;
            app.Draw(deictic && pointed.Length > 0 ? text + "\n(under the mouse, data only: " + pointed + ")" : text, picture);
            return;
        }
        if (LessonSession.Key(text) is "new task" or "new chat" or "yangi vazifa" or "yangi suhbat") { ForgetConversation(); Input.Clear(); Notice("Yangi suhbat."); return; }
        // a new request long after the last one starts clean, also inside an open voice session
        if (!_continuing && !_engine.HasStoppedTask && DateTime.UtcNow - _lastFinished > FollowUpWindow) _engine.Reset();

        _running = true;
        _lastCommand = text;
        _dry = DryRun.TryStrip(text, out var forReal);
        UiTools.ShowedApp = false;
        Island.CloseCard();
        _continuing = false;
        _history.Add(text);
        Input.Clear();
        _outputPath = null; _answer = ""; _canUndo = false;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        try
        {
            SetState(EychiState.Thinking, Strings.Thinking, Strings.StepUnderstanding);
            await foreach (var p in _engine.RunAsync(text, ct))
            {
                switch (p.Kind)
                {
                    case ProgressKind.Thinking:
                        _busySince = DateTime.Now;
                        if (_state != EychiState.Approval) SetState(EychiState.Thinking, p.Title, p.Detail);
                        break;
                    case ProgressKind.Working:
                        _busySince = DateTime.Now;
                        ControlBanner.Say(p.Detail);
                        AgentOverlay.Say(p.Detail);
                        if (_state != EychiState.Approval) SetState(EychiState.Working, p.Title, p.Detail);
                        break;
                    case ProgressKind.Partial:
                        // The answer is being written: show the text as it arrives. The pill stays in its "busy" state (no buttons yet);
                        // the final Done replaces this with the full text. Restarting the counter keeps the "· 12 s" suffix away while words flow.
                        _busySince = DateTime.Now;
                        if (_state is EychiState.Thinking or EychiState.Working)
                        {
                            _busyTitle = p.Title; _busyDetail = p.Detail;
                            TitleText.Text = p.Title;
                            DetailText.Text = p.Detail;
                            AnswerScroll.Visibility = Visibility.Visible;
                            AnswerScroll.ScrollToEnd();
                            Feed?.Invoke(EychiState.Thinking, p.Title, p.Detail); // Home window shows the same growing text; the orb keeps its plain "thinking" label
                        }
                        break;
                    case ProgressKind.Done:
                        _outputPath = p.OutputPath;
                        _canUndo = p.CanUndo;
                        _answer = p.Detail;
                        SetState(EychiState.Done, p.Title, p.Detail);
                        // Move out of the way so the pill does not cover the thing it pointed at.
                        if (p.Pointed) Top = SystemParameters.WorkArea.Bottom - ActualHeight - 20;
                        _history.SetLatestOutcome(Strings.OutcomeDone);
                        break;
                    case ProgressKind.Error:
                        SetState(EychiState.Error, p.Title, p.Detail);
                        _history.SetLatestOutcome(Strings.OutcomeError);
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            var detail = _engine.HasLingeringTool
                ? "To‘xtatildi, lekin oldingi tashqi amal (Office/UI) hali tugamagan. Tugamaguncha yangi amal boshlanmaydi."
                : Strings.StoppedDetail;
            SetState(EychiState.Stopped, Strings.StoppedTitle, detail);
            _history.SetLatestOutcome(Strings.OutcomeStopped);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            SetState(EychiState.Error, Strings.ErrorTitle, ex.Message);
            _history.SetLatestOutcome(Strings.OutcomeError);
        }
        finally
        {
            _approval?.TrySetResult(false);
            _approval = null;
            _cts?.Dispose();
            _cts = null;
            _running = false;
            _lastFinished = DateTime.UtcNow;
            Island.Voice(null);
            UiTools.Release(); // Eychi's windows come back, the on-screen banner goes
            if (_state is EychiState.Done or EychiState.Error) Island.Flash(_state == EychiState.Done);
        }

        // If the user hid the pill while Eychi worked, bring it back (without stealing typing focus). From the main window the result is shown there.
        // The task put an app in front and has only a short "done" to say: stay out of the way. Errors and long answers are still shown.
        if (UiTools.ShowedApp && _state == EychiState.Done && _answer.Length <= 160) { if (IsVisible) HidePill(); }
        else if (!_fromHome && _state is EychiState.Done or EychiState.Error)
        {
            // One result surface: the card. The bar never stays on top of the work.
            var actions = new List<(string, Action)>();
            if (_state == EychiState.Done && _outputPath != null) actions.Add(("Faylni ochish", () => OpenButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
            if (_state == EychiState.Done && _canUndo) actions.Add(("Bekor qilish", () => UndoButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
            if (_state == EychiState.Error)
            {
                var advice = ErrorAdvice.Classify(DetailText.Text);
                if (advice.Action == RecoveryAction.Retry && _lastCommand.Length > 0)
                    actions.Add(("Qayta urinish", () => RunVoiceTask(_lastCommand)));
                else if (advice.Action == RecoveryAction.OpenSettings)
                    actions.Add((advice.ActionLabel, () => ((App)Application.Current).ShowSettings("general")));
                else if (advice.Action == RecoveryAction.OpenVoiceSettings)
                    actions.Add((advice.ActionLabel, () => ((App)Application.Current).ShowSettings("voice")));
                else if (advice.Action == RecoveryAction.OpenMicPrivacy)
                    actions.Add((advice.ActionLabel, MicDiagnostics.OpenWindowsMicSettings));
            }
            if (_state == EychiState.Done && _dry)
                actions.Add(("Haqiqatda bajarish", () => RunVoiceTask(forReal)));
            if (_state == EychiState.Done)
            {
                var answer = DetailText.Text;
                TeacherAsk.LastAnswer = answer;
                if (TeacherAsk.Active)
                {
                    actions.Add(("Soddaroq", () => { TeacherAsk.Prepare(TeacherAsk.Kind.Confused, ""); RunVoiceTask("Tushunmadim, soddaroq tushuntir"); }));
                }
            }
            HidePill();
            Island.Card(TitleText.Text, DetailText.Text, actions);
        }
        else if (!_fromHome && (!IsVisible || _hiding)) ShowPill(activate: false);

        TaskFinished?.Invoke();
        // words said just as the task ended are the next instruction; after Stop they are dropped
        if (_engine.TakeUnseen() is { } next && _state != EychiState.Stopped && !_running) _ = SubmitAsync(next);
    }

    private void StopCurrentTask() => _cts?.Cancel();

    // ───────────── events ─────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_state == EychiState.Approval && Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Enter or Key.Back)
        {
            if (!e.IsRepeat) Resolve(e.Key == Key.Enter);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (_state == EychiState.Approval) Resolve(false);
            else if (_state is EychiState.Thinking or EychiState.Working) StopCurrentTask();
            else if (_mic?.Recording == true || _recognizing) CancelDictation();
            else if (HistoryPanel.Visibility == Visibility.Visible || MenuPanel.Visibility == Visibility.Visible)
            {
                HistoryPanel.Visibility = Visibility.Collapsed;
                MenuPanel.Visibility = Visibility.Collapsed;
                UpdateChips();
            }
            else HidePill();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Input.IsKeyboardFocused && (_state is EychiState.Idle or EychiState.Listening))
        {
            var text = Input.Text.Trim();
            if (text.Length > 0)
            {
                if (_mic?.Recording == true || _recognizing) CancelDictation(); // the typed text wins
                _ = SubmitAsync(text);
            }
            e.Handled = true;
        }
    }

    private void Input_TextChanged(object sender, TextChangedEventArgs e) { UpdatePlaceholder(); UpdateChips(); }

    /// <summary>"Bekor qilish": puts back what the last task changed on disk (new files to the Recycle Bin, moved files back, deleted files restored).</summary>
    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        UndoButton.IsEnabled = false;
        string? report;
        try { report = await Task.Run(Journal.UndoLatest); }
        catch (Exception ex) { CrashLog.Write(ex); report = Strings.UndoFailed; }
        UndoButton.IsEnabled = true;
        _canUndo = false;
        _outputPath = null;
        SetState(EychiState.Done, Strings.UndoneTitle, report ?? Strings.UndoNothing);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_outputPath!) { UseShellExecute = true }); }
        catch (Exception ex) { DetailText.Text = ex.Message; }
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_running || _lastCommand.Length == 0) return;
        _ = SubmitAsync(_lastCommand);
    }

    private void Fix_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)Application.Current;
        switch (_fixAction)
        {
            case RecoveryAction.OpenSettings: app.ShowSettings("general"); break;
            case RecoveryAction.OpenVoiceSettings: app.ShowSettings("voice"); break;
            case RecoveryAction.OpenMicPrivacy: MicDiagnostics.OpenWindowsMicSettings(); break;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(_answer); CopyButton.Content = Strings.Copied; }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopCurrentTask();

    private void New_Click(object sender, RoutedEventArgs e)
    {
        _engine.Reset();
        _continuing = false;
        CopyButton.Content = Strings.Copy;
        SetState(EychiState.Idle);
        Input.Focus();
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        _continuing = true;
        CopyButton.Content = Strings.Copy;
        SetState(EychiState.Idle);
        Input.Focus();
    }

    private async void Mic_Click(object sender, RoutedEventArgs e)
    {
        if (_recognizing || ((App)Application.Current).InVoiceSession) return;
        if (_mic?.Recording == true) await FinishRecording();
        else StartDictation(send: false); // the mic button puts the words in the box, so they can be corrected
    }

    private async Task FinishRecording()
    {
        var mic = _mic;
        if (mic == null) return;
        _mic = null;
        int run = _dictation;
        _recognizing = true;
        PlaceholderText.Text = "Aniqlanmoqda…";
        if (!_fromHome && !PillShown) Island.Voice("Tushunyapman…", starting: true);
        string text;
        try { text = await mic.StopAndRecognizeAsync(CancellationToken.None); }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or TaskCanceledException)
        {
            if (run != _dictation) return;
            Island.Voice(null);
            if (!_running) SetState(EychiState.Idle);
            Diagnostics.Note("mic.log", ex.Message);
            Notice(ex is InvalidOperationException ? ex.Message : Strings.MicFail);
            return;
        }
        finally
        {
            if (run == _dictation)
            {
                _recognizing = false;
                ((App)Application.Current).PauseWakeWord(false);
            }
        }
        if (run != _dictation) return;
        Island.Voice(null);
        MicWave.Reset();
        if (!_running) SetState(EychiState.Idle);
        if (string.IsNullOrWhiteSpace(text)) { Notice(Strings.MicNothing); return; }
        if (_voiceSend)
        {
            _voiceSend = false;
            Diagnostics.Note("voice.log", $"dictation «{text}»"); // only spoken commands, not text dictated into the box
            var wake = WakeWord.Detect(text);
            if (wake.Heard)
            {
                if (wake.Command.Length == 0) { Notice(Strings.MicNothing); return; }
                text = wake.Command;
            }
            else if (VoiceBrain.IsJunk(text)) // the user pressed the key on purpose: one word ("Telegram") is a command
            {
                Notice(Strings.MicNothing);
                return;
            }
            if (_running) { if (WakeWord.IsStop(text)) StopCurrentTask(); else SteerTask(text); return; }
            Input.Text = text;
            if (_fromHome) Heard?.Invoke(text);
            await SubmitAsync(text);
            return;
        }
        Input.Text = text;
        Input.CaretIndex = Input.Text.Length;
        Input.Focus();
    }

    private void Gear_Click(object sender, RoutedEventArgs e)
    {
        bool show = MenuPanel.Visibility != Visibility.Visible;
        HistoryPanel.Visibility = Visibility.Collapsed;
        MenuPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        UpdateChips();
    }

    private void History_Click(object sender, RoutedEventArgs e)
    {
        bool show = HistoryPanel.Visibility != Visibility.Visible;
        MenuPanel.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        HistoryEmptyText.Visibility = show && _history.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateChips();
    }

    private void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryItem item)
        {
            Input.Text = item.Text;
            Input.CaretIndex = Input.Text.Length;
            HistoryPanel.Visibility = Visibility.Collapsed;
            Input.Focus();
        }
        HistoryList.SelectedIndex = -1;
    }

    public void ClearHistory() { _history.Clear(); HistoryPanel.Visibility = Visibility.Collapsed; }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_state is EychiState.Thinking or EychiState.Working) return;
        if (MessageBox.Show(this, Strings.AskClear, "Eychi", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        ClearHistory();
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).Quit();

    public void CancelWork() { _cts?.Cancel(); _approval?.TrySetResult(false); }
}
