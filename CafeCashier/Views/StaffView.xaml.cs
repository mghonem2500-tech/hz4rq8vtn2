using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class StaffView : UserControl
    {
        public event Action StaffChanged;

        private string _editingId;
        private readonly Dictionary<string, CheckBox> _permissionBoxes = new Dictionary<string, CheckBox>();
        private bool _building;

        public StaffView()
        {
            InitializeComponent();
            BuildPermissionBoxes();
            RoleBox.SelectedIndex = 0;
            PayKindBox.SelectedIndex = 0;
            ApplyRoleDefaults(UserRepo.Cashier);
            Loaded += (s, e) => Refresh();
        }

        private void BuildPermissionBoxes()
        {
            PermissionPanel.Children.Clear();
            _permissionBoxes.Clear();

            foreach (var key in Permissions.All)
            {
                var box = new CheckBox
                {
                    Content = Permissions.Label(key),
                    Foreground = (Brush)FindResource("TextBrush"),
                    Margin = new Thickness(0, 4, 16, 4),
                    FontSize = 12
                };
                _permissionBoxes[key] = box;
                PermissionPanel.Children.Add(box);
            }
        }

        public void Refresh()
        {
            var users = UserRepo.All(false);
            BuildUserRows(users);
            BuildPayrollSelectors(users);
            BuildPayrollRows();
            BuildLogs();

            var today = BusinessDate.Today(DateTime.Now);
            var from = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            var to = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
            MonthText.Text = "رواتب الشهر " + Money.FormatWithCurrency(PayrollRepo.SalariesBetween(from, to))
                + " · سلف " + Money.FormatWithCurrency(PayrollRepo.AdvancesBetween(from, to));
        }

        private void BuildUserRows(List<User> users)
        {
            UserPanel.Children.Clear();
            if (UserTitle != null)
                UserTitle.Text = users.Count == 0 ? "الموظفون المسجلون" : "الموظفون المسجلون · " + users.Count.ToString();
            if (users.Count == 0)
            {
                UserPanel.Children.Add(new TextBlock
                {
                    Text = "لا يوجد موظفون بعد. البرنامج يعمل بدون تسجيل دخول حتى تضيف أول موظف.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12
                });
                return;
            }

            foreach (var user in users)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 5)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var allowed = UserRepo.PermissionsOf(user).Count;
                grid.Children.Add(new TextBlock
                {
                    Text = user.Name + " · " + user.RoleLabel + " · " + allowed + " صلاحية"
                        + (user.HasPin ? " · برقم سري" : " · بدون رقم سري"),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextBrush")
                });

                var edit = new Button
                {
                    Content = "تعديل",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(14, 4, 14, 4),
                    FontSize = 11
                };
                var captured = user;
                edit.Click += (s, e) => LoadForEdit(captured);
                Grid.SetColumn(edit, 1);
                grid.Children.Add(edit);

                border.Child = grid;
                UserPanel.Children.Add(border);
            }

            ListRows.Shade(UserPanel);
        }

        private void BuildPayrollSelectors(List<User> users)
        {
            _building = true;
            var selected = PayUserBox.SelectedValue as string;
            PayUserBox.ItemsSource = users;
            PayUserBox.SelectedValuePath = "Id";
            if (selected != null) PayUserBox.SelectedValue = selected;
            if (PayUserBox.SelectedItem == null && users.Count > 0) PayUserBox.SelectedIndex = 0;
            _building = false;
        }

        private void BuildPayrollRows()
        {
            PayrollPanel.Children.Clear();
            var user = PayUserBox.SelectedItem as User;
            if (user == null)
            {
                SalaryText.Text = Money.FormatWithCurrency(0m);
                AdvanceText.Text = Money.FormatWithCurrency(0m);
                UserTotalText.Text = Money.FormatWithCurrency(0m);
                return;
            }

            var salaries = PayrollRepo.TotalFor(user.Id, "salary");
            var advances = PayrollRepo.TotalFor(user.Id, "advance");
            SalaryText.Text = Money.FormatWithCurrency(salaries);
            AdvanceText.Text = Money.FormatWithCurrency(advances);
            UserTotalText.Text = Money.FormatWithCurrency(salaries - advances);

            var rows = PayrollRepo.ForUser(user.Id, 20);
            if (rows.Count == 0)
            {
                PayrollPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد حركات لهذا الموظف.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                border.Child = new TextBlock
                {
                    Text = row.KindLabel + " · " + row.BusinessDate
                        + (string.IsNullOrWhiteSpace(row.Notes) ? "" : " · " + row.Notes)
                        + " · " + Money.FormatWithCurrency(row.Amount),
                    FontSize = 12,
                    Foreground = (Brush)FindResource(row.IsAdvance ? "DangerBrush" : "TextBrush")
                };
                PayrollPanel.Children.Add(border);
            }

            ListRows.Shade(PayrollPanel);
        }

        /// <summary>The whole payroll history, not just the month, so a past payment is findable.</summary>
        private void BuildLogs()
        {
            LogPanel.Children.Clear();
            var rows = PayrollRepo.Recent(100);
            LogTitle.Text = rows.Count == 0 ? "سجل الرواتب والسلف" : "سجل الرواتب والسلف · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                LogPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد رواتب أو سلف مسجلة بعد.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush")
                });
                return;
            }

            var names = new Dictionary<string, string>();
            foreach (var user in UserRepo.All(false)) names[user.Id] = user.Name;

            foreach (var row in rows)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                string name;
                grid.Children.Add(new TextBlock
                {
                    Text = row.BusinessDate + " · " + row.KindLabel + " · "
                           + (names.TryGetValue(row.UserId, out name) ? name : "موظف محذوف")
                           + (string.IsNullOrWhiteSpace(row.Notes) ? "" : " · " + row.Notes),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Amount),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    MinWidth = 110,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                border.Child = grid;
                LogPanel.Children.Add(border);
            }

            ListRows.Shade(LogPanel);
        }

        private void LoadForEdit(User user)
        {
            _editingId = user.Id;
            FormTitle.Text = "تعديل: " + user.Name;
            NameBox.Text = user.Name;
            UsernameBox.Text = user.Username;
            PinBox.Text = user.Pin;
            RoleBox.SelectedIndex = user.Role == UserRepo.Manager ? 1 : 0;

            var allowed = UserRepo.PermissionsOf(user);
            foreach (var pair in _permissionBoxes) pair.Value.IsChecked = allowed.Contains(pair.Key);

            SaveButton.Content = "تحديث الموظف";
            CancelButton.Visibility = Visibility.Visible;
        }

        private void ClearForm()
        {
            _editingId = null;
            FormTitle.Text = "موظف جديد";
            NameBox.Text = "";
            UsernameBox.Text = "";
            PinBox.Text = "";
            RoleBox.SelectedIndex = 0;
            ApplyRoleDefaults(UserRepo.Cashier);
            SaveButton.Content = "حفظ الموظف";
            CancelButton.Visibility = Visibility.Collapsed;
        }

        private void ApplyRoleDefaults(string role)
        {
            var defaults = UserRepo.Defaults(role);
            foreach (var pair in _permissionBoxes) pair.Value.IsChecked = defaults.Contains(pair.Key);
        }

        private string SelectedRole()
        {
            return RoleBox.SelectedIndex == 1 ? UserRepo.Manager : UserRepo.Cashier;
        }

        private void Role_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_editingId != null) return;
            ApplyRoleDefaults(SelectedRole());
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            ClearForm();
        }

        private void SaveUser_Click(object sender, RoutedEventArgs e)
        {
            var name = (NameBox.Text ?? "").Trim();
            if (name.Length == 0)
            {
                Messages.Warn("الموظف", "أدخل اسم الموظف.");
                return;
            }

            var username = (UsernameBox.Text ?? "").Trim();
            var pin = (PinBox.Text ?? "").Trim();
            var role = SelectedRole();
            var permissions = _permissionBoxes.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToList();

            if (_editingId == null)
            {
                var created = UserRepo.Add(name, username, pin, role);
                UserRepo.Update(created, name, username, pin, role, permissions);
            }
            else
            {
                UserRepo.Update(_editingId, name, username, pin, role, permissions);
            }

            ClearForm();
            Refresh();
            if (StaffChanged != null) StaffChanged();
        }

        private void PayUser_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_building) return;
            BuildPayrollRows();
        }

        private void AddPayroll_Click(object sender, RoutedEventArgs e)
        {
            var user = PayUserBox.SelectedItem as User;
            if (user == null)
            {
                Messages.Warn("الرواتب", "أضف موظفاً أولاً.");
                return;
            }

            var amount = Money.Parse(PayAmountBox.Text);
            if (amount <= 0)
            {
                Messages.Warn("المبلغ", "أدخل مبلغاً صحيحاً.");
                return;
            }

            var kind = PayKindBox.SelectedIndex == 1 ? "advance" : "salary";
            try
            {
                PayrollRepo.Add(user.Id, kind, amount, PayNotesBox.Text);
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تسجيل الحركة", ex.Message);
                return;
            }

            PayAmountBox.Text = "0";
            PayNotesBox.Text = "";
            Refresh();
            if (StaffChanged != null) StaffChanged();
            Messages.Notice("تم تسجيل " + (kind == "advance" ? "السلفة" : "الراتب") + " وخرج المبلغ من الخزنة.");
        }
    }
}
