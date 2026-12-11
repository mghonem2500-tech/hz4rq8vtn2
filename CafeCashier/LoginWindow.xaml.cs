using System.Windows;
using CafeCashier.Data;

namespace CafeCashier
{
    public partial class LoginWindow : Window
    {
        public LoginWindow()
        {
            InitializeComponent();
            Loaded += (s, e) => UsernameBox.Focus();
        }

        private void SignIn_Click(object sender, RoutedEventArgs e)
        {
            var user = UserRepo.Authenticate(UsernameBox.Text, PinBox.Text);
            if (user == null)
            {
                ErrorText.Text = "اسم الدخول أو الرقم السري غير صحيح.";
                PinBox.Text = "";
                return;
            }

            Session.SignIn(user);
            DialogResult = true;
        }
    }
}
