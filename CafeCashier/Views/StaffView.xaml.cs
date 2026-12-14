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
                var state = user.MustChangePin ? " · بيغيّر رقمه أول دخول"
                    : (user.HasPin ? " · برقم سري مشفّر" : " · بدون رقم سري");
                grid.Children.Add(new TextBlock
                {
                    Text = user.Name + " · " + user.RoleLabel + " · " + allowed + " صلاحية" + state,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("TextBrush")
                });

                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                var edit = new Button
                {
                    Content = "تعديل",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(14, 4, 14, 4),
                    FontSize = 11
                };
                var captured = user;
                edit.Click += (s, e) => LoadForEdit(captured);
                buttons.Children.Add(edit);

                var disable = new Button
                {
                    Content = "تعطيل",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(14, 4, 14, 4),
                    FontSize = 11,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                disable.Click += (s, e) => DisableUser(captured);
                buttons.Children.Add(disable);
                Grid.SetColumn(buttons, 1);
                grid.Children.Add(buttons);

                border.Child = grid;
                UserPanel.Children.Add(border);
            }

            ListRows.Shade(UserPanel);
        }

        /// <summary>
        /// Disabling an account stops it from logging in. The last manager is refused, because a shop
        /// with no manager cannot get into its own program.
        /// </summary>
        private void DisableUser(User user)
        {
            if (!Messages.Ask("تعطيل " + user.Name, "الموظف ده مش هيقدر يدخل البرنامج بعد كده. الأوردرات والورديات المسجلة باسمه تفضل زي ما هي. نعطّله؟", "تعطيل", "إلغاء"))
                return;
            try
            {
                UserRepo.Deactivate(user.Id);
                if (_editingId == user.Id) ClearForm();
                Refresh();
                if (StaffChanged != null) StaffChanged();
            }
            catch (Exception ex)
            {
                Messages.Warn("تعطيل الموظف", ex.Message);
            }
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

            // the rows are the whole month for everybody, so they agree with the figures above them;
            // the employee chosen in the form never filters this list, it only fills the form
            var today = BusinessDate.Today(DateTime.Now);
            var from = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            var to = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");

            var salaries = PayrollRepo.SalariesBetween(from, to);
            var advances = PayrollRepo.AdvancesBetween(from, to);
            SalaryText.Text = Money.FormatWithCurrency(salaries);
            AdvanceText.Text = Money.FormatWithCurrency(advances);
            UserTotalText.Text = Money.FormatWithCurrency(salaries - advances);

            BuildEmployeeLine(from, to);

            var rows = PayrollRepo.Between(from, to);
            if (PayrollTitle != null)
                PayrollTitle.Text = rows.Count == 0 ? "رواتب وسلف الشهر" : "رواتب وسلف الشهر · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                PayrollPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد رواتب أو سلف مسجلة هذا الشهر.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12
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
                    Foreground = (Brush)FindResource(row.IsAdvance ? "DangerBrush" : "TextBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                border.Child = grid;
                PayrollPanel.Children.Add(border);
            }

            ListRows.Shade(PayrollPanel);
        }

        /// <summary>
        /// The chosen employee's own month and what is left of their daily consumption limit, shown
        /// beside the field it belongs to instead of changing the totals above the list.
        /// </summary>
        private void BuildEmployeeLine(string from, string to)
        {
            if (EmployeeTotalText == null) return;
            var user = PayUserBox.SelectedItem as User;
            if (user == null)
            {
                EmployeeTotalText.Text = "أضف موظفاً أولاً.";
                return;
            }

            var salaries = Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM payroll WHERE user_id = @p0 AND kind = 'salary' AND business_date >= @p1 AND business_date <= @p2", user.Id, from, to);
            var advances = Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM payroll WHERE user_id = @p0 AND kind = 'advance' AND business_date >= @p1 AND business_date <= @p2", user.Id, from, to);
            var limit = ConsumptionRepo.LimitFor(user.Id);
            var left = ConsumptionRepo.RemainingToday(user.Id, BusinessDate.Key());
            EmployeeTotalText.Text = "هذا الموظف هذا الشهر: رواتب " + Money.FormatWithCurrency(salaries)
                + " · سلف " + Money.FormatWithCurrency(advances)
                + (limit > 0m ? " · متبقي من حد اليوم " + Money.FormatWithCurrency(left) : " · لا حد استهلاك يومي");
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
            // the stored password is never read back: an empty box means "keep the current one"
            PinBox.Password = "";
            PinHint.Text = "سيب الرقم السري فاضي لو مش عايز تغيّره. لو كتبت رقم جديد، الموظف هيتغير رقمه فوراً.";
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
            PinBox.Password = "";
            PinHint.Text = "الرقم السري 4 خانات على الأقل. الموظف هيغيّره أول مرة يدخل.";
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
            var pin = (PinBox.Password ?? "").Trim();
            var role = SelectedRole();
            var permissions = _permissionBoxes.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToList();

            try
            {
                if (_editingId == null)
                {
                    var problem = PasswordHash.Problem(pin);
                    if (problem != null) { Messages.Warn("الرقم السري", problem); return; }
                    // a password the manager chose is temporary: the user replaces it at first login
                    var created = UserRepo.Add(name, username, pin, role, true);
                    UserRepo.Update(created, name, username, "", role, permissions);
                }
                else
                {
                    UserRepo.Update(_editingId, name, username, pin, role, permissions);
                }
            }
            catch (Exception ex)
            {
                Messages.Warn("الموظف", ex.Message);
                return;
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

namespace CafeCashier.Views
{
    /// <summary>
    /// What the staff take from the shelf for themselves, on one page with no inner tabs: the daily
    /// limits they are allowed, the form that records a consumption, and the record of what was
    /// actually taken. Built in code so the page needs no markup of its own.
    /// </summary>
    public class ConsumptionView : UserControl
    {
        private readonly ComboBox _limitUser = new ComboBox { Height = 34, ItemTemplate = TextTemplate("Name"), SelectedValuePath = "Id" };
        private readonly TextBox _limitBox = new TextBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Text = "0" };
        private readonly StackPanel _limitList = new StackPanel();
        private readonly ComboBox _userBox = new ComboBox { Height = 34, ItemTemplate = TextTemplate("Name"), SelectedValuePath = "Id" };
        private readonly ComboBox _materialBox = new ComboBox { Height = 34, ItemTemplate = TextTemplate("Label"), SelectedValuePath = "Id" };
        private readonly TextBox _qtyBox = new TextBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Text = "1" };
        private readonly TextBox _noteBox = new TextBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center };
        private readonly TextBlock _leftText = new TextBlock { FontSize = 11 };
        private readonly TextBlock _totalText = new TextBlock();
        private readonly TextBlock _logTitle = new TextBlock();
        private readonly StackPanel _log = new StackPanel();

        public ConsumptionView()
        {
            FlowDirection = FlowDirection.RightToLeft;
            SetResourceReference(FontFamilyProperty, "AppFont");
            Content = Build();
            Loaded += (s, e) => Refresh();
        }

        /// <summary>
        /// A plain text template for a list of records, so a dropdown reads the name and not the type.
        /// </summary>
        private static DataTemplate TextTemplate(string path)
        {
            var factory = new FrameworkElementFactory(typeof(TextBlock));
            factory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(path));
            return new DataTemplate { VisualTree = factory };
        }

        private Style Style(string key)
        {
            return (Style)Application.Current.TryFindResource(key);
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private FrameworkElement Build()
        {
            var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            head.Children.Add(new TextBlock { Text = "استهلاك الموظفين", Style = Style("H1") });
            _totalText.Style = Style("Money");
            _totalText.FontSize = 15;
            _totalText.VerticalAlignment = VerticalAlignment.Center;
            _totalText.Margin = new Thickness(16, 0, 0, 0);
            head.Children.Add(_totalText);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            var forms = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            forms.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            forms.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // the recording form is what he came to do, so it sits in the right-hand card
            forms.Children.Add(RecordCard());
            var limits = LimitCard();
            Grid.SetColumn(limits, 1);
            limits.Margin = new Thickness(6, 0, 0, 0);
            forms.Children.Add(limits);
            Grid.SetRow(forms, 1);
            root.Children.Add(forms);

            var logCard = new Border { Style = Style("Card"), Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Top };
            var logGrid = new Grid();
            logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _logTitle.Style = Style("H2");
            _logTitle.Text = "سجل الاستهلاك";
            _logTitle.Margin = new Thickness(0, 0, 0, 10);
            logGrid.Children.Add(_logTitle);
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 330 };
            scroll.Content = _log;
            Grid.SetRow(scroll, 1);
            logGrid.Children.Add(scroll);
            logCard.Child = logGrid;
            Grid.SetRow(logCard, 2);
            root.Children.Add(logCard);

            return root;
        }

        private FrameworkElement LimitCard()
        {
            var card = new Border { Style = Style("Card"), Padding = new Thickness(18), VerticalAlignment = VerticalAlignment.Top };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = "الحد اليومي المسموح", Style = Style("H2"), Margin = new Thickness(0, 0, 0, 4) });
            stack.Children.Add(new TextBlock
            {
                Text = "لكل موظف حد بالجنيه ليوم العمل. صفر يعني بلا حد.",
                Style = Style("Muted"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
            stack.Children.Add(Label("الموظف"));
            _limitUser.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(_limitUser);
            stack.Children.Add(Label("الحد اليومي"));
            _limitBox.Margin = new Thickness(0, 0, 0, 10);
            stack.Children.Add(_limitBox);
            var save = new Button
            {
                Content = "حفظ الحد",
                Style = Style("PrimaryButton"),
                Padding = new Thickness(20, 8, 20, 8),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            save.Click += SaveLimit_Click;
            stack.Children.Add(save);
            stack.Children.Add(new Border { Height = 1, Background = Brush("BorderBrush2"), Margin = new Thickness(0, 12, 0, 10) });
            stack.Children.Add(_limitList);
            card.Child = stack;
            return card;
        }

        private FrameworkElement RecordCard()
        {
            var card = new Border { Style = Style("Card"), Padding = new Thickness(18), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Top };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = "تسجيل استهلاك", Style = Style("H2"), Margin = new Thickness(0, 0, 0, 4) });
            stack.Children.Add(new TextBlock
            {
                Text = "الكمية تخرج من المخزون مباشرة، وتُحسب على الموظف بقيمتها.",
                Style = Style("Muted"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
            stack.Children.Add(Label("الموظف"));
            _userBox.Margin = new Thickness(0, 0, 0, 4);
            _userBox.SelectionChanged += delegate { UpdateLeft(); };
            stack.Children.Add(_userBox);
            _leftText.Style = Style("Muted");
            _leftText.Margin = new Thickness(0, 0, 0, 8);
            _leftText.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(_leftText);
            stack.Children.Add(Label("الصنف"));
            _materialBox.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(_materialBox);
            stack.Children.Add(Label("الكمية"));
            _qtyBox.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(_qtyBox);
            stack.Children.Add(Label("ملاحظة"));
            _noteBox.Margin = new Thickness(0, 0, 0, 10);
            stack.Children.Add(_noteBox);
            var record = new Button
            {
                Content = "تسجيل الاستهلاك",
                Style = Style("PrimaryButton"),
                Padding = new Thickness(20, 8, 20, 8),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            record.Click += Record_Click;
            stack.Children.Add(record);
            card.Child = stack;
            return card;
        }

        private TextBlock Label(string text)
        {
            return new TextBlock { Text = text, Style = Style("Muted"), Margin = new Thickness(0, 0, 0, 6) };
        }

        public void Refresh()
        {
            var users = UserRepo.All(false);
            var chosenLimit = _limitUser.SelectedValue as string;
            var chosenUser = _userBox.SelectedValue as string;
            _limitUser.ItemsSource = users;
            _userBox.ItemsSource = users;
            if (chosenLimit != null) _limitUser.SelectedValue = chosenLimit;
            if (_limitUser.SelectedItem == null && users.Count > 0) _limitUser.SelectedIndex = 0;
            if (chosenUser != null) _userBox.SelectedValue = chosenUser;
            if (_userBox.SelectedItem == null && users.Count > 0) _userBox.SelectedIndex = 0;

            var materials = MaterialRepo.All(false);
            var chosenMaterial = _materialBox.SelectedValue as string;
            _materialBox.ItemsSource = materials;
            if (chosenMaterial != null) _materialBox.SelectedValue = chosenMaterial;
            if (_materialBox.SelectedItem == null && materials.Count > 0) _materialBox.SelectedIndex = 0;

            BuildLimits(users);
            UpdateLeft();
            BuildLog();
        }

        private void BuildLimits(List<User> users)
        {
            _limitList.Children.Clear();
            if (users.Count == 0)
            {
                _limitList.Children.Add(new TextBlock { Text = "أضف موظفاً أولاً من صفحة الرواتب.", FontSize = 12, Foreground = Brush("MutedBrush") });
                return;
            }

            foreach (var user in users)
            {
                var limit = ConsumptionRepo.LimitFor(user.Id);
                var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(new TextBlock
                {
                    Text = user.Name,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var value = new TextBlock
                {
                    Text = limit > 0m ? Money.FormatWithCurrency(limit) : "بلا حد",
                    FontSize = 12,
                    MinWidth = 100,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush(limit > 0m ? "TextBrush" : "MutedBrush")
                };
                Grid.SetColumn(value, 1);
                grid.Children.Add(value);
                _limitList.Children.Add(grid);
            }
        }

        private void UpdateLeft()
        {
            var user = _userBox.SelectedItem as User;
            if (user == null)
            {
                _leftText.Text = "أضف موظفاً أولاً.";
                return;
            }

            var limit = ConsumptionRepo.LimitFor(user.Id);
            _leftText.Text = limit <= 0m
                ? "لا حد يومي لهذا الموظف."
                : "متبقي من حد اليوم " + Money.FormatWithCurrency(ConsumptionRepo.RemainingToday(user.Id, BusinessDate.Key()))
                  + " من " + Money.FormatWithCurrency(limit);
        }

        private void BuildLog()
        {
            _log.Children.Clear();
            var today = BusinessDate.Today(DateTime.Now);
            var from = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            var to = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
            var rows = ConsumptionRepo.Between(from, to);
            var total = rows.Sum(r => r.Total);
            _totalText.Text = "استهلاك الشهر " + Money.FormatWithCurrency(total);
            _logTitle.Text = rows.Count == 0 ? "سجل الاستهلاك" : "سجل الاستهلاك · " + rows.Count.ToString();

            if (rows.Count == 0)
            {
                _log.Children.Add(new TextBlock { Text = "لا يوجد استهلاك مسجل هذا الشهر.", FontSize = 12, Foreground = Brush("MutedBrush") });
                return;
            }

            foreach (var row in rows)
            {
                var border = new Border
                {
                    Background = Brush("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(new TextBlock
                {
                    Text = row.BusinessDate + " · " + row.UserName + " · " + row.MaterialName
                           + " · " + Money.Qty(row.Qty) + " " + row.Unit
                           + (string.IsNullOrWhiteSpace(row.Notes) ? "" : " · " + row.Notes),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Total),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    MinWidth = 110,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);
                border.Child = grid;
                _log.Children.Add(border);
            }

            ListRows.Shade(_log);
        }

        private void SaveLimit_Click(object sender, RoutedEventArgs e)
        {
            var user = _limitUser.SelectedItem as User;
            if (user == null)
            {
                Messages.Warn("الحد اليومي", "اختر موظفاً أولاً.");
                return;
            }

            try
            {
                ConsumptionRepo.SetLimit(user.Id, Money.Parse(_limitBox.Text), Session.Name);
                Refresh();
                Messages.Notice("تم حفظ حد " + user.Name + ".");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر حفظ الحد", ex.Message);
            }
        }

        private void Record_Click(object sender, RoutedEventArgs e)
        {
            var user = _userBox.SelectedItem as User;
            var material = _materialBox.SelectedItem as Material;
            if (user == null || material == null)
            {
                Messages.Warn("الاستهلاك", "اختر الموظف والصنف.");
                return;
            }

            try
            {
                ConsumptionRepo.Record(user.Id, material.Id, Money.Parse(_qtyBox.Text), _noteBox.Text);
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تسجيل الاستهلاك", ex.Message);
                return;
            }

            _qtyBox.Text = "1";
            _noteBox.Text = "";
            Refresh();
            Messages.Notice("تم تسجيل الاستهلاك وخصم الكمية من المخزون.");
        }
    }
}
