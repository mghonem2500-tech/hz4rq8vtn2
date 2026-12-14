using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier
{
    /// <summary>
    /// Five short steps on the very first launch. Every step can be skipped and every value
    /// has a sensible default; once finished it never opens again.
    /// </summary>
    public partial class SetupWindow : Window
    {
        private readonly string[] _titles = { "الترحيب", "بيانات الكافيه", "الطابعة والوردية", "الترابيزات", "حساب المدير", "جاهز" };
        private int _step;
        private readonly List<TextBlock> _marks = new List<TextBlock>();

        public SetupWindow()
        {
            InitializeComponent();
            Loaded += (s, e) => Prepare();
        }

        internal void Prepare()
        {
            {
                CafeNameBox.Text = SettingsRepo.CafeName;
                CurrencyBox.Text = SettingsRepo.Get("currency", "ج.م");
                DayStartBox.Text = BusinessDate.StartHour.ToString(CultureInfo.InvariantCulture);
                TableCountBox.Text = "12";
                SectionsBox.Text = "الصالة، التراس";
                ManagerNameBox.Text = "";
                ManagerUserBox.Text = "manager";
                ManagerPinBox.Password = "";
                BuildStepList();
                LoadPrinters();
                ShowStep(0);
            }
        }

        private void BuildStepList()
        {
            StepList.Children.Clear();
            _marks.Clear();
            for (var i = 0; i < _titles.Length; i++)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
                var mark = new TextBlock
                {
                    Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                    Width = 24,
                    Height = 24,
                    TextAlignment = TextAlignment.Center,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x13, 0x32)),
                    Background = new SolidColorBrush(Color.FromRgb(0x9F, 0xA8, 0xC4)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var label = new TextBlock
                {
                    Text = _titles[i],
                    Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD2, 0xEA)),
                    FontSize = 12.5,
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(mark);
                row.Children.Add(label);
                StepList.Children.Add(row);
                _marks.Add(mark);
            }
        }

        private void LoadPrinters()
        {
            PrinterCombo.Items.Clear();
            foreach (var printer in EscPosPrinter.InstalledPrinters()) PrinterCombo.Items.Add(printer);
            if (PrinterCombo.Items.Count > 0)
            {
                var configured = SettingsRepo.PrinterName;
                if (!string.IsNullOrWhiteSpace(configured) && PrinterCombo.Items.Contains(configured))
                    PrinterCombo.SelectedItem = configured;
                else
                {
                    var def = EscPosPrinter.DefaultPrinter();
                    PrinterCombo.SelectedItem = PrinterCombo.Items.Contains(def) ? def : PrinterCombo.Items[0];
                }
            }
            else
            {
                PrintStatus.Text = "لا توجد طابعات مثبتة على هذا الجهاز. يمكنك اختيار الطابعة لاحقاً من الإعدادات.";
            }
        }

        internal void ShowStepForRender(int step)
        {
            ShowStep(step);
        }

        private void ShowStep(int step)
        {
            _step = step;
            StepWelcome.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
            StepCafe.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
            StepPrinter.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
            StepTables.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
            StepManager.Visibility = step == 4 ? Visibility.Visible : Visibility.Collapsed;
            StepDone.Visibility = step == 5 ? Visibility.Visible : Visibility.Collapsed;

            BackButton.Visibility = step > 0 && step < 5 ? Visibility.Visible : Visibility.Collapsed;
            SkipButton.Visibility = step < 5 ? Visibility.Visible : Visibility.Collapsed;
            NextButton.Content = step == 5 ? "ابدأ الاستخدام" : (step == 0 ? "لنبدأ" : "التالي");

            for (var i = 0; i < _marks.Count; i++)
            {
                var done = i < step;
                var current = i == step;
                _marks[i].Background = new SolidColorBrush(current
                    ? Color.FromRgb(0xC9, 0xA2, 0x27)
                    : done ? Color.FromRgb(0x4C, 0x9A, 0x6A) : Color.FromRgb(0x33, 0x41, 0x66));
                _marks[i].Foreground = new SolidColorBrush(current
                    ? Color.FromRgb(0x0B, 0x13, 0x32)
                    : Color.FromRgb(0xE8, 0xEC, 0xF6));
            }

            if (step == 5) BuildSummary();
        }

        private string _pickedLogo;
        private bool _managerOnly;

        private void PickLogo_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "اختار صورة اللوجو",
                Filter = "صور (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (dialog.ShowDialog() != true) return;
            _pickedLogo = dialog.FileName;
            try
            {
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(_pickedLogo, UriKind.Absolute);
                image.EndInit();
                SetupLogoPreview.Source = image;
            }
            catch { }
            LogoHint.Text = System.IO.Path.GetFileName(_pickedLogo);
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_step >= 5)
            {
                Finish();
                return;
            }
            if (_step == 4 && !ApplyManager()) return;
            if (_step > 0 && _step != 4) ApplyStep(_step);
            if (_managerOnly && _step == 4)
            {
                Finish();
                return;
            }
            ShowStep(_step + 1);
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_step > 0) ShowStep(_step - 1);
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            // the manager account is the door into the program, so it is the one step with no skip
            if (_step == 4) { ManagerHint.Text = "حساب المدير مطلوب: البرنامج لا يفتح من غير مدير."; return; }
            ShowStep(_step + 1);
        }

        /// <summary>Reopens just the manager step, for a shop that ended up with no manager at all.</summary>
        internal void StartManagerOnly()
        {
            _managerOnly = true;
            ManagerHint.Text = "البرنامج محتاج حساب مدير عشان يفتح. حدد اسم الدخول والرقم السري.";
            ShowStep(4);
        }

        private void ApplyStep(int step)
        {
            switch (step)
            {
                case 1:
                    if (!string.IsNullOrWhiteSpace(CafeNameBox.Text)) SettingsRepo.Set("cafe_name", CafeNameBox.Text.Trim());
                    if (!string.IsNullOrWhiteSpace(_pickedLogo)) Brand.SetLogo(_pickedLogo);
                    if (!string.IsNullOrWhiteSpace(CurrencyBox.Text)) SettingsRepo.Set("currency", CurrencyBox.Text.Trim());
                    break;
                case 2:
                    var printer = PrinterCombo.SelectedItem as string;
                    if (!string.IsNullOrEmpty(printer)) SettingsRepo.Set("printer_name", printer);
                    int hour;
                    if (int.TryParse(DayStartBox.Text.Trim(), out hour) && hour >= 0 && hour <= 23)
                        SettingsRepo.Set("business_day_start_hour", hour.ToString(CultureInfo.InvariantCulture));
                    break;
                case 3:
                    ApplyTables();
                    break;

            }
        }

        private void ApplyTables()
        {
            try
            {
                int count;
                if (!int.TryParse(TableCountBox.Text.Trim(), out count) || count < 0 || count > 80) count = 12;

                var sections = new List<string>();
                foreach (var part in (SectionsBox.Text ?? "").Split(new[] { ',', '،' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = part.Trim();
                    if (name.Length > 0 && !sections.Contains(name)) sections.Add(name);
                }
                if (sections.Count == 0) sections.Add("الصالة");

                SettingsRepo.Set("sections", string.Join("|", sections.ToArray()));
                SettingsRepo.Set("table_count", count.ToString(CultureInfo.InvariantCulture));

                // only reshape tables while the cafe has no orders yet
                var used = Db.ScalarInt("SELECT COUNT(*) FROM order_lines") + Db.ScalarInt("SELECT COUNT(*) FROM rentals");
                if (used > 0) return;

                Db.Exec("DELETE FROM cafe_tables WHERE type <> 'rental'");
                for (var i = 1; i <= count; i++)
                {
                    var section = sections[(i - 1) % sections.Count];
                    Db.Exec(@"INSERT INTO cafe_tables(id, name, type, section, capacity, customer_name, sort_order, is_active, created_at, updated_at)
                              VALUES(@p0, @p1, 'regular', @p2, 4, '', @p3, 1, @p4, @p4)",
                        "table" + i.ToString(CultureInfo.InvariantCulture),
                        "ترابيزة " + i.ToString(CultureInfo.InvariantCulture),
                        section, i, DateTime.Now);
                }
                Db.Exec("UPDATE cafe_tables SET section = @p0 WHERE type = 'rental'", sections[0]);
            }
            catch { }
        }

        /// <summary>
        /// Creates the manager, and says why when it cannot. A shop with no manager has no way in,
        /// so this is the one step the wizard insists on: a username, and a password long enough.
        /// </summary>
        private bool ApplyManager()
        {
            try
            {
                if (UserRepo.ActiveManagers() > 0) return true;
                var name = (ManagerNameBox.Text ?? "").Trim();
                var username = (ManagerUserBox.Text ?? "").Trim();
                var pin = (ManagerPinBox.Password ?? "").Trim();
                if (name.Length == 0) name = "المدير";
                if (username.Length == 0) username = "manager";

                var problem = PasswordHash.Problem(pin);
                if (problem != null) { ManagerHint.Text = problem; return false; }
                if (UserRepo.ByUsername(username) != null)
                {
                    ManagerHint.Text = "اسم الدخول ده مستخدم بالفعل. اختار غيره.";
                    return false;
                }
                UserRepo.Add(name, username, pin, UserRepo.Manager);
                ManagerHint.Text = "";
                return true;
            }
            catch (Exception ex)
            {
                ManagerHint.Text = ex.Message;
                return false;
            }
        }

        private void BuildSummary()
        {
            var sections = SettingsRepo.Get("sections", "الصالة");
            var count = SettingsRepo.GetInt("table_count", 12);
            var printer = SettingsRepo.PrinterName;
            SummaryText.Text =
                "الكافيه: " + SettingsRepo.CafeName + " · العملة " + SettingsRepo.Get("currency", "ج.م") + "\n" +
                "الترابيزات: " + count + " في " + sections.Replace("|", "، ") + "\n" +
                "الطابعة: " + (string.IsNullOrEmpty(printer) ? "لم تُحدد بعد" : printer) + "\n" +
                "بداية يوم العمل: الساعة " + BusinessDate.StartHour + "\n" +
                "المستخدمون: " + UserRepo.Count() + " (المدير جاهز)";
        }

        private void TestPrint_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var printer = PrinterCombo.SelectedItem as string;
                if (string.IsNullOrEmpty(printer))
                {
                    PrintStatus.Text = "اختر طابعة أولاً.";
                    return;
                }
                var image = ReceiptRenderer.RenderProbe();
                EscPosPrinter.PrintBitmap(printer, image);
                PrintStatus.Text = "تم إرسال صفحة تجريبية إلى " + printer + ".";
            }
            catch (Exception ex)
            {
                PrintStatus.Text = "تعذرت الطباعة: " + ex.Message;
            }
        }

        private void Finish()
        {
            SettingsRepo.Set("setup_done", "1");
            DialogResult = true;
        }
    }
}
