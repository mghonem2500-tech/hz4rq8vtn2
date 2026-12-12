using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CafeCashier.Services;

namespace CafeCashier.Services
{
    /// <summary>
    /// The one quiet animation in the program: a screen fades in and rises eight pixels as it
    /// arrives. It runs once, on arrival, and never on a screen that is already showing, so
    /// nothing ticks while the counter is idle. The till never animates at all: an order being
    /// taken is the last place a moving control belongs.
    /// </summary>
    public static class Motion
    {
        public static bool ShouldAnimate(object view)
        {
            if (!Glass.Enabled) return false;
            if (view == null) return false;
            var name = view.GetType().Name;
            if (string.Equals(name, "PosView", StringComparison.Ordinal)) return false;
            return true;
        }

        public static void Introduce(object view)
        {
            var element = view as FrameworkElement;
            if (element == null || !ShouldAnimate(view)) return;

            element.Opacity = 0;
            var slide = new TranslateTransform(0, 8);
            element.RenderTransform = slide;

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            var rise = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            fade.Completed += delegate
            {
                element.Opacity = 1;
                element.RenderTransform = Transform.Identity;
            };
            element.BeginAnimation(UIElement.OpacityProperty, fade);
            slide.BeginAnimation(TranslateTransform.YProperty, rise);
        }
    }
}
