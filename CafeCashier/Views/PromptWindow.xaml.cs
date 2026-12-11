using System.Windows;

namespace CafeCashier.Views
{
    public partial class PromptWindow : Window
    {
        public string Value { get; private set; }

        public PromptWindow()
        {
            InitializeComponent();
            Loaded += (s, e) => { InputBox.Focus(); InputBox.SelectAll(); };
        }

        public static string Ask(Window owner, string title, string initial)
        {
            var window = new PromptWindow();
            window.TitleText.Text = title;
            window.InputBox.Text = initial ?? "";
            if (owner != null && owner.IsVisible) window.Owner = owner;
            var result = window.ShowDialog();
            if (result == true) return window.Value;
            return null;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            Value = InputBox.Text;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
