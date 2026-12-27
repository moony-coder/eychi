using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Eychi.Services;

namespace Eychi;

public sealed record ActivityRow(string When, string Kind, string Text);

public partial class SettingsWindow : ShellWindow
{
    private FrameworkElement[] _pages = [];
    private readonly Dictionary<string, (FrameworkElement page, RadioButton nav)> _map = new();
    private bool _loadingMode, _syncingSky, _suppressTabAnim, _statusLoaded;
    private Microphone? _testMic;
    private bool _testHeardSignal;

    /// <summary>Notifies the host window when the active tab changes (drives auto sky scene switching).</summary>
    public event Action<string>? TabChanged;

    /// <summary>Notifies the host window when the user selects a sky scene pill.</summary>
    public event Action<string>? SkyThemePicked;

    public SettingsWindow()
    {
        InitializeComponent();
        _pages = [PageGeneral, PagePrivacy, PageActivity, PageVoice, PageAbout];
        _map["general"] = (PageGeneral, NavGeneral);
        _map["privacy"] = (PagePrivacy, NavPrivacy);
        _map["activity"] = (PageActivity, NavActivity);
        _map["voice"] = (PageVoice, NavVoice);
        _map["about"] = (PageAbout, NavAbout);
        Motion.AttachSlidingPill(NavHost, NavStack, NavPill);
        _suppressTabAnim = true;
        try { NavGeneral.IsChecked = true; }
        finally { _suppressTabAnim = false; }
        FolderText.Text = Paths.Output;
        CrashPath.Text = CrashLog.FilePath;
        LoadMode();
        Loaded += async (_, _) => { RefreshLog(); await RefreshStatus(); };
        Unloaded += (_, _) => StopMicTest();
        Closed += (_, _) => StopMicTest();
    }

    public void SetHosted(bool hosted)
    {
        BrandHeader.Visibility = hosted ? Visibility.Collapsed : Visibility.Visible;
        NavCol.Width = new GridLength(hosted ? 176 : 210);
    }

    public async Task Refresh() { RefreshLog(); await RefreshStatus(); }

    public void GoTo(string page, bool animate = true)
    {
        if (!_map.TryGetValue(page, out var t)) { page = "general"; t = _map[page]; }
        if (t.nav.IsChecked == true)
        {
            ShowTab(page, animate);
            return;
        }
        _suppressTabAnim = !animate;
        try { t.nav.IsChecked = true; }
        finally { _suppressTabAnim = false; }
    }

