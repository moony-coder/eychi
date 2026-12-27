using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Eychi.Controls;

namespace Eychi.Services;

/// <summary>
/// Compatibility entry point for voice commands and tray menu.
/// Routes directly into the embedded <see cref="TeacherPanel"/> inside <see cref="HomeWindow"/>
/// instead of spawning a separate window; falls back to a standalone host only if no HomeWindow exists.
/// </summary>
public sealed class TeacherWindow : ShellWindow
{
    private static TeacherWindow? _fallback;
    private readonly TeacherPanel _panel;

    public static void Open(int minutes = 0)
    {
        if (Application.Current is App app)
        {
            app.ShowHome().OpenTeacher(minutes);
            return;
        }

        if (_fallback == null)
        {
            _fallback = new TeacherWindow();
            _fallback.Closed += (_, _) => { _fallback._panel.StopTimer(); _fallback = null; };
            _fallback.Show();
        }
        _fallback.WindowState = _fallback.WindowState == WindowState.Minimized ? WindowState.Normal : _fallback.WindowState;
        _fallback.Activate();
        if (minutes > 0) _fallback._panel.StartTimer(minutes);
    }

    private TeacherWindow()
    {
        Title = "Eychi — O‘qituvchi paneli";
        Width = 980;
        Height = 660;
        MinWidth = 720;
        MinHeight = 520;

        _panel = new TeacherPanel();

        var root = new Grid();
        var sky = new SkyBackdrop { Dimmer = 0.28 };
        sky.SetSceneImmediate(SkyScene.TwilightPeaks);
        root.Children.Add(sky);
        root.Children.Add(new Border { Background = (System.Windows.Media.Brush)FindResource("AmbientScrimBrush"), IsHitTestVisible = false });
        root.Children.Add(_panel);
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _panel.IsInStage)
            {
                _panel.GoBack();
                e.Handled = true;
            }
        };
    }
}
