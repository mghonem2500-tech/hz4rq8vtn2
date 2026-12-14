using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using CafeCashier.Data;
using CafeCashier.Services;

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

        private User _changing;

        internal void SignIn_Click(object sender, RoutedEventArgs e)
        {
            // the step after the password is accepted is where the program used to end without a
            // word, so it is logged on both sides and a failure here is shown, never swallowed
            try
            {
                var user = UserRepo.Authenticate(UsernameBox.Text, PinBox.Password);
                if (user == null)
                {
                    ErrorText.Text = "اسم الدخول أو الرقم السري غير صحيح.";
                    PinBox.Password = "";
                    PinBox.Focus();
                    return;
                }

                App.LogStep("login accepted for " + user.Username);
                if (user.MustChangePin)
                {
                    // somebody else chose this password: it is replaced before the program opens
                    _changing = user;
                    UsernameBox.IsEnabled = false;
                    PinBox.IsEnabled = false;
                    ChangeIntro.Text = "أهلاً " + user.Name + ". الرقم السري اللي بتدخل بيه حدده المدير، فاختار رقم جديد لنفسك قبل ما نكمل.";
                    ChangePanel.Visibility = Visibility.Visible;
                    NewPinBox.Focus();
                    return;
                }
                Finish(user);
            }
            catch (Exception ex)
            {
                App.Report("تسجيل الدخول", ex);
            }
        }

        private void Finish(User user)
        {
            Session.SignIn(user);
            App.LogStep("session started for " + user.Username + " role " + user.Role);
            DialogResult = true;
        }

        private void SaveNewPin_Click(object sender, RoutedEventArgs e)
        {
            if (_changing == null) return;
            var problem = PasswordHash.Problem(NewPinBox.Password);
            if (problem != null) { ErrorText.Text = problem; return; }
            if (!string.Equals(NewPinBox.Password, ConfirmPinBox.Password, StringComparison.Ordinal))
            {
                ErrorText.Text = "الرقم السري وتأكيده مش زي بعض.";
                return;
            }
            try
            {
                UserRepo.SetPassword(_changing.Id, NewPinBox.Password, false);
                var fresh = UserRepo.Get(_changing.Id);
                Finish(fresh);
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        /// <summary>Puts the change-password panel on screen for a screenshot.</summary>
        internal void ShowChangeForRender(string name)
        {
            _changing = UserRepo.All(false).FirstOrDefault();
            UsernameBox.IsEnabled = false;
            PinBox.IsEnabled = false;
            ChangeIntro.Text = "أهلاً " + name + ". الرقم السري اللي بتدخل بيه حدده المدير، فاختار رقم جديد لنفسك قبل ما نكمل.";
            ChangePanel.Visibility = Visibility.Visible;
        }
    }
}
