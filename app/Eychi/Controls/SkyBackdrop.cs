using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Eychi.Controls;

public enum SkyScene
{
    NightMountains,
    DeepSpace,
    TwilightPeaks,
    CloudSummit
}

/// <summary>
/// Procedural OpenSky-inspired atmospheric backdrop rendered purely in WPF vectors and gradients.
/// Supports four distinct scenes: starry night mountains, deep space cosmos, twilight alpine peaks,
/// and sunlit cloud summit — plus smooth elevation climbing like OpenSky's sky.js.
/// </summary>
public sealed class SkyBackdrop : FrameworkElement
{
    public static readonly DependencyProperty ElevationProperty =
        DependencyProperty.Register(nameof(Elevation), typeof(double), typeof(SkyBackdrop),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SceneProperty =
        DependencyProperty.Register(nameof(Scene), typeof(SkyScene), typeof(SkyBackdrop),
            new FrameworkPropertyMetadata(SkyScene.NightMountains, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SpaceFactorProperty =
        DependencyProperty.Register(nameof(SpaceFactor), typeof(double), typeof(SkyBackdrop),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(SkyBackdrop),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DimmerProperty =
        DependencyProperty.Register(nameof(Dimmer), typeof(double), typeof(SkyBackdrop),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    // Exact OpenSky sky.js color ramps: [top, middle, horizon, nearest peak ink]
    private static readonly Color[][] Ramp =
    [
        [Hex("#050A1C"), Hex("#0E2554"), Hex("#3A72B4"), Hex("#040819")], // Night Mountains (0.0)
        [Hex("#08205A"), Hex("#1D5DC0"), Hex("#8FCBF6"), Hex("#051233")], // Twilight Peaks (0.5)
        [Hex("#0F5BD6"), Hex("#49A5F8"), Hex("#D9F2FF"), Hex("#123C86")], // Cloud Summit (1.0)
    ];

    private static readonly (double BaseFrac, double TallFrac, double Rate, double Seed, double InkWeight)[] RidgeDefs =
    [
        (0.50, 0.25, 0.0110, 3,   0.20),
        (0.58, 0.23, 0.0125, 41,  0.42),
        (0.67, 0.21, 0.0105, 87,  0.63),
        (0.78, 0.19, 0.0095, 133, 0.83),
        (0.90, 0.16, 0.0080, 211, 0.97),
    ];

    private readonly double[][] _ridges;
    private readonly (double X, double Y, double Size, double Alpha, bool Warm)[] _stars;

    public double Elevation
    {
        get => (double)GetValue(ElevationProperty);
        set => SetValue(ElevationProperty, Math.Clamp(value, 0.0, 1.0));
    }

    public SkyScene Scene
    {
        get => (SkyScene)GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public double SpaceFactor
    {
        get => (double)GetValue(SpaceFactorProperty);
        set => SetValue(SpaceFactorProperty, Math.Clamp(value, 0.0, 1.0));
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, Math.Max(0, value));
    }

    /// <summary>Optional dark navy readability scrim (0..1) so text/cards remain crisp over bright summit scenes.</summary>
    public double Dimmer
    {
        get => (double)GetValue(DimmerProperty);
        set => SetValue(DimmerProperty, Math.Clamp(value, 0.0, 1.0));
    }

    public SkyBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;

        _ridges = new double[RidgeDefs.Length][];
        for (int r = 0; r < RidgeDefs.Length; r++)
        {
            var pts = new double[161];
            double rate = RidgeDefs[r].Rate;
            double seed = RidgeDefs[r].Seed;
            for (int i = 0; i < pts.Length; i++)
                pts[i] = FractalRidge(i * 4.5 * rate, seed);
            _ridges[r] = pts;
        }

        _stars = new (double, double, double, double, bool)[140];
        for (int i = 0; i < _stars.Length; i++)
        {
            double x = Hash(i * 1.13 + 0.7);
            double y = Hash(i * 2.17 + 9.1) * 0.72;
            double size = Hash(i + 200.5) > 0.91 ? 2.0 : Hash(i + 123.3) > 0.65 ? 1.4 : 0.95;
            double alpha = 0.22 + 0.72 * Hash(i + 50.2);
            bool warm = Hash(i + 301.9) > 0.84;
            _stars[i] = (x, y, size, alpha, warm);
        }
    }

    public static SkyScene ParseScene(string? id) => (id ?? "auto").ToLowerInvariant() switch
    {
        "night" or "mountains" => SkyScene.NightMountains,
        "space" => SkyScene.DeepSpace,
        "twilight" or "peaks" => SkyScene.TwilightPeaks,
        "clouds" or "summit" => SkyScene.CloudSummit,
        _ => SkyScene.NightMountains
    };

    public void AnimateToScene(SkyScene scene, int ms = 900)
    {
        Scene = scene;
        var (elev, space) = scene switch
        {
            SkyScene.DeepSpace      => (0.0, 1.0),
            SkyScene.TwilightPeaks  => (0.48, 0.0),
            SkyScene.CloudSummit    => (0.94, 0.0),
            _                       => (0.06, 0.0)
        };
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(ElevationProperty, new DoubleAnimation(elev, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        BeginAnimation(SpaceFactorProperty, new DoubleAnimation(space, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
    }

    public void SetSceneImmediate(SkyScene scene)
    {
        Scene = scene;
        BeginAnimation(ElevationProperty, null);
        BeginAnimation(SpaceFactorProperty, null);
        (Elevation, SpaceFactor) = scene switch
        {
            SkyScene.DeepSpace      => (0.0, 1.0),
            SkyScene.TwilightPeaks  => (0.48, 0.0),
            SkyScene.CloudSummit    => (0.94, 0.0),
            _                       => (0.06, 0.0)
        };
    }

    public void AnimateToElevation(double target, int ms = 850)
    {
        BeginAnimation(SpaceFactorProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(ms)));
        BeginAnimation(ElevationProperty, new DoubleAnimation(Math.Clamp(target, 0.0, 1.0), TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 2) return;

        double r = CornerRadius;
        if (r > 0)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
            clip.Freeze();
            dc.PushClip(clip);
        }

        double up = Math.Clamp(Elevation, 0.0, 1.0);
        double sp = Math.Clamp(SpaceFactor, 0.0, 1.0);

        int half = up < 0.5 ? 0 : 1;
        double t = (up - half * 0.5) / 0.5;
        Color top = Mix(Ramp[half][0], Ramp[half + 1][0], t);
        Color mid = Mix(Ramp[half][1], Ramp[half + 1][1], t);
        Color hor = Mix(Ramp[half][2], Ramp[half + 1][2], t);
        Color ink = Mix(Ramp[half][3], Ramp[half + 1][3], t);

        // Deep Space palette blend when SpaceFactor > 0
        if (sp > 0.001)
        {
            top = Mix(top, Hex("#020411"), sp);
            mid = Mix(mid, Hex("#090F2D"), sp);
            hor = Mix(hor, Hex("#1C2C66"), sp);
            ink = Mix(ink, Hex("#030616"), sp);
        }

        // 1. Base Sky Gradient
        var sky = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop(top, 0.0),
                new GradientStop(mid, 0.54),
                new GradientStop(hor, 0.94),
                new GradientStop(Mix(hor, ink, 0.35), 1.0)
            }
        };
        sky.Freeze();
        dc.DrawRectangle(sky, null, new Rect(0, 0, w, h));

        // 2. Cosmic nebulae (in Deep Space)
        if (sp > 0.02)
        {
            DrawNebula(dc, w * 0.72, h * 0.28, w * 0.44, h * 0.36, Color.FromArgb((byte)(118 * sp), 0x38, 0x44, 0xDF));
            DrawNebula(dc, w * 0.24, h * 0.42, w * 0.40, h * 0.32, Color.FromArgb((byte)(96 * sp), 0x26, 0x8B, 0xFF));
            DrawNebula(dc, w * 0.56, h * 0.60, w * 0.38, h * 0.28, Color.FromArgb((byte)(74 * sp), 0x66, 0xD7, 0xFF));
        }

        // 3. Crisp Starfield (brightest in Night & DeepSpace)
        double starVisibility = Math.Max(sp, 1.0 - Smooth(0.10, 0.58, up));
        if (starVisibility > 0.01)
        {
            for (int i = 0; i < _stars.Length; i++)
            {
                var (sx, sy, size, sa, warm) = _stars[i];
                double yNorm = sy + up * 0.14;
                if (yNorm > (sp > 0.5 ? 0.96 : 0.74)) continue;
                double fade = sp > 0.5 ? 1.0 : Math.Max(0, 1.0 - yNorm / 0.74);
                byte alpha = (byte)Math.Clamp(255 * starVisibility * sa * fade, 0, 255);
                var c = warm ? Color.FromArgb(alpha, 0xFF, 0xE7, 0xC2) : Color.FromArgb(alpha, 0xDF, 0xF0, 0xFF);
                var pt = new Point(sx * w, yNorm * h);
                if (sp > 0.4 && size >= 1.9)
                {
                    var halo = new RadialGradientBrush(Color.FromArgb((byte)(alpha * 0.45), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
                    halo.Freeze();
                    dc.DrawEllipse(halo, null, pt, size * 3.0, size * 3.0);
                }
                var b = new SolidColorBrush(c);
                b.Freeze();
                dc.DrawEllipse(b, null, pt, size * 0.55, size * 0.55);
            }
        }

        // 4. Horizon Glow / Orbital Planet Limb
        if (sp > 0.3)
        {
            // Curved planet horizon glow at bottom of Deep Space view
            double limbR = w * 0.95;
            var center = new Point(w * 0.5, h + limbR - h * 0.16);
            var planetGlow = new RadialGradientBrush(Color.FromArgb((byte)(155 * sp), 0x26, 0x8B, 0xFF), Color.FromArgb(0, 0x05, 0x0A, 0x1C))
            {
                Center = new Point(0.5, 0.96), GradientOrigin = new Point(0.5, 0.96), RadiusX = 0.68, RadiusY = 0.34
            };
            planetGlow.Freeze();
            dc.DrawRectangle(planetGlow, null, new Rect(0, 0, w, h));

            var outerRimPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(90 * sp), 0x26, 0x8B, 0xFF)), 7.0);
            outerRimPen.Freeze();
            var glowPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(185 * sp), 0x66, 0xD7, 0xFF)), 2.2);
            glowPen.Freeze();
            var planetFill = new LinearGradientBrush(Hex("#07132E"), Hex("#020512"), new Point(0.5, 0), new Point(0.5, 1));
            planetFill.Freeze();
            dc.DrawEllipse(planetFill, outerRimPen, center, limbR, limbR);
            dc.DrawEllipse(null, glowPen, center, limbR, limbR);
        }
        else
        {
            var glow = new RadialGradientBrush
            {
                Center = new Point(0.74, 0.54 - up * 0.12),
                GradientOrigin = new Point(0.74, 0.54 - up * 0.12),
                RadiusX = 0.54,
                RadiusY = 0.44,
                GradientStops =
                {
                    new GradientStop(WithAlpha(Mix(hor, Colors.White, 0.48), 0.44), 0.0),
                    new GradientStop(WithAlpha(hor, 0.0), 1.0)
                }
            };
            glow.Freeze();
            dc.DrawRectangle(glow, null, new Rect(0, 0, w, h));
        }

        // 5. Five Sharp OpenSky Fractal Mountain Ridges (fade downward in DeepSpace & CloudSummit)
        double ridgeFade = (1.0 - sp * 0.92);
        double fall = Smooth(0.68, 1.0, up);
        if (ridgeFade > 0.04)
        {
            dc.PushOpacity(ridgeFade);
            for (int d = 0; d < RidgeDefs.Length; d++)
            {
                var def = RidgeDefs[d];
                double baseY = h * def.BaseFrac + up * h * 0.045 * d + fall * h * (0.18 + d * 0.14);
                double tall = h * def.TallFrac;
                var heights = _ridges[d];

                Color c = Mix(Mix(hor, mid, 0.35), ink, def.InkWeight);
                Color bot = d < 4 ? Mix(c, hor, 0.42 - d * 0.08) : c;

                var fillGeo = new StreamGeometry();
                var edgeGeo = new StreamGeometry();
                using (var fc = fillGeo.Open())
                using (var ec = edgeGeo.Open())
                {
                    double step = w / (heights.Length - 1);
                    fc.BeginFigure(new Point(0, h), true, true);
                    for (int i = 0; i < heights.Length; i++)
                    {
                        var p = new Point(i * step, baseY - (heights[i] - 0.42) * tall * 1.45);
                        if (i == 0) { fc.LineTo(p, true, false); ec.BeginFigure(p, false, false); }
                        else { fc.LineTo(p, true, false); ec.LineTo(p, true, false); }
                    }
                    fc.LineTo(new Point(w, h), true, false);
                }
                fillGeo.Freeze();
                edgeGeo.Freeze();

                var ridgeBrush = new LinearGradientBrush(c, bot, new Point(0.5, 0), new Point(0.5, 1));
                ridgeBrush.Freeze();
                dc.DrawGeometry(ridgeBrush, null, fillGeo);

                var rimPen = new Pen(new SolidColorBrush(WithAlpha(Mix(c, Colors.White, 0.52), 0.30 - d * 0.05)), 1.0);
                rimPen.Freeze();
                dc.DrawGeometry(null, rimPen, edgeGeo);

                // Subtle soft valley mist between mountain layers
                if (d < 4 && fall < 0.9 && sp < 0.2)
                {
                    var mist = new LinearGradientBrush(
                        Color.FromArgb(0, 0x8F, 0xCB, 0xF6),
                        Color.FromArgb((byte)(22 * (1 - fall)), 0xB8, 0xDC, 0xFA),
                        new Point(0.5, 0), new Point(0.5, 1));
                    mist.Freeze();
                    dc.DrawRectangle(mist, null, new Rect(0, baseY - tall * 0.25, w, tall * 0.55));
                }
            }
            dc.Pop();
        }

        // 6. Soft Billowing Summit Clouds (appear when Elevation >= 0.58)
        double cover = Smooth(0.58, 0.92, up) * (1.0 - sp);
        if (cover > 0.01)
        {
            dc.PushOpacity(cover);
            // High sunlit cirrus wisps
            for (int i = 0; i < 4; i++)
            {
                double wx = (0.14 + i * 0.25 + Hash(i * 13.7) * 0.07) * w;
                double wy = h * (0.24 + (i % 2) * 0.10);
                var wisp = new RadialGradientBrush(Color.FromArgb(68, 0xEC, 0xF7, 0xFF), Color.FromArgb(0, 0xEC, 0xF7, 0xFF));
                wisp.Freeze();
                dc.DrawEllipse(wisp, null, new Point(wx, wy), w * 0.20, h * 0.055);
            }
            // Layered billowing cumulus bank across lower half
            for (int row = 0; row < 3; row++)
            {
                for (int i = 0; i < 7; i++)
                {
                    double cx = (i * 0.165 + Hash(i * 7 + row * 19) * 0.08) * w;
                    double cy = h * (0.52 + row * 0.15 + (1 - cover) * 0.20);
                    double rx = w * (0.15 + Hash(i + row * 11) * 0.08);
                    double ry = h * (0.11 + Hash(i * 3 + row) * 0.05);

                    var shadowCloud = new RadialGradientBrush(Color.FromArgb(120, 0x7A, 0xB2, 0xEC), Color.FromArgb(0, 0x7A, 0xB2, 0xEC));
                    shadowCloud.Freeze();
                    dc.DrawEllipse(shadowCloud, null, new Point(cx, cy + 16), rx, ry);

                    var litCloud = new RadialGradientBrush(Color.FromArgb(228, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF));
                    litCloud.Freeze();
                    dc.DrawEllipse(litCloud, null, new Point(cx, cy), rx * 0.94, ry * 0.94);
                }
            }
            var mistBase = new LinearGradientBrush(
                Color.FromArgb(0, 0xEC, 0xF7, 0xFF),
                Color.FromArgb((byte)(205 * cover), 0xE2, 0xF2, 0xFF),
                new Point(0.5, 0), new Point(0.5, 1));
            mistBase.Freeze();
            dc.DrawRectangle(mistBase, null, new Rect(0, h * 0.68, w, h * 0.32));
            dc.Pop();
        }

        // 7. Readability Dimmer (keeps white glass text razor-legible over bright sky/cloud scenes)
        if (Dimmer > 0.005)
        {
            var dim = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(Dimmer * 255, 0, 220), 0x05, 0x0B, 0x1E));
            dim.Freeze();
            dc.DrawRectangle(dim, null, new Rect(0, 0, w, h));
        }