    public void SyncSkySelection(string? themeId)
    {
        var key = (themeId ?? "auto").ToLowerInvariant();
        _syncingSky = true;
        SkyAuto.IsChecked = key is "auto" or "";
        SkyNight.IsChecked = key == "night";
        SkySpace.IsChecked = key == "space";
        SkyTwilight.IsChecked = key == "twilight";
        SkyClouds.IsChecked = key == "clouds";
        _syncingSky = false;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_pages.Length == 0 || sender is not RadioButton { Tag: string key }) return;
        ShowTab(key, animate: !_suppressTabAnim);
    }

    private void ShowTab(string key, bool animate = true)
    {
        if (!_map.TryGetValue(key, out var t)) return;
        bool changed = t.page.Visibility != Visibility.Visible;
        if (key != "voice") StopMicTest();
        if (changed)
        {
            foreach (var p in _pages) p.Visibility = p == t.page ? Visibility.Visible : Visibility.Collapsed;
            if (animate) Motion.Reveal(t.page, 6, 165);
            else { t.page.BeginAnimation(OpacityProperty, null); t.page.Opacity = 1; }
        }
        else if (!animate)
        {
            t.page.BeginAnimation(OpacityProperty, null);
            t.page.Opacity = 1;
        }
        if (key == "activity") RefreshLog();
        if (key == "voice") RefreshVoiceStatus();
        TabChanged?.Invoke(key);
    }

    private async Task RefreshStatus(bool showChecking = false)
    {
        if (showChecking || !_statusLoaded)
        {
            StatusText.Text = "Tekshirilmoqda…";
            StatusDot.Fill = (Brush)FindResource("DimBrush");
        }
        await Task.Yield();
        _statusLoaded = true;
        if (DeepSeek.Key() is null)
        {
            StatusDot.Fill = (Brush)FindResource("WarnBrush");
            StatusText.Text = "DeepSeek kaliti yo‘q";
            StatusDetail.Text = "Pastga DeepSeek kalitini kiriting.";
        }
        else
        {
            var spend = CostMeter.Load();
            StatusDot.Fill = (Brush)FindResource("SuccessBrush");
            StatusText.Text = "Hammasi tayyor";
            StatusDetail.Text = $"Bugun: ${spend.Today:0.000} / ${CostMeter.DailyLimit:0.00} · Jami: ${spend.Total:0.000}";
        }
        RefreshVoiceStatus();
    }

    private void RefreshLog() =>
        ActivityList.ItemsSource = ActivityLog.Recent(150).Select(r => new ActivityRow(r.When.Replace('T', ' ')[..Math.Min(16, r.When.Length)], r.Kind, r.Text)).ToList();

    /// <summary>Keys live in %LOCALAPPDATA%\Eychi\*.key; read on every request, so no restart is needed.</summary>
    private async Task SaveKey(string file, PasswordBox box, TextBlock note)
    {
        var key = box.Password.Trim();
        if (key.Length < 10 || key.Any(char.IsWhiteSpace))
        {
            note.Foreground = (Brush)FindResource("DangerBrush");
            note.Text = "Kalit noto‘g‘ri ko‘rinadi (bo‘sh joysiz qayta nusxalang).";
            return;
        }
        try
        {
            KeyStore.Write(file, key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            note.Foreground = (Brush)FindResource("DangerBrush");
            note.Text = "Saqlab bo‘lmadi: " + ex.Message;
            return;
        }
        box.Clear();
        note.Foreground = (Brush)FindResource("AccentTextBrush");
        note.Text = "Saqlandi.";
        await RefreshStatus();
    }

    private void LoadMode()
    {
        _loadingMode = true;
        var s = ((App)Application.Current).Settings;
        var level = Autonomy.Normalize(s.AutonomyLevel);
        ListenBox.IsChecked = s.AlwaysListen;
        GeminiVisionBox.IsChecked = s.GeminiVisionEnabled;
        PushToTalkBox.IsChecked = s.PushToTalk;
        HotkeySpaceBox.IsChecked = s.HotkeyWithSpace;
        EarlyActBox.IsChecked = s.EarlyAct;
        PrecaptureBox.IsChecked = s.Precapture;
        IdleMinutesBox.Text = s.SessionIdleMinutes.ToString();
        FastPointerBox.IsChecked = s.FastPointer;
        foreach (ComboBoxItem item in VoiceScriptBox.Items)
            if ((string?)item.Tag == s.VoiceScript) { VoiceScriptBox.SelectedItem = item; break; }
        if (VoiceScriptBox.SelectedIndex < 0) VoiceScriptBox.SelectedIndex = 0;
        (level == Autonomy.Careful ? ModeCareful : level == Autonomy.Full ? ModeFull : ModeAuto).IsChecked = true;
        SyncSkySelection(s.SkyTheme);
        PopulateMicDevices(s.MicDeviceName);
        _loadingMode = false;
    }

    private void PopulateMicDevices(string? savedName)
    {
        MicDeviceBox.Items.Clear();
        MicDeviceBox.Items.Add(new ComboBoxItem { Tag = "", Content = "Tizim standarti" });
        int selected = 0;
        var devices = MicDiagnostics.ListDevices();
        foreach (var d in devices)
        {
            var item = new ComboBoxItem { Tag = d.Name, Content = d.Name };
            int idx = MicDeviceBox.Items.Add(item);
            if (!string.IsNullOrWhiteSpace(savedName) && string.Equals(d.Name, savedName, StringComparison.OrdinalIgnoreCase))
                selected = idx;
        }
        MicDeviceBox.SelectedIndex = selected;
    }

    private void MicDevice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingMode || MicDeviceBox.SelectedItem is not ComboBoxItem { Tag: string name }) return;
        var app = (App)Application.Current;
        app.Settings.MicDeviceName = name;
        app.Settings.Save();
        app.ApplyVoiceSettings();
        RefreshVoiceStatus();
    }

    private void MicTest_Click(object sender, RoutedEventArgs e)
    {
        if (_testMic != null) { StopMicTest(); return; }
        var app = (App)Application.Current;
        var check = MicDiagnostics.ValidateCaptureReady(app.Settings.MicDeviceName);
        if (!check.Ok)
        {
            VoiceHelp.Text = check.Message ?? Strings.MicFail;
            MicPrivacyBtn.Visibility = check.ErrorKind == "privacy" ? Visibility.Visible : Visibility.Collapsed;
            VoiceHelpWrap.Visibility = Visibility.Visible;
            return;
        }

        _testHeardSignal = false;
        MicTestWrap.Visibility = Visibility.Visible;
        MicTestFill.Width = 0;
        MicTestText.Text = "Mikrofon ochilmoqda…";
        MicTestBtn.Content = "To‘xtatish";
        app.PauseWakeWord(true);

        var mic = new Microphone();
        mic.Ready += () => Dispatcher.BeginInvoke(() =>
        {
            if (_testMic != mic) return;
            MicTestText.Text = "Faol — gapirib ko‘ring (ovoz darajasi jonli ko‘rsatiladi)";
        });
        mic.Level += v => Dispatcher.BeginInvoke(() =>
        {
            if (_testMic != mic) return;
            double maxW = Math.Max(120, ((FrameworkElement)MicTestFill.Parent).ActualWidth);
            MicTestFill.Width = Math.Clamp(v, 0, 1) * maxW;
            if (v > 0.08 && !_testHeardSignal)
            {
                _testHeardSignal = true;
                MicTestText.Text = "Signal bor — mikrofon ishlayapti ✓";
            }
        });
        mic.MutedDetected += () => Dispatcher.BeginInvoke(() =>
        {
            if (_testMic != mic) return;
            MicTestText.Text = "Ovoz kelmayapti — mikrofon yopiq yoki ovozi o‘chirilgan bo‘lishi mumkin.";
        });
        mic.Lost += msg => Dispatcher.BeginInvoke(() =>
        {
            if (_testMic != mic) return;
            StopMicTest();
            VoiceHelp.Text = msg;
            VoiceHelpWrap.Visibility = Visibility.Visible;
        });
        mic.Ended += _ => Dispatcher.BeginInvoke(() =>
        {
            if (_testMic == mic) StopMicTest();
        });
        try
        {
            _testMic = mic;
            mic.Start(app.Settings.MicDeviceName);
        }
        catch (Exception ex)
        {
            _testMic = null;
            StopMicTest();
            VoiceHelp.Text = ex.Message;
            VoiceHelpWrap.Visibility = Visibility.Visible;
        }
    }

    private void StopMicTest()
    {
        var m = _testMic;
        _testMic = null;
        if (m != null)
        {
            m.Cancel();
            if (Application.Current is App app) app.PauseWakeWord(false);
        }
        MicTestBtn.Content = "Sinash";
        MicTestFill.Width = 0;
        if (!_testHeardSignal) MicTestWrap.Visibility = Visibility.Collapsed;
    }

    private void MicPrivacy_Click(object sender, RoutedEventArgs e) => MicDiagnostics.OpenWindowsMicSettings();

    private void Sky_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingMode || _syncingSky || sender is not RadioButton { Tag: string id }) return;
        if (SkyThemePicked != null)
        {
            SkyThemePicked(id);
        }
        else if (Application.Current is App app)
        {
            app.Settings.SkyTheme = id;
            app.Settings.Save();
        }
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingMode || sender is not RadioButton { Tag: string level }) return;
        var app = (App)Application.Current;
        app.Settings.AutonomyLevel = Autonomy.Normalize(level);
        app.Settings.Save();
        Autonomy.Level = app.Settings.AutonomyLevel;
    }

    private async void SaveDeepSeek_Click(object sender, RoutedEventArgs e) => await SaveKey("deepseek.key", DeepSeekKeyBox, DeepSeekNote);
    private async void SaveGemini_Click(object sender, RoutedEventArgs e) => await SaveKey("gemini.key", GeminiKeyBox, GeminiNote);

    private void Listen_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)Application.Current;
        app.Settings.AlwaysListen = ListenBox.IsChecked == true;
        app.Settings.Save();
        app.ApplyVoiceSettings();
    }

    private void FastPointer_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)Application.Current;
        app.Settings.FastPointer = FastPointerBox.IsChecked == true;
        app.Settings.Save();
        PointerMotion.Speed = app.Settings.FastPointer ? 2.2 : 1.6;
    }

    private void VoiceOptions_Click(object sender, RoutedEventArgs e)
    {
        if (_loadingMode) return;
        var app = (App)Application.Current;
        app.Settings.GeminiVisionEnabled = GeminiVisionBox.IsChecked == true;
        app.Settings.PushToTalk = PushToTalkBox.IsChecked == true;
        app.Settings.HotkeyWithSpace = HotkeySpaceBox.IsChecked == true;
        app.Settings.EarlyAct = EarlyActBox.IsChecked == true;
        app.Settings.Precapture = PrecaptureBox.IsChecked == true;
        app.Settings.Save();
        app.ApplyHotkeySettings();
        app.ApplyVoiceRuntimeOptions();
    }

    private void IdleMinutes_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingMode) return;
        var app = (App)Application.Current;
        int mins = int.TryParse(IdleMinutesBox.Text.Trim(), out var v) ? Math.Clamp(v, 0, 240) : 0;
        IdleMinutesBox.Text = mins.ToString();
        app.Settings.SessionIdleMinutes = mins;
        app.Settings.Save();
    }

    private void VoiceScript_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingMode || VoiceScriptBox.SelectedItem is not ComboBoxItem { Tag: string script }) return;
        var app = (App)Application.Current;
        app.Settings.VoiceScript = script;
        LocalAsr.Script = script;
        app.Settings.Save();
    }

    /// <summary>Speech runs on this PC, so its status reflects both TinyASR files and real mic availability.</summary>
    private void RefreshVoiceStatus()
    {
        var app = Application.Current as App;
        var check = MicDiagnostics.ValidateCaptureReady(app?.Settings.MicDeviceName);
        bool asrOk = LocalAsr.Available;
        bool allOk = asrOk && check.Ok;

        VoiceDot.Fill = (Brush)FindResource(allOk ? "SuccessBrush" : "WarnBrush");
        if (!asrOk)
        {
            VoiceText.Text = "Ovoz modeli topilmadi";
            VoiceHelp.Text = LocalAsr.Problem ?? Strings.AsrMissing;
            MicPrivacyBtn.Visibility = Visibility.Collapsed;
            VoiceHelpWrap.Visibility = Visibility.Visible;
        }
        else if (!check.Ok)
        {
            VoiceText.Text = check.ErrorKind == "privacy" ? "Mikrofon ruxsati o‘chirilgan" : "Mikrofon topilmadi";
            VoiceHelp.Text = check.Message ?? Strings.MicFail;
            MicPrivacyBtn.Visibility = check.ErrorKind == "privacy" ? Visibility.Visible : Visibility.Collapsed;
            VoiceHelpWrap.Visibility = Visibility.Visible;
        }
        else
        {
            var script = string.IsNullOrEmpty(LocalAsr.Script) ? "uz-Latn" : LocalAsr.Script;
            VoiceText.Text = LocalAsr.IsLoaded
                ? $"Tayyor · {script} · internetsiz ({LocalAsr.LastLoadMs} ms)"
                : $"Tayyor · {script} · internetsiz";
            VoiceHelp.Text = "";
            MicPrivacyBtn.Visibility = Visibility.Collapsed;
            VoiceHelpWrap.Visibility = Visibility.Collapsed;
        }
    }

    private async void Recheck_Click(object sender, RoutedEventArgs e) => await RefreshStatus(showChecking: true);
    private void OpenFolder_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).OpenOutputFolder();
    private void Welcome_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowWelcome();
    private void Pricing_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowPricing();
    private void RefreshLog_Click(object sender, RoutedEventArgs e) => RefreshLog();

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        ActivityLog.Clear();
        RefreshLog();
        PrivacyNote.Text = "Faoliyat jurnali tozalandi.";
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        ((App)Application.Current).ClearHistoryEverywhere();
        PrivacyNote.Text = "Vazifalar tarixi tozalandi.";
    }

    private void DeleteAll_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Tarix, faoliyat jurnali va sozlamalar o‘chiriladi. Yaratilgan fayllaringizga tegilmaydi.\n\nDavom etilsinmi?", "Eychi",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var app = (App)Application.Current;
        app.ClearHistoryEverywhere();
        var deleted = AppSettings.DeleteAll();
        app.ResetVoiceAfterDeleteAll();
        LoadMode();
        PrivacyNote.Text = deleted
            ? "Barcha ma’lumotlar o‘chirildi. Keyingi vazifadan oldin yana rozilik so‘raladi."
            : "Ba’zi fayllarni o‘chirib bo‘lmadi (ular band bo‘lishi mumkin). Eychi’ni yopib qayta urinib ko‘ring. Tafsilot: errors.log.";
        RefreshLog();
    }

    private void OpenCrash_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(CrashLog.FilePath)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CrashLog.FilePath) { UseShellExecute = true });
            else MessageBox.Show("Hozircha xatolik qayd etilmagan.", "Eychi");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Eychi"); }
    }
}
