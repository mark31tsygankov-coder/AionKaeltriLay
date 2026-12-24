using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace AionKaeltri.Launcher;

public partial class MainWindow
{
    private static readonly IEasingFunction Soft = new SineEase { EasingMode = EasingMode.EaseInOut };
    private static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };

    private static DoubleAnimation Loop(double from, double to, double seconds)
    {
        var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Soft };
        Timeline.SetDesiredFrameRate(a, 30);
        return a;
    }

    private void InitAnimations()
    {
        // свечение кнопки «Играть»
        var glow = new DropShadowEffect { Color = Color.FromRgb(0xD6, 0xA5, 0x2A), ShadowDepth = 0, BlurRadius = 28, Opacity = 0.3 };
        PlayBtn.Effect = glow;

        // шестерёнка крутится при наведении
        if (SettingsBtn.Content is FrameworkElement gear)
        {
            var spin = new RotateTransform();
            gear.RenderTransformOrigin = new Point(0.5, 0.5);
            gear.RenderTransform = spin;
            void Turn(double angle) => spin.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(angle, TimeSpan.FromSeconds(0.6)) { EasingFunction = Out });
            SettingsBtn.MouseEnter += (_, _) => Turn(180);
            SettingsBtn.MouseLeave += (_, _) => Turn(0);
        }

        foreach (var b in new FrameworkElement[] { PlayBtn, InstallBtn, SettingsBtn, UpdateBtn }) AddHoverLift(b);

        FadeIn(HeroPanel.Children[0], 40, 0.2, 0.8);
        for (var i = 1; i < HeroPanel.Children.Count; i++) FadeIn(HeroPanel.Children[i], 30, 0.25 + 0.15 * i, 0.7);

        // фоновые эффекты работают только пока окно видно (не тратят ресурсы во время игры)
        IsVisibleChanged += (_, _) => SetAmbient(IsVisible);
        SetAmbient(true);
    }

    private void SetAmbient(bool on)
    {
        var zoom = new ScaleTransform(1, 1);
        BgImage.RenderTransformOrigin = new Point(0.55, 0.35);
        BgImage.RenderTransform = zoom;
        Embers.Children.Clear();
        LogoImage.Effect?.BeginAnimation(DropShadowEffect.OpacityProperty, null);
        PlayBtn.Effect?.BeginAnimation(DropShadowEffect.OpacityProperty, null);
        if (!on) return;

        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Loop(1, 1.07, 18));
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Loop(1, 1.07, 18));
        LogoImage.Effect?.BeginAnimation(DropShadowEffect.OpacityProperty, Loop(0.25, 0.9, 2.4));
        PlayBtn.Effect?.BeginAnimation(DropShadowEffect.OpacityProperty, Loop(0.15, 0.85, 1.4));

        for (var i = 0; i < 36; i++) SpawnEmber();
    }

    /// <summary>Золотая искра, поднимающаяся снизу вверх.</summary>
    private void SpawnEmber()
    {
        var r = Random.Shared;
        var size = 1.5 + r.NextDouble() * 3;
        var move = new TranslateTransform();
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = size, Height = size, Opacity = 0, RenderTransform = move,
            Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x6A)),
        };
        Canvas.SetLeft(dot, r.NextDouble() * 1100);
        Canvas.SetTop(dot, 660);
        Embers.Children.Add(dot);

        var life = TimeSpan.FromSeconds(7 + r.NextDouble() * 9);
        var start = TimeSpan.FromSeconds(-r.NextDouble() * life.TotalSeconds);   // искры сразу по всему экрану

        void Run(Animatable target, DependencyProperty property, DoubleAnimationBase a)
        {
            a.BeginTime = start; a.RepeatBehavior = RepeatBehavior.Forever;
            Timeline.SetDesiredFrameRate(a, 30);
            target.BeginAnimation(property, a);
        }

        Run(move, TranslateTransform.YProperty, new DoubleAnimation(0, -680, life));
        Run(move, TranslateTransform.XProperty, new DoubleAnimation(0, r.Next(-90, 90), life) { EasingFunction = Soft });

        var fade = new DoubleAnimationUsingKeyFrames { Duration = life, BeginTime = start, RepeatBehavior = RepeatBehavior.Forever };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.85, KeyTime.FromPercent(0.2)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
        Timeline.SetDesiredFrameRate(fade, 30);
        dot.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Появление со сдвигом снизу.</summary>
    private static void FadeIn(UIElement el, double fromY, double delay, double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        el.Opacity = 0;
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { BeginTime = TimeSpan.FromSeconds(delay) });
        if (fromY == 0) return;
        var move = new TranslateTransform(0, fromY);
        el.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(fromY, 0, time) { BeginTime = TimeSpan.FromSeconds(delay), EasingFunction = Out });
    }

    /// <summary>Элемент слегка приподнимается при наведении.</summary>
    private static void AddHoverLift(FrameworkElement el)
    {
        void Lift(double to)
        {
            if (el.RenderTransform is not TranslateTransform t || t.IsFrozen) el.RenderTransform = t = new TranslateTransform();
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromSeconds(0.18)) { EasingFunction = Out });
        }
        el.MouseEnter += (_, _) => Lift(-3);
        el.MouseLeave += (_, _) => Lift(0);
    }

    private void SlideNews(bool show)
    {
        var move = new TranslateTransform();
        NewsPanelBorder.RenderTransform = move;
        NewsPanelBorder.IsHitTestVisible = show;
        var time = TimeSpan.FromSeconds(0.45);
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(show ? 370 : 0, show ? 0 : 370, time) { EasingFunction = Out });
        NewsPanelBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, time));
    }
}