        if (r > 0) dc.Pop();
    }

    private static void DrawNebula(DrawingContext dc, double cx, double cy, double rx, double ry, Color c)
    {
        var g = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B));
        g.Freeze();
        dc.DrawEllipse(g, null, new Point(cx, cy), rx, ry);
    }

    private static double Hash(double n)
    {
        double s = Math.Sin(n * 127.1) * 43758.5453;
        return s - Math.Floor(s);
    }

    private static double Noise(double x)
    {
        double i = Math.Floor(x);
        double f = x - i;
        double u = f * f * (3.0 - 2.0 * f);
        return Hash(i) * (1.0 - u) + Hash(i + 1.0) * u;
    }

    private static double FractalRidge(double x, double seed)
    {
        double value = 0, size = 0.56, rate = 1.0;
        for (int o = 0; o < 6; o++)
        {
            value += size * (1.0 - Math.Abs(2.0 * Noise(x * rate + seed + o * 17.0) - 1.0));
            size *= 0.46;
            rate *= 2.07;
        }
        return value;
    }

    private static double Smooth(double from, double to, double x)
    {
        double t = Math.Clamp((x - from) / (to - from), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    private static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h);
    private static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));
}

/// <summary>
/// GPU-cached multi-layer OpenSky host. Renders each scene once into a BitmapCache layer
/// and crossfades only Opacity on the compositor thread — zero CPU OnRender redraws during page switches.
/// </summary>
public sealed class SkyHost : Grid
{
    private readonly Dictionary<string, SkyBackdrop> _layers = new();
    private string _active = "";

