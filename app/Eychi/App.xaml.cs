using System.Windows;
using System.Windows.Threading;
using Eychi.Services;

namespace Eychi;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _showSignal;
    private Tray? _tray;
    private MainWindow? _main;
    private readonly Dictionary<Type, Window> _open = new();

    public AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, "Eychi.SingleInstance", out bool isFirst);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Eychi.ShowSignal");
        if (!isFirst)
        {
            // A second launch just asks the running Eychi to show itself.
            _showSignal.Set();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write(args.Exception);
            MessageBox.Show("Kutilmagan xatolik yuz berdi, lekin Eychi ishlashda davom etadi.\n\n" + args.Exception.Message +
                            "\n\nBatafsil: " + CrashLog.FilePath, "Eychi", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) CrashLog.Write(ex); };
        TaskScheduler.UnobservedTaskException += (_, args) => { CrashLog.Write(args.Exception); args.SetObserved(); };

        Settings = AppSettings.Load();
        LocalAsr.Script = Settings.VoiceScript;
        Autonomy.Level = Autonomy.Normalize(Settings.AutonomyLevel);
        PointerMotion.Speed = Settings.FastPointer ? 3.0 : 2.0;
        DocReader.OcrImage = FileOcr.ReadImageAsync;
        DocReader.OcrPdf = FileOcr.ReadPdfAsync;
        _main = new MainWindow();

        _tray = new Tray(
            show: () => Dispatcher.Invoke(ShowHome),
            settings: () => Dispatcher.Invoke(() => ShowSettings("general")),
            privacy: () => Dispatcher.Invoke(() => ShowSettings("privacy")),
            pricing: () => Dispatcher.Invoke(ShowPricing),
            welcome: () => Dispatcher.Invoke(ShowWelcome),
            folder: () => Dispatcher.Invoke(OpenOutputFolder),
            quit: () => Dispatcher.Invoke(Quit));

        var waiter = new Thread(() =>
        {
            while (_showSignal!.WaitOne()) Dispatcher.BeginInvoke(ShowHome);
        }) { IsBackground = true, Name = "EychiShowSignal" };
        waiter.Start();

        ShowHome(); // everything (chat, settings, pricing, welcome) lives inside this one window
        if (Settings.NeedsConsent) ShowWelcome();
        // no DeepSeek key yet: open the key box at once instead of failing on the first command
        if (!Settings.NeedsConsent && Eychi.Services.DeepSeek.Key() is null) ShowSettings("general");

        // Defer heavy startup work (PowerShell Get-StartApps and 41 MB TinyASR load) until after the first window frame paints.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            UiTools.WarmApps();
            LocalAsr.Warmup();
            // note installed and updated apps once in the background, well after startup
            _ = Task.Run(async () => { await Task.Delay(30_000); Eychi.Services.AppInventory.Refresh(); });
            if (!Settings.NeedsConsent) ApplyVoiceSettings();
        });
    }

    // ───────────── windows ─────────────

    private T Single<T>(Func<T> make) where T : Window
    {
        if (_open.TryGetValue(typeof(T), out var w) && w.IsLoaded) { if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); return (T)w; }
        var win = make();
        _open[typeof(T)] = win;
        win.Closed += (_, _) => _open.Remove(typeof(T));
        var content = win.Content as UIElement;
        if (content != null) content.Opacity = 0;
        win.Show();
        win.Activate();
        // Smooth fade-in starting from 0 before first paint (eliminates frame-0 flash)
        content?.BeginAnimation(UIElement.OpacityProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = Motion.Smooth });
        return win;
    }

    public void ShowSettings(string page)
    {
        ShowHome();
        Single(() => new HomeWindow(_main!)).OpenSettings(page);
    }
    public HomeWindow ShowHome() => Single(() => new HomeWindow(_main!));
    public void ShowPricing() => ShowHome().OpenPricing();
    public void ShowWelcome() => ShowHome().OpenWelcome();

    // ───────────── wake word: "Eychi, ..." ─────────────

    private VoiceLoop? _voice;
    private ListeningOrb? _orb;
    private readonly ConversationSession _talk = new();
    private bool _session => _talk.Active;
    private int _voiceEpoch;
    private Action? _taskEnded;
    private Action<Eychi.Models.EychiState, string, string>? _orbFeed;
    public bool InVoiceSession => _session;
    private bool VoiceUiActive => _session || _lesson != null;

    /// <summary>Ctrl+Alt: listen until Esc, no "Eychi" needed. False if the microphone or the speech model is not available.</summary>
    public bool StartVoiceSession()
    {
        if (Settings.NeedsConsent) return false;
        var check = MicDiagnostics.ValidateCaptureReady(Settings.MicDeviceName);
        if (!check.Ok)
        {
            Island.Note(check.Message ?? Strings.MicFail, 3600);
            _tray?.Balloon("Eychi: mikrofon", check.Message ?? Strings.MicFail);
            return false;
        }
        _lastHeard = DateTime.UtcNow;
        if (_talk.Active)
        {
            if (_voice != null) _orb?.Set(_voice.AudioReady ? OrbMode.Listening : OrbMode.Starting);
            return true;
        }
        if (Settings.Precapture) _ = DeepSeek.WarmAsync(CancellationToken.None);
        _main?.ForgetConversation();
        bool ok = _talk.Start(() =>
        {
            if (_voice == null) ApplyVoiceSettings(prechecked: true);
            else
            {
                _voice.Session = true;
                _orb?.Set(_voice.AudioReady ? OrbMode.Listening : OrbMode.Starting);
            }
            return _voice != null;
        });
        if (ok) _lastHeard = DateTime.UtcNow;
        return ok;
    }

    // ───────────── lesson mode: the teacher talks, the board draws ─────────────

    private LessonSession? _lesson;
    private BoardWindow? _board;
    private System.Net.Http.HttpClient? _lessonHttp;
    private bool _sessionBeforeLesson;
    private bool _recoveringMic;
    private CancellationTokenSource? _micRecoveryCts;
    private string _lastCmd = "";
    private DateTime _lastCmdAt = DateTime.MinValue;
    public bool InLesson => _lesson != null;

    public void StartLesson()
    {
        if (_lesson != null) { _board?.Activate(); return; }
        if (Settings.NeedsConsent) { ShowWelcome(); return; }

        _lessonHttp?.Dispose();
        var http = _lessonHttp = new System.Net.Http.HttpClient(DeepSeek.Shared, disposeHandler: false);
        var ai = new DeepSeek(http);
        var lesson = new LessonSession(async (payload, onDelta, onReset, ct) =>
        {
            var reply = await ai.Send(payload, onDelta, onReset, ct);
            var (hit, miss, output) = CostMeter.Tokens(reply.Usage);
            if (hit + miss + output > 0) CostMeter.Add(CostMeter.Price(hit, miss, output, DateTime.UtcNow));
            return reply;
        }, () => CostMeter.OverLimit);
        var board = new BoardWindow(lesson);
        lesson.Changed += board.Render;
        lesson.Status += board.Say;
        lesson.SaveRequested += board.SaveNow;
        lesson.CloseRequested += () => Dispatcher.BeginInvoke(() => EndLesson());
        board.Closed += (_, _) => EndLesson();
        _lesson = lesson; _board = board;
        board.Show();
        board.Activate();
        _ = DeepSeek.WarmAsync(CancellationToken.None);

        _sessionBeforeLesson = _session;
        if (_voice == null) StartVoiceSession();
        if (_voice != null) { _voice.Lesson = true; if (_voice.Paused) _voice.ResumeCapture(); }
        else board.Say("Mikrofon ishlamayapti: pastdagi qatorga yozing.");
    }

    public void Draw(string request, string? image = null) { StartLesson(); _lesson?.OnFinal(request, image); }

    public void EndLesson()
    {
        if (_lesson == null) return;
        var lesson = _lesson; var board = _board; var http = _lessonHttp;
        _lesson = null; _board = null; _lessonHttp = null;
        lesson.Dispose();
        http?.Dispose();
        try { board?.Close(); } catch (InvalidOperationException) { /* already closing */ }
        if (_voice != null) { _voice.Lesson = false; if (_voice.Paused) _voice.ResumeCapture(); }
        if (!_sessionBeforeLesson) EndVoiceSession();
    }

    /// <summary>Ctrl+Alt during a lesson: stop or resume listening (while students are answering, for example).</summary>
    public void ToggleLessonMic()
    {
        if (_voice == null) return;
        if (_voice.Paused) _voice.ResumeCapture(); else _voice.SuspendCapture(); // really closes the microphone
        _board?.Say(_voice.Paused ? "Mikrofon to‘xtatildi (Ctrl+Alt: davom etish)" : "Eshityapman");
    }

    /// <summary>Esc anywhere: stop listening, stop the task, take Eychi off the screen.</summary>
    public void CancelAll()
    {
        _main?.CancelListening();
        _main?.StopTask();
        _main?.ForgetConversation();
        EndLesson();
        EndVoiceSession();
        Island.Dismiss();
    }

    /// <summary>The pill's X: everything goes quiet (task, board, microphone, cards) until Ctrl+Alt.</summary>
    public void Dismiss()
    {
        _micRecoveryCts?.Cancel();
        _main?.CancelListening();
        _main?.StopTask();
        _main?.ForgetConversation();
        EndLesson();
        _talk.End();
        StopVoice();
        Island.Dismiss();
    }

    private System.Windows.Threading.DispatcherTimer? _idle;
    private DateTime _lastHeard;

    public void EndVoiceSession()
    {
        if (_lesson != null) { _sessionBeforeLesson = true; EndLesson(); } // Esc ends both
        if (!_session) return;
        _talk.End();
        _main?.StopTask();
        _main?.ForgetConversation();
        if (!Settings.AlwaysListen) StopVoice();
        else if (_voice != null) { _voice.Session = false; _orb?.Set(OrbMode.Hidden); }
    }

    /// <summary>Start or stop the always-listening wake word to match the setting. Never claims Listening until real audio flows.</summary>
    public void ApplyVoiceSettings(bool prechecked = false)
    {
        StopVoice();
        if ((!Settings.AlwaysListen && !_session) || Settings.NeedsConsent || _main == null) return;
        int epoch = ++_voiceEpoch;
        try
        {
            if (!LocalAsr.Available)
            {
                var p = LocalAsr.Problem ?? Strings.AsrMissing;
                Island.Note(p, 3600);
                _tray?.Balloon("Eychi", p);
                return;
            }
            if (!prechecked)
            {
                var check = MicDiagnostics.ValidateCaptureReady(Settings.MicDeviceName);
                if (!check.Ok)
                {
                    Island.Note(check.Message ?? Strings.MicFail, 3600);
                    _tray?.Balloon("Eychi: mikrofon", check.Message ?? Strings.MicFail);
                    return;
                }
            }

            LocalAsr.Script = Settings.VoiceScript;

            var orb = new ListeningOrb();
            var loop = new VoiceLoop
            {
                IsBusy = () => _main.Busy,
                EarlyAct = Settings.EarlyAct,
                Session = _session,
                PreferredDeviceName = Settings.MicDeviceName
            };

            Eychi.Services.ToolContext.Countdown = UiTools.CountdownAsync;
            Eychi.Services.ToolContext.Approved = UiTools.ForgetPointer;
            var pre = Precapture.Instance;
            pre.Snapshot = Settings.Precapture ? (ct => UiTools.PrecaptureAsync(ct)) : null;
            pre.Warm = Settings.Precapture ? (ct => DeepSeek.WarmAsync(ct)) : null;
            pre.Allowed = () => !_main.Busy && Autonomy.Skips(new ApprovalRequest(Strings.UiGrantTitle, Strings.UiGrantDetail));
            loop.WakeHeard += () => { if (epoch == _voiceEpoch) pre.OnWake(); };
            loop.Lesson = _lesson != null;
            loop.Level += v => { if (epoch == _voiceEpoch && _voice == loop) orb.SetLevel(v); };
            loop.PhaseChanged += p => Dispatcher.BeginInvoke(() =>
            {
                if (epoch != _voiceEpoch || _voice != loop || _main.Busy) return;
                if (p == VoiceLoop.Phase.Paused) { orb.Set(OrbMode.Paused); return; }
                // Stay honestly hidden during passive wake-word standby (AlwaysListen && !Session) so the Island
                // never claims "Eshityapman" while ignoring phrases without "Eychi".
                if (!VoiceUiActive && p != VoiceLoop.Phase.Awake) { orb.Set(OrbMode.Hidden); return; }
                _talk.Move(p switch
                {
                    VoiceLoop.Phase.Starting    => TalkState.StartingSession,
                    VoiceLoop.Phase.Hearing     => TalkState.SpeechDetected,
                    VoiceLoop.Phase.Recognizing => TalkState.Transcribing,
                    _                           => TalkState.Listening
                });
                orb.Set(p switch
                {
                    VoiceLoop.Phase.Starting    => OrbMode.Starting,
                    VoiceLoop.Phase.Hearing     => OrbMode.Hearing,
                    VoiceLoop.Phase.Recognizing => OrbMode.Recognizing,
                    VoiceLoop.Phase.Awake       => OrbMode.Awake,
                    _                           => OrbMode.Listening
                });
            });
            loop.PartialText += t => Dispatcher.BeginInvoke(() =>
            {
                if (epoch != _voiceEpoch || _voice != loop) return;
                _lastHeard = DateTime.UtcNow;
                if (_lesson != null) { _board?.Heard(t); _lesson.OnPartial(t); }
                else if (VoiceUiActive && !_main.Busy) orb.SetPartial(t);
            });
            loop.PartialCleared += () => Dispatcher.BeginInvoke(() =>
            {
                if (epoch != _voiceEpoch || _voice != loop || _main.Busy || _lesson != null) return;
                // Only update the Island during an active session; passive standby must NEVER flicker open on noise!
                if (VoiceUiActive && loop.AudioReady) orb.ClearPartial();
            });
            loop.MutedDetected += () => Dispatcher.BeginInvoke(() =>
            {
                if (epoch != _voiceEpoch || _voice != loop) return;
                Island.Note("Mikrofondan ovoz kelmayapti (yopiq bo‘lishi mumkin)", 3800);
            });
            loop.Command += text => Dispatcher.BeginInvoke(() =>
            {
                if (epoch != _voiceEpoch || _voice != loop) return;
                _lastHeard = DateTime.UtcNow;
                if (_lesson != null) { _board?.Heard(text); _lesson.OnFinal(text); }
                else if (_talk.Active ? _talk.Accept(text) : AcceptOutsideSession(text))
                {
                    if (_main.Busy) _main.SteerTask(text);
                    else AskOrRun(text);
                }
            });
            loop.Steer += text => Dispatcher.BeginInvoke(() => { if (epoch == _voiceEpoch && _voice == loop) _main.SteerTask(text); });
            loop.Ignored += () => Dispatcher.BeginInvoke(() => { if (epoch == _voiceEpoch && _voice == loop && _main.Busy) Island.Note(Strings.SayNameToAdd, 3200); });
            loop.StopRequested += () => Dispatcher.BeginInvoke(() => { if (epoch == _voiceEpoch && _voice == loop) _main.StopTask(); });
            loop.EndRequested += () => Dispatcher.BeginInvoke(() => { if (epoch == _voiceEpoch && _voice == loop) CancelAll(); });
            loop.MicLost += msg => Dispatcher.BeginInvoke(() =>
            {
                if (epoch != _voiceEpoch || _voice != loop || _recoveringMic) return;
                Diagnostics.Note("voice.log", "mic lost, recovering: " + msg);
                _ = RecoverMicAsync();
            });
            _taskEnded = () =>
            {
                if (epoch != _voiceEpoch || _voice != loop) return;
                _talk.TaskEnded();
                _lastHeard = DateTime.UtcNow;
                orb.Set(VoiceUiActive ? (loop.AudioReady ? OrbMode.Listening : OrbMode.Starting) : OrbMode.Hidden);
                loop.TaskChanged(false);
            };
            _main.TaskFinished += _taskEnded;
            loop.Problem += msg => Dispatcher.BeginInvoke(() =>
            {
                if (epoch == _voiceEpoch && _voice == loop) _tray?.Balloon("Eychi: ovoz", msg);
            });
            _orbFeed = (state, title, detail) => Dispatcher.BeginInvoke(() =>
            {
                if (epoch != _voiceEpoch || _voice != loop) return;
                switch (state)
                {
                    case Eychi.Models.EychiState.Thinking:
                        if (_main.Busy && !_talk.Move(TalkState.Planning)) _talk.TaskStarted();
                        orb.Set(OrbMode.Busy, "O‘ylayapman…");
                        loop.TaskChanged(true);
                        break;
                    case Eychi.Models.EychiState.Working:
                        _talk.Move(TalkState.Executing);
                        orb.Set(OrbMode.Busy, string.IsNullOrWhiteSpace(detail) ? "Ishlayapman…" : detail);
                        break;
                    case Eychi.Models.EychiState.Done or Eychi.Models.EychiState.Stopped or Eychi.Models.EychiState.Error or Eychi.Models.EychiState.Idle:
                        if (!_main.Busy) { orb.Set(VoiceUiActive ? (loop.AudioReady ? OrbMode.Listening : OrbMode.Starting) : OrbMode.Hidden); loop.TaskChanged(false); }
                        break;
                }
            });
            _main.Feed += _orbFeed;
            _orb = orb; _voice = loop;
            // Honest state: show the Island only during an active session/lesson (hidden in passive wake-word standby).
            if (VoiceUiActive) orb.Set(OrbMode.Starting);
            else orb.Set(OrbMode.Hidden);
            _ = Task.Run(() =>
            {
                try
                {
                    if (epoch != _voiceEpoch || _voice != loop) return;
                    loop.Start();
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (epoch != _voiceEpoch || _voice != loop) return;
                        Diagnostics.Note("voice.log", "start failed: " + ex.Message);
                        StopVoice();
                        // otherwise the session stays "on" with no microphone and Ctrl+Alt does nothing until Esc
                        if (!_recoveringMic && _talk.Active) _talk.End();
                        Island.Note(ex.Message, 3600);
                        _tray?.Balloon("Eychi", "Mikrofonni ochib bo‘lmadi: " + ex.Message);
                    });
                }
            });

            _lastHeard = DateTime.UtcNow;
            _idle?.Stop();
            _idle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _idle.Tick += (_, _) =>
            {
                if (!_session || _lesson != null || _main.Busy) _lastHeard = DateTime.UtcNow;
                else if (Settings.SessionIdleMinutes > 0 && (DateTime.UtcNow - _lastHeard).TotalMinutes >= Settings.SessionIdleMinutes) EndVoiceSession();
            };
            _idle.Start();
        }
        catch (Exception ex)
        {
            Diagnostics.Note("voice.log", "start failed: " + ex.Message);
            StopVoice();
            Island.Note(ex.Message, 3600);
            _tray?.Balloon("Eychi", "Mikrofonni ochib bo‘lmadi: " + ex.Message);
        }
    }

    /// <summary>
    /// Visual questions ("bu nima?", "bossam nima bo'ladi?", "qanday qilaman?", "qayerda?") use fast on-demand Gemini Vision
    /// (zero Live audio hallucinations, zero echo, zero PNG files saved). Everything else runs on DeepSeek.
    /// </summary>
    private async void AskOrRun(string text)
    {
        if (TeacherKit.Match(text) is { } minutes) { TeacherWindow.Open(minutes); return; }
        var kind = TeacherAsk.Classify(text);
        var (pointed, box) = kind == TeacherAsk.Kind.None ? ("", (Rect?)null) : await UiTools.AtPointerAsync();

        if (kind is TeacherAsk.Kind.What or TeacherAsk.Kind.Press or TeacherAsk.Kind.Where or TeacherAsk.Kind.Guide or TeacherAsk.Kind.Confused
            && Settings.GeminiVisionEnabled
            && GeminiVision.Key() != null)
        {
            var handled = await VisionGuide.TryAnswerAsync(
                text,
                kind,
                pointed,
                box,
                Settings.GeminiVisionModel,
                Dispatcher);
            if (handled) return;
        }

        var picture = kind is TeacherAsk.Kind.What or TeacherAsk.Kind.Press && Autonomy.Level != Autonomy.Careful ? UiTools.PictureAtPointer() : null;
        TeacherAsk.Prepare(kind, pointed, picture);
        if (box is { } b && kind is TeacherAsk.Kind.What or TeacherAsk.Kind.Press or TeacherAsk.Kind.Dislike) Highlight.Show(b, 4);
        _main?.RunVoiceTask(text);
    }

    public void RunTeacherTask(string text) => _main?.RunVoiceTask(text);

    private bool AcceptOutsideSession(string text)
    {
        var key = text.Trim().TrimEnd('.', '!', '?').ToLowerInvariant();
        if (key.Length == 0 || (key == _lastCmd && DateTime.UtcNow - _lastCmdAt < TimeSpan.FromSeconds(1.5))) return false;
        _lastCmd = key; _lastCmdAt = DateTime.UtcNow;
        return true;
    }

    private async Task RecoverMicAsync()
    {
        _recoveringMic = true;
        _micRecoveryCts?.Dispose();
        var cts = _micRecoveryCts = new CancellationTokenSource();
        try
        {
            bool wasSession = _talk.Active;
            if (wasSession) _talk.Move(TalkState.ErrorRecovery);
            _tray?.Balloon("Eychi: ovoz", "Mikrofon uzildi. Qayta ulanishga urinyapman…");
            int[] delaysMs = [500, 1500, 3000];
            for (int i = 0; i < delaysMs.Length; i++)
            {
                await Task.Delay(delaysMs[i], cts.Token);
                if (!Settings.AlwaysListen && !_talk.Active) return; // user cancelled meanwhile
                ApplyVoiceSettings();
                if (_voice != null)
                {
                    if (_talk.Active) _talk.Move(TalkState.Listening);
                    _tray?.Balloon("Eychi: ovoz", "Mikrofon qayta ulandi.");
                    return;
                }
            }
            if (_talk.Active) _talk.End();
            StopVoice();
            _tray?.Balloon("Eychi: ovoz", wasSession ? "Mikrofon ulanmadi: suhbat tugadi." : "Mikrofon ulanmadi: ovoz tinglash to‘xtatildi.");
        }
        catch (OperationCanceledException) { }
        finally { _recoveringMic = false; }
    }

    public void PauseWakeWord(bool pause)
    {
        if (_voice == null) return;
        if (pause) _voice.SuspendCapture();
        else _voice.ResumeCapture();
    }

    public void ResetVoiceAfterDeleteAll()
    {
        Settings.Onboarded = false;
        Settings.AcceptedPrivacyVersion = "";
        Settings.UserRole = "";
        Settings.AutonomyLevel = Autonomy.Auto;
        Settings.AlwaysListen = false;
        Autonomy.Level = Autonomy.Auto;
        _talk.End();
        StopVoice();
        Island.Dismiss();
    }

    private void StopVoice()
    {
        _voiceEpoch++;
        _idle?.Stop();
        if (_orbFeed != null && _main != null) _main.Feed -= _orbFeed;
        _orbFeed = null;
        if (_taskEnded != null && _main != null) _main.TaskFinished -= _taskEnded;
        _taskEnded = null;
        var v = _voice; var o = _orb; _voice = null; _orb = null;
        try { v?.Dispose(); } catch (Exception e) { Diagnostics.Swallowed("voice loop not closed", e); }
        try { o?.Set(OrbMode.Hidden); o?.Close(); } catch (Exception e) { Diagnostics.Swallowed("listening indicator not closed", e); }
    }

    public void CompleteOnboarding()
    {
        Settings.Onboarded = true;
        Settings.AcceptedPrivacyVersion = AppSettings.PrivacyVersion;
        Settings.Save();
        ApplyVoiceSettings(); // after consent the wake word starts now, not only after a restart
        _tray?.Balloon("Eychi tayyor", "Ctrl + Alt bosib gapiring. Esc: bekor qilish.");
    }

    public void OpenOutputFolder()
    {
        try
        {
            Directory.CreateDirectory(Paths.Output);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Paths.Output) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Eychi"); }
    }

    public void ClearHistoryEverywhere() => _main?.ClearHistory();
    public void ApplyHotkeySettings() => _main?.ApplyHotkeySettings();

    /// <summary>Updates runtime voice options (EarlyAct, Precapture) in place without reopening the microphone.</summary>
    public void ApplyVoiceRuntimeOptions()
    {
        if (_voice != null) _voice.EarlyAct = Settings.EarlyAct;
        var pre = Precapture.Instance;
        pre.Snapshot = Settings.Precapture ? (ct => UiTools.PrecaptureAsync(ct)) : null;
        pre.Warm = Settings.Precapture ? (ct => DeepSeek.WarmAsync(ct)) : null;
    }

    // While Eychi controls the mouse, its own windows must not be in the way (or be clicked by mistake); afterwards they come back.
    private readonly Dictionary<Window, WindowState> _stoodAside = new();

    public void StandAside()
    {
        _stoodAside.Clear();
        foreach (var w in _open.Values.ToList())
            if (w.IsVisible && w.WindowState != WindowState.Minimized) { _stoodAside[w] = w.WindowState; w.WindowState = WindowState.Minimized; }
    }

    /// <summary>The person asked for a picture of Eychi itself: its window comes back and stays.</summary>
    public IntPtr ShowForScreenshot()
    {
        if (!_open.Values.Any(w => w.IsLoaded)) ShowHome();
        var window = _open.Values.FirstOrDefault(w => w is HomeWindow && w.IsLoaded) ?? _open.Values.FirstOrDefault(w => w.IsLoaded);
        if (window == null) return IntPtr.Zero;
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = _stoodAside.TryGetValue(window, out var state) ? state : WindowState.Normal;
        window.Activate();
        return new System.Windows.Interop.WindowInteropHelper(window).Handle;
    }

    public void ComeBack()
    {
        // The task left another app in front (for example "open Telegram"): that is what the user wanted to see. Stay out of the way.
        if (UiTools.ShowedApp || UiTools.OtherAppInFront()) { _stoodAside.Clear(); return; }
        foreach (var (w, state) in _stoodAside)
        {
            try { w.WindowState = state; w.Activate(); }
            catch (InvalidOperationException) { /* window was closed meanwhile */ }
        }
        _stoodAside.Clear();
    }

    public void Quit()
    {
        _micRecoveryCts?.Cancel();
        _main?.CancelWork();
        StopVoice();
        _tray?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LocalAsr.Shutdown();
        BrowserTools.Shutdown();
        _tray?.Dispose();
        try { _singleInstance?.ReleaseMutex(); } catch (ApplicationException) { }
        _singleInstance?.Dispose();
        _showSignal?.Dispose();
        base.OnExit(e);
        Environment.Exit(0); // the listener thread must not keep the process alive
    }
}
