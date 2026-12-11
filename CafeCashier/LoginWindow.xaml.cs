using System.Windows;
using System.Windows.Input;
using CafeCashier.Data;

namespace CafeCashier
{
    public partial class LoginWindow : Window
    {
        public LoginWindow()
        {
            InitializeComponent();
            Loaded += (s, e) => Prepare();
        }

        internal void Prepare()
        {
            {
                BrandCafeText.Text = SettingsRepo.CafeName;
                var shift = ShiftRepo.Active();
                BrandShiftText.Text = shift == null
                    ? "لا توجد وردية مفتوحة الآن"
                    : "وردية مفتوحة باسم " + (shift.CashierName ?? "") + " منذ " + shift.StartTime.ToString("HH:mm");
                HintText.Text = UserRepo.Count() == 1
                    ? "أول مرة؟ اسم الدخول والرقم السري هما اللذان أدخلتهما في إعداد البرنامج."
                    : "";
                UsernameBox.Focus();
            }
        }

        private void Field_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) SignIn_Click(sender, e);
        }

        private void SignIn_Click(object sender, RoutedEventArgs e)
        {
            var user = UserRepo.Authenticate(UsernameBox.Text, PinBox.Text);
            if (user == null)
            {
                ErrorText.Text = "اسم الدخول أو الرقم السري غير صحيح.";
                PinBox.Text = "";
                PinBox.Focus();
                return;
            }

            Session.SignIn(user);
            DialogResult = true;
        }
    }
}
