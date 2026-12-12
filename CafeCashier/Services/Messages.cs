using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CafeCashier.Views;

namespace CafeCashier.Services
{
    /// <summary>
    /// Every message the program shows goes through here, so nothing falls back to a Windows dialog.
    /// Anything that needs an answer is a dialog; a plain confirmation is a notice that fades away
    /// and never blocks the till.
    /// </summary>
    public static class Messages
    {
        /// <summary>The word on a dialog that only acknowledges something, never a decision.</summary>
        public const string AckText = "تمام";

        public static void Success(string title, string text) { Show(DialogKind.Success, title, text); }
        public static void Error(string title, string text) { Show(DialogKind.Error, title, text); }
        public static void Warn(string title, string text) { Show(DialogKind.Warning, title, text); }
        public static void Info(string title, string text) { Show(DialogKind.Info, title, text); }

        public static bool Ask(string title, string text, string confirmText, string cancelText)
        {
            return AppDialog.Ask(Owner(), DialogKind.Question, title, text, confirmText, cancelText, true);
        }

        public static bool Confirm(string title, string text)
        {
            return Ask(title, text, "تأكيد", "إلغاء");
        }

        /// <summary>
        /// The words of a delete question, kept in one place so a test can check that a deletion
        /// never talks about saving.
        /// </summary>
        public static string DeleteQuestion(string what)
        {
            return "حذف " + what + " نهائياً؟ لا يمكن الرجوع بعد الحذف.";
        }

        public static bool ConfirmDelete(string what)
        {
            return Ask("تأكيد الحذف", DeleteQuestion(what), "حذف", "إلغاء");
        }

        private static void Show(DialogKind kind, string title, string text)
        {
            try { AppDialog.Ask(Owner(), kind, title, text, AckText, "إلغاء", false); }
            catch (Exception ex)
            {
                // a dialog that cannot be built must never swallow the message it was carrying
                CafeCashier.App.Log("themed dialog failed: " + ex);
                try { MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information); }
                catch { }
            }
        }

        private static Window Owner()
        {
            var app = Application.Current;
            if (app == null) return null;
            var active = app.Windows.Count > 0 ? app.Windows[0] : null;
            foreach (Window window in app.Windows)
            {
                if (window.IsActive && window.IsVisible) return window;
            }
            foreach (Window window in app.Windows)
            {
                if (window.IsVisible && !(window is AppDialog) && !(window is OnScreenInput)) return window;
            }
            return active;
        }

        /// <summary>
        /// A short confirmation that fades away on its own. It sits at the bottom of the window that
        /// raised it, so a cashier can keep ringing up the next order without dismissing anything.
        /// </summary>
        public static void Notice(string text, bool warn = false)
        {
            try
            {
                var host = Owner();
                if (host == null || !(host.Content is Panel) && !(host.Content is ContentControl)) return;
                var root = host.Content as FrameworkElement;
                if (root == null) return;

                var layer = root as Panel;
                if (layer == null) return;

                var brush = Application.Current != null
                    ? Application.Current.TryFindResource(warn ? "DangerBrush" : "BrassBrush") as Brush
                    : null;

                var toast = new Border
                {
                    Background = brush ?? new SolidColorBrush(Color.FromRgb(0xC9, 0xA2, 0x27)),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(20, 12, 20, 12),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, 26),
                    Opacity = 0
                };
                toast.Child = new TextBlock
                {
                    Text = text,
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Application.Current != null
                        ? (Application.Current.TryFindResource("InkBrush") as Brush ?? Brushes.Black)
                        : Brushes.Black
                };

                layer.Children.Add(toast);
                var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140));
                toast.BeginAnimation(UIElement.OpacityProperty, fadeIn);

                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
                timer.Tick += delegate
                {
                    timer.Stop();
                    var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260));
                    fadeOut.Completed += delegate { layer.Children.Remove(toast); };
                    toast.BeginAnimation(UIElement.OpacityProperty, fadeOut);
                };
                timer.Start();
            }
            catch { }
        }
    }
}
