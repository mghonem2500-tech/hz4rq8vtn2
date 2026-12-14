using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public enum DialogKind { Success, Error, Warning, Question, Info }

    // Rendered in the CI screen set as 50-dialog-success, 51-dialog-error and 52-dialog-question.
    /// <summary>
    /// The one dialog the program speaks through. It covers the window that raised it and dims it,
    /// so a message reads as the program talking rather than Windows interrupting, and it keeps the
    /// program's own font and colours in both themes.
    /// </summary>
    public partial class AppDialog : Window
    {
        private bool _answered;

        public AppDialog()
        {
            InitializeComponent();
            PreviewKeyDown += OnKey;
        }

        public static bool Ask(Window owner, DialogKind kind, string title, string message,
            string confirmText, string cancelText, bool ask)
        {
            var dialog = new AppDialog();
            dialog.Configure(owner, kind, title, message, confirmText, cancelText, ask);
            dialog.ShowDialog();
            return dialog._answered;
        }

        /// <summary>
        /// Fills the dialog for a screenshot without showing it, so the render shows exactly the
        /// card the cashier sees over a dimmed window.
        /// </summary>
        internal void PrepareForRender(DialogKind kind, string title, string message, bool ask)
        {
            Configure(null, kind, title, message, ask ? "تأكيد" : Messages.AckText, "إلغاء", ask);
            Width = 1024;
            Height = 768;
        }

        /// <summary>
        /// The same card, with the two words the caller will really use, for a screenshot of a
        /// question that is not a plain yes/no.
        /// </summary>
        internal void PrepareForRender(DialogKind kind, string title, string message, string confirmText, string cancelText)
        {
            Configure(null, kind, title, message, confirmText, cancelText, true);
            Width = 1024;
            Height = 768;
        }

        private void Configure(Window owner, DialogKind kind, string title, string message,
            string confirmText, string cancelText, bool ask)
        {
            var area = owner != null ? new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight) : new Rect(0, 0, 0, 0);
            if (area.Width < 200 || area.Height < 200)
            {
                area = new Rect(0, 0, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
            }
            Left = area.Left;
            Top = area.Top;
            Width = area.Width;
            Height = area.Height;

            TitleText.Text = title ?? "";
            MessageText.Text = message ?? "";

            OkButton.Content = string.IsNullOrEmpty(confirmText) ? "تمام" : confirmText;
            CancelButton.Content = string.IsNullOrEmpty(cancelText) ? "إلغاء" : cancelText;
            CancelButton.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;

            var accent = kind == DialogKind.Success ? "SuccessBrush"
                : kind == DialogKind.Error ? "DangerBrush"
                : kind == DialogKind.Warning ? "RentalTextBrush"
                : kind == DialogKind.Question ? "BrassBrush"
                : "InfoBrush";

            IconText.Text = kind == DialogKind.Success ? "✓"
                : kind == DialogKind.Error ? "!"
                : kind == DialogKind.Warning ? "!"
                : kind == DialogKind.Question ? "؟"
                : "i";

            var brush = Application.Current != null ? Application.Current.TryFindResource(accent) as Brush : null;
            if (brush == null) brush = Application.Current != null ? Application.Current.TryFindResource("BrassBrush") as Brush : null;
            if (brush == null) brush = new SolidColorBrush(Color.FromRgb(0xC9, 0xA2, 0x27));

            IconBox.Background = brush;
            IconText.Foreground = Application.Current != null
                ? (Application.Current.TryFindResource("InkBrush") as Brush ?? Brushes.Black)
                : Brushes.Black;

            Loaded += delegate { OkButton.Focus(); };
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _answered = true;
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                _answered = false;
                Close();
                e.Handled = true;
            }
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            _answered = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _answered = false;
            Close();
        }
    }
}
