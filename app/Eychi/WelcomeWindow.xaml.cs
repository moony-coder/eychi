using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Eychi.Controls;

namespace Eychi;

public partial class WelcomeWindow : ShellWindow
{
    private int _page;
    /// <summary>Called when the person finishes; the host window returns to the main workspace.</summary>
    public Action? Finished { get; set; }
    private readonly FrameworkElement[] _pages;

    // OpenSky climb progression: Night Mountains -> Alpine Climb -> Twilight Peaks -> Cloud Summit
    private static readonly (string Key, double Elev, double Dimmer, double PinTop)[] Stages =
    [
        ("p0", 0.04, 0.20, 118),
        ("p1", 0.30, 0.22, 82),
        ("p2", 0.56, 0.26, 46),
        ("p3", 0.88, 0.34, 10)
    ];

    public WelcomeWindow()
    {
        InitializeComponent();
        _pages = [Page0, Page1, Page2, Page3];
        foreach (var (k, elev, dim, _) in Stages)
            Backdrop.RegisterElevation(k, elev, dim);
        Backdrop.CornerRadius = 20;
        GoToPage(0, animate: false);
    }

    private void GoToPage(int index, bool animate = true)
    {
        _page = Math.Clamp(index, 0, _pages.Length - 1);
        for (int i = 0; i < _pages.Length; i++)
            _pages[i].Visibility = i == _page ? Visibility.Visible : Visibility.Collapsed;
        if (animate) Motion.Reveal(_pages[_page], 5, 140);

        var (key, _, _, pinTop) = Stages[_page];
        Backdrop.Show(key, animate, ms: 240);
        if (animate)
        {
            AltimeterPin.BeginAnimation(Canvas.TopProperty,
                new DoubleAnimation(pinTop, TimeSpan.FromMilliseconds(180)) { EasingFunction = Motion.Out });
        }
        else
        {
            AltimeterPin.BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetTop(AltimeterPin, pinTop);
        }

        int n = 0;
        foreach (var dot in Dots.Children.OfType<Rectangle>())
        {
            bool on = n++ == _page;
            dot.Fill = (Brush)FindResource(on ? "PrimaryCtaBrush" : "LineStrongBrush");
            if (!animate)
            {
                dot.BeginAnimation(WidthProperty, null);
                dot.Width = on ? 24 : 8;
                dot.BeginAnimation(OpacityProperty, null);
                dot.Opacity = on ? 1 : 0.45;
                continue;
            }
            var ease = Motion.Out;
            dot.BeginAnimation(WidthProperty, new DoubleAnimation(on ? 24 : 8, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0.45, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }

        BackButton.Visibility = _page == 0 ? Visibility.Hidden : Visibility.Visible;
        bool last = _page == _pages.Length - 1;
        NextButton.Content = last ? "Boshlash" : "Keyingisi";
        NextButton.IsEnabled = !last || ConsentBox.IsChecked == true;
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_page < _pages.Length - 1) { GoToPage(_page + 1); return; }
        if (ConsentBox.IsChecked != true) return;
        var app = (App)Application.Current;
        app.Settings.UserRole = TeacherRoleRadio.IsChecked == true ? "teacher" : "general";
        app.CompleteOnboarding();
        Finished?.Invoke();
    }

    private void Back_Click(object sender, RoutedEventArgs e) { if (_page > 0) GoToPage(_page - 1); }

    private void Consent_Changed(object sender, RoutedEventArgs e)
    {
        if (_page == _pages.Length - 1) NextButton.IsEnabled = ConsentBox.IsChecked == true;
    }

    private void Privacy_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowSettings("privacy");
}