    public SkyHost()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void Register(string key, SkyScene scene, double dimmer)
    {
        var layer = new SkyBackdrop
        {
            Dimmer = dimmer,
            Opacity = 0,
            Visibility = Visibility.Collapsed,
            CacheMode = new BitmapCache { EnableClearType = false, RenderAtScale = 1.0 }
        };
        layer.SetSceneImmediate(scene);
        _layers[key] = layer;
        Children.Add(layer);
    }

    public void RegisterElevation(string key, double elevation, double dimmer)
    {
        var layer = new SkyBackdrop
        {
            Elevation = elevation,
            SpaceFactor = 0,
            Dimmer = dimmer,
            Opacity = 0,
            Visibility = Visibility.Collapsed,
            CacheMode = new BitmapCache { EnableClearType = false, RenderAtScale = 1.0 }
        };
        _layers[key] = layer;
        Children.Add(layer);
    }

    public double CornerRadius
    {
        set
        {
            foreach (var layer in _layers.Values)
                layer.CornerRadius = value;
        }
    }

    public void Show(string key, bool animate = true, int ms = 220)
    {
        if (!_layers.TryGetValue(key, out var target)) return;
        if (_active == key && target.Visibility == Visibility.Visible && target.Opacity >= 0.99) return;
        var prevKey = _active;
        _active = key;

        if (!animate || string.IsNullOrEmpty(prevKey) || !_layers.TryGetValue(prevKey, out var prev) || ReferenceEquals(prev, target))
        {
            foreach (var (k, l) in _layers)
            {
                l.BeginAnimation(OpacityProperty, null);
                if (k == key) { l.Visibility = Visibility.Visible; l.Opacity = 1; }
                else { l.Opacity = 0; l.Visibility = Visibility.Collapsed; }
            }
            return;
        }

        // Put target cleanly on top of previous layer and GPU-crossfade Opacity only
        foreach (var (k, l) in _layers)
        {
            if (k == key || k == prevKey) continue;
            l.BeginAnimation(OpacityProperty, null);
            l.Opacity = 0;
            l.Visibility = Visibility.Collapsed;
        }

        Panel.SetZIndex(prev, 0);
        Panel.SetZIndex(target, 1);
        target.BeginAnimation(OpacityProperty, null);
        prev.BeginAnimation(OpacityProperty, null);
        prev.Visibility = Visibility.Visible;
        prev.Opacity = 1;
        target.Visibility = Visibility.Visible;
        target.Opacity = 0;

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fadeIn.Completed += (_, _) =>
        {
            if (_active == key && !ReferenceEquals(prev, target))
            {
                prev.Opacity = 0;
                prev.Visibility = Visibility.Collapsed;
            }
        };
        target.BeginAnimation(OpacityProperty, fadeIn);
    }
}
