using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace CafeCashier
{
    public partial class SplashWindow : Window
    {
        public SplashWindow()
        {
            InitializeComponent();
            Loaded += SplashWindow_Loaded;
        }

        private void SplashWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var animation = new DoubleAnimation
            {
                From = 60,
                To = 500,
                Duration = TimeSpan.FromSeconds(1.6),
                AutoReverse = false,
                RepeatBehavior = RepeatBehavior.Forever
            };
            ProgressFill.BeginAnimation(WidthProperty, animation);
        }

        public void SetStatus(string text)
        {
            try { StatusText.Text = text; } catch { }
        }
    }
}
