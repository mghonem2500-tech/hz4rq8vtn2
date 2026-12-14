using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class SettingsView : UserControl
    {
        public event Action SettingsChanged;

        public SettingsView()
        {
            InitializeComponent();
            Loaded += (s, e) => { LoadValues(); LoadPrinters(); LoadBrand(); };
        }


        /// <summary>Shows one tab for the 1024 pictures, so every tab can be seen without clicking.</summary>
        public void ShowTabForRender(int index)
        {
            if (SettingsTabs != null && index >= 0 && index < SettingsTabs.Items.Count)
                SettingsTabs.SelectedIndex = index;
        }

        /// <summary>The tab names in order, so a test can hold the screen to its structure.</summary>
        public string[] TabHeadersForTest()
        {
            var names = new System.Collections.Generic.List<string>();
            if (SettingsTabs == null) return names.ToArray();
            foreach (var item in SettingsTabs.Items)
            {
                var tab = item as TabItem;
                if (tab != null) names.Add(Convert.ToString(tab.Header));
            }
            return names.ToArray();
        }

        /// <summary>A percentage typed into a settings box, clamped to 0-100 and stored plainly.</summary>
        internal static string Percent(string text)
        {
            decimal value;
            if (!decimal.TryParse((text ?? "").Trim(), System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out value))
                return "0";
            if (value < 0m) value = 0m;
            if (value > 100m) value = 100m;
            return value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        private void LoadBrand()
        {
            if (LogoPreview != null)
            {
                // the preview shows exactly what will print: the shop's own file, or nothing
                var shopLogo = Brand.ShopLogo();
                LogoPreview.Source = shopLogo;
                if (LogoEmptyText != null)
                    LogoEmptyText.Visibility = shopLogo == null ? Visibility.Visible : Visibility.Collapsed;
                // nothing to clear until a logo is set
                if (ClearLogoButton != null) ClearLogoButton.IsEnabled = shopLogo != null;
            }
            if (LoyaltyCheck != null) LoyaltyCheck.IsChecked = CustomerRepo.Enabled;
        }

        private void PickLogo_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "اختار صورة اللوجو",
                Filter = "صور (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (dialog.ShowDialog() != true) return;
            Brand.SetLogo(dialog.FileName);
            LoadBrand();
            if (SettingsChanged != null) SettingsChanged();
        }

        private void ClearLogo_Click(object sender, RoutedEventArgs e)
        {
            Brand.SetLogo("");
            LoadBrand();
            if (SettingsChanged != null) SettingsChanged();
        }

        public void LoadValues()
        {
            VersionText.Text = "الإصدار " + UpdateChecker.CurrentVersion;
            DiscountEnabledCheck.IsChecked = SettingsRepo.Get("discount_enabled", "1") == "1";
            DiscountDefaultBox.Text = SettingsRepo.Get("discount_default_percent", "0");
            TaxEnabledCheck.IsChecked = SettingsRepo.Get("tax_enabled", "0") == "1";
            TaxPercentBox.Text = SettingsRepo.Get("tax_percent", "0");
            CafeNameBox.Text = SettingsRepo.CafeName;
            CurrencyBox.Text = SettingsRepo.Get("currency", "ج.م");
            FooterBox.Text = SettingsRepo.Footer;
            VendorLineBox.Text = SettingsRepo.Get("receipt_vendor_line_text", "CafeCashier");
            VendorLineCheck.IsChecked = SettingsRepo.Get("receipt_vendor_line_show", "0") == "1";
            FillHours();
            BackupCheck.IsChecked = SettingsRepo.GetInt("auto_backup_enabled", 1) == 1;
            Rate30Box.Text = Money.Format(RentalRepo.Rate30);
            Rate60Box.Text = Money.Format(RentalRepo.Rate60);
            RateOpenBox.Text = Money.Format(RentalRepo.RateOpen);
            ThemeBox.SelectedIndex = ThemeManager.Saved() == ThemeManager.Dark ? 1 : 0;
            NegativeStockCheck.IsChecked = StockRules.AllowSellingBeyondStock;
            PortBox.Text = NetServer.SavedPort.ToString();
            PaperWidthBox.SelectedIndex = SettingsRepo.Get("receipt_paper_width", "80") == "58" ? 1 : 0;
            GlassCheck.IsChecked = Glass.Enabled;
            var fontScale = SettingsRepo.GetInt("receipt_font_scale", 100);
            ReceiptFontBox.SelectedIndex = fontScale >= 115 ? 1 : (fontScale <= 90 ? 2 : 0);
            ReceiptLogoCheck.IsChecked = SettingsRepo.Get("receipt_show_logo", "1") == "1";
            RefreshNetwork();
            LoadTouch();
        }

        public void LoadPrinters()
        {
            PrinterCombo.Items.Clear();
            var printers = EscPosPrinter.InstalledPrinters();
            foreach (var printer in printers) PrinterCombo.Items.Add(printer);

            var configured = SettingsRepo.PrinterName;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                if (!PrinterCombo.Items.Contains(configured)) PrinterCombo.Items.Add(configured);
                PrinterCombo.SelectedItem = configured;
            }
            else if (PrinterCombo.Items.Count > 0)
            {
                var def = EscPosPrinter.DefaultPrinter();
                PrinterCombo.SelectedItem = PrinterCombo.Items.Contains(def) ? def : PrinterCombo.Items[0];
            }

            if (printers.Count == 0)
                StatusText.Text = "لم يتم العثور على طابعات مثبتة على هذا الجهاز.";
        }

        private void RefreshPrinters_Click(object sender, RoutedEventArgs e)
        {
            LoadPrinters();
        }

        /// <summary>
        /// A real receipt on the real printer, at the paper width the shop chose, so the counter can
        /// see the Arabic and the fit before the first customer of the day.
        /// </summary>
        private void TestPrint_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var printer = PrinterCombo.SelectedItem as string;
                if (string.IsNullOrWhiteSpace(printer)) printer = SettingsRepo.PrinterName;
                if (string.IsNullOrWhiteSpace(printer)) printer = EscPosPrinter.DefaultPrinter();
                if (string.IsNullOrWhiteSpace(printer))
                {
                    PrintStateText.Text = "لا توجد طابعة مختارة. اختر الطابعة أولاً.";
                    return;
                }

                var width = PaperWidthBox.SelectedIndex == 1 ? ReceiptRenderer.DotWidth58mm : ReceiptRenderer.DotWidth80mm;
                var image = ReceiptRenderer.RenderProbe(width);
                EscPosPrinter.PrintBitmap(printer, image);
                PrintStateText.Text = "تم إرسال فاتورة تجريبية إلى " + printer + " على ورق "
                    + (PaperWidthBox.SelectedIndex == 1 ? "58 مم" : "80 مم") + ".";
            }
            catch (Exception ex)
            {
                PrintStateText.Text = "تعذرت الطباعة: " + ex.Message;
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var taxRateText = Percent(TaxPercentBox.Text);
            if (TaxEnabledCheck.IsChecked == true && (taxRateText == "0" || taxRateText == "0.00"))
            {
                Messages.Warn("نسبة الضريبة", "أدخل نسبة ضريبة أكبر من صفر قبل تشغيل الضريبة، أو أوقف التشغيل.");
                TaxPercentBox.Focus();
                return;
            }
            SettingsRepo.Set("discount_enabled", DiscountEnabledCheck.IsChecked == true ? "1" : "0");
            SettingsRepo.Set("discount_default_percent", Percent(DiscountDefaultBox.Text));
            SettingsRepo.Set("tax_enabled", TaxEnabledCheck.IsChecked == true ? "1" : "0");
            SettingsRepo.Set("tax_percent", taxRateText);
            SettingsRepo.Set("cafe_name", CafeNameBox.Text.Trim());
            SettingsRepo.Set("currency", CurrencyBox.Text.Trim());
            SettingsRepo.Set("receipt_footer", FooterBox.Text.Trim());
            SettingsRepo.Set("receipt_vendor_line_text", VendorLineBox.Text.Trim());
            SettingsRepo.Set("receipt_vendor_line_show", VendorLineCheck.IsChecked == true ? "1" : "0");
            var dayStart = HourOf(DayStartBox, BusinessDate.StartHour);
            var dayEnd = HourOf(DayEndBox, BusinessDate.EndHour);
            if (BusinessDate.ValidHours(dayStart, dayEnd))
            {
                SettingsRepo.Set("business_day_start_hour", dayStart.ToString());
                SettingsRepo.Set("business_day_end_hour", dayEnd.ToString());
            }
            SettingsRepo.Set("auto_backup_enabled", BackupCheck.IsChecked == true ? "1" : "0");
            StockRules.AllowSellingBeyondStock = NegativeStockCheck.IsChecked == true;
            SettingsRepo.Set("rental_price_30min", Money.Format(Money.Parse(Rate30Box.Text)));
            SettingsRepo.Set("rental_price_60min", Money.Format(Money.Parse(Rate60Box.Text)));
            SettingsRepo.Set("rental_price_open_half_hour", Money.Format(Money.Parse(RateOpenBox.Text)));

            var printer = PrinterCombo.SelectedItem as string;
            SettingsRepo.Set("printer_name", printer ?? "");
            SettingsRepo.Set("receipt_paper_width", PaperWidthBox.SelectedIndex == 1 ? "58" : "80");
            var scale = ReceiptFontBox.SelectedIndex == 1 ? 120 : (ReceiptFontBox.SelectedIndex == 2 ? 85 : 100);
            SettingsRepo.Set("receipt_font_scale", scale.ToString());
            SettingsRepo.Set("receipt_show_logo", ReceiptLogoCheck.IsChecked == true ? "1" : "0");
            SaveTouchSettings();
            var glassNow = GlassCheck.IsChecked == true;
            if (glassNow != Glass.Enabled) Glass.Enabled = glassNow;

            var theme = ThemeBox.SelectedIndex == 1 ? ThemeManager.Dark : ThemeManager.Light;
            var themeChanged = !string.Equals(theme, ThemeManager.Saved(), StringComparison.OrdinalIgnoreCase);
            SettingsRepo.Set("theme", theme);
            if (themeChanged) ThemeManager.Apply(theme);

            SettingsRepo.Set("loyalty_enabled", LoyaltyCheck.IsChecked == true ? "1" : "0");

            StatusText.Text = themeChanged ? "تم حفظ الإعدادات وتغيير المظهر." : "تم حفظ الإعدادات.";
            if (SettingsChanged != null) SettingsChanged();
        }





        private void FillHours()
        {
            DayStartBox.Items.Clear();
            DayEndBox.Items.Clear();
            for (var hour = 0; hour < 24; hour++)
            {
                DayStartBox.Items.Add(new ComboBoxItem { Content = BusinessDate.HourText(hour), Tag = hour });
                DayEndBox.Items.Add(new ComboBoxItem { Content = BusinessDate.HourText(hour), Tag = hour });
            }
            DayStartBox.SelectedIndex = BusinessDate.StartHour;
            DayEndBox.SelectedIndex = BusinessDate.EndHour;
            DayWindowText.Text = "يوم العمل الحالي: " + BusinessDate.WindowLabel(DateTime.Now);
        }

        private static int HourOf(ComboBox box, int fallback)
        {
            var item = box.SelectedItem as ComboBoxItem;
            if (item == null || !(item.Tag is int)) return fallback;
            return (int)item.Tag;
        }

        private void SaveDayWindow_Click(object sender, RoutedEventArgs e)
        {
            var start = HourOf(DayStartBox, BusinessDate.StartHour);
            var end = HourOf(DayEndBox, BusinessDate.EndHour);
            if (!BusinessDate.ValidHours(start, end))
            {
                Messages.Warn("يوم العمل", "اختار ساعة بداية وساعة نهاية من القائمة.");
                return;
            }
            SettingsRepo.Set("business_day_start_hour", start.ToString());
            SettingsRepo.Set("business_day_end_hour", end.ToString());
            DayWindowText.Text = "يوم العمل الحالي: " + BusinessDate.WindowLabel(DateTime.Now);
            Messages.Notice("تم حفظ يوم العمل: " + BusinessDate.WindowLabel(DateTime.Now));
        }

        private void LoadTouch()
        {
            try
            {
                var mode = TouchSettings.Mode;
                var index = mode == TouchSettings.ModeOn ? 1 : (mode == TouchSettings.ModeOff ? 2 : 0);
                if (TouchModeBox.Items.Count > index) TouchModeBox.SelectedIndex = index;
                TouchLockCheck.IsChecked = TouchSettings.Locked;

                var state = TouchSettings.TouchCapable
                    ? "هذا الجهاز به شاشة لمس. الحالة الآن: " + (TouchSettings.Enabled ? "يعمل" : "متوقف")
                      + (TouchSettings.Locked ? " · مقفول: لا يمكن تغيير الحجم أو الموضع" : " · يمكن تغيير الحجم والموضع")
                    : "هذا الجهاز لا يحتوي شاشة لمس، لذا يبقى الإدخال باللمس متوقفاً في الوضع التلقائي."
                      + (TouchSettings.Enabled ? " (مفعّل يدوياً)" : "");
                TouchStateText.Text = state;
            }
            catch (Exception ex)
            {
                TouchStateText.Text = "تعذر تحميل إعدادات اللمس: " + ex.Message;
            }
        }

        /// <summary>Touch settings save with the one save on the screen, not with a button of their own.</summary>
        private void SaveTouchSettings()
        {
            var mode = TouchModeBox.SelectedIndex == 1 ? TouchSettings.ModeOn
                : (TouchModeBox.SelectedIndex == 2 ? TouchSettings.ModeOff : TouchSettings.ModeAuto);
            TouchSettings.Mode = mode;

            var wantLock = TouchLockCheck.IsChecked == true;
            if (wantLock != TouchSettings.Locked)
            {
                if (!Session.Can(Permissions.Settings))
                {
                    TouchLockCheck.IsChecked = TouchSettings.Locked;
                    TouchStateText.Text = "تغيير قفل اللمس يحتاج مستخدماً لديه صلاحية الإعدادات.";
                    LoadTouch();
                    return;
                }
                TouchSettings.Locked = wantLock;
            }
            LoadTouch();
        }

        private void SaveTouch_Click(object sender, RoutedEventArgs e)
        {
            var mode = TouchModeBox.SelectedIndex == 1 ? TouchSettings.ModeOn
                : (TouchModeBox.SelectedIndex == 2 ? TouchSettings.ModeOff : TouchSettings.ModeAuto);
            TouchSettings.Mode = mode;

            var wantLock = TouchLockCheck.IsChecked == true;
            if (wantLock && !TouchSettings.Locked && !Session.Can(Permissions.Settings))
            {
                TouchLockCheck.IsChecked = false;
                TouchStateText.Text = "لا تملك صلاحية الإعدادات لتغيير قفل اللمس.";
                return;
            }
            if (!wantLock && TouchSettings.Locked && !Session.Can(Permissions.Settings))
            {
                TouchLockCheck.IsChecked = true;
                TouchStateText.Text = "فتح القفل يحتاج مستخدماً لديه صلاحية الإعدادات.";
                return;
            }

            TouchSettings.Locked = wantLock;
            LoadTouch();
        }

        private void ShowNumpad_Click(object sender, RoutedEventArgs e)
        {
            OpenPad(OnScreenInput.PadKind.Number);
        }

        private void ShowKeyboard_Click(object sender, RoutedEventArgs e)
        {
            OpenPad(OnScreenInput.PadKind.Text);
        }

        private void OpenPad(OnScreenInput.PadKind kind)
        {
            TouchHook.CloseOpen();
            var pad = new OnScreenInput(kind, null);
            pad.Owner = Window.GetWindow(this);
            pad.Show();
        }

        private void RefreshDevices()
        {
            var count = NetDevices.Count();
            DevicesText.Text = count == 0
                ? "لا يوجد أي جهاز مربوط الآن."
                : "الأجهزة المربوطة: " + count + ". كل جهاز يدخل باسم المستخدم والرقم السري الخاصين به، والصلاحيات تُفحص على الخادم.";
        }

        private void RevokeDevices_Click(object sender, RoutedEventArgs e)
        {
            var removed = NetDevices.RevokeAll();
            RefreshDevices();
            LoadTouch();
            NetStatusText.Text = removed == 0
                ? "لا توجد أجهزة مربوطة لقطعها."
                : "تم قطع " + ArabicWords.Devices(removed) + ". ستحتاج الأجهزة للربط من جديد برمز الربط.";
        }

        private void RefreshQr()
        {
            try
            {
                var url = NetServer.AddressText() + "/?t=" + NetServer.Token();
                using (var generator = new QRCoder.QRCodeGenerator())
                using (var data = generator.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.Q))
                using (var png = new QRCoder.PngByteQRCode(data))
                {
                    var bytes = png.GetGraphic(6);
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = new MemoryStream(bytes);
                    image.EndInit();
                    image.Freeze();
                    QrImage.Source = image;
                }
            }
            catch
            {
                QrImage.Source = null;
            }
        }

        public void RefreshNetwork()
        {
            NetAddressText.Text = NetServer.AddressText();
            NetTokenText.Text = NetServer.Token();
            RefreshQr();
            RefreshDevices();

            var running = NetServer.Running;
            ServerToggle.Content = running ? "إيقاف الخادم" : "تشغيل الخادم";
            PortBox.IsEnabled = !running;
            NetStateText.Text = running ? "الخادم يعمل" : "الخادم متوقف";
            NetStateDot.Fill = (Brush)FindResource(running ? "BrassBrush" : "MutedBrush");
            NetStateDetail.Text = running
                ? (string.IsNullOrEmpty(NetServer.LastWarning)
                    ? "متأكد إنه بيرد على " + NetServer.AddressText() + " — افتح العنوان ده من الهاتف وأدخل الرمز " + NetServer.Token() + "."
                    : NetServer.LastWarning + " العنوان: " + NetServer.AddressText() + " — الرمز " + NetServer.Token() + ".")
                : "اضغط تشغيل الخادم. البرنامج هيفتح المنفذ، ويبعت طلب حقيقي للعنوان، وما يقولك جاهز غير لما يوصله رد.";

            var allowed = !running || NetServer.FirewallRuleExists(NetServer.Port);
            FirewallHint.Visibility = allowed ? Visibility.Collapsed : Visibility.Visible;
            FirewallCommandBox.Text = NetServer.FirewallCommand(running ? NetServer.Port : NetServer.SavedPort);
        }

        private void SaveNetwork_Click(object sender, RoutedEventArgs e)
        {
            if (NetServer.Running)
            {
                NetServer.Stop();
                SettingsRepo.Set("server_enabled", "0");
                RefreshNetwork();
                NetStatusText.Text = "تم إيقاف الخادم. المنفذ اتقفل ومفيش جهاز هيقدر يفتح الصفحة دلوقتي.";
                return;
            }

            int port;
            if (!int.TryParse(PortBox.Text.Trim(), out port) || port < 1024 || port > 65535)
            {
                NetStatusText.Text = "المنفذ غير صالح. اختر رقماً بين 1024 و65535.";
                return;
            }

            SettingsRepo.Set("server_port", port.ToString());
            SettingsRepo.Set("server_enabled", "1");

            // Windows has to let the port through once, or the phone cannot reach this machine
            // even while the server is running. This is the only prompt the shop should see.
            var allowed = NetServer.TryAddFirewallRule(port);

            NetStatusText.Text = "جاري تشغيل الخادم والتأكد إنه بيرد…";
            ServerToggle.IsEnabled = false;
            try
            {
                if (NetServer.Start(port))
                {
                    NetStatusText.Text = "الخادم يعمل ومتأكد إنه بيرد على " + NetServer.AddressText() + ".";
                    if (!allowed)
                        NetStatusText.Text += " بس ويندوز لسه مش مسمح للمنفذ في جدار الحماية، فالهاتف ممكن ما يوصلوش. نفّذ السطر المكتوب تحت مرة واحدة.";
                }
                else
                {
                    SettingsRepo.Set("server_enabled", "0");
                    NetStatusText.Text = "الخادم لم يعمل: " + NetServer.LastError;
                }
            }
            finally
            {
                ServerToggle.IsEnabled = true;
            }
            RefreshNetwork();
        }

        private void CopyFirewallCommand_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(FirewallCommandBox.Text);
                NetStatusText.Text = "تم نسخ الأمر. نفّذه في Command Prompt مفتوح كمسؤول.";
            }
            catch (Exception ex)
            {
                NetStatusText.Text = "تعذر النسخ: " + ex.Message;
            }
        }

        private void CopyAddress_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(NetServer.AddressText());
                NetStatusText.Text = "تم نسخ العنوان: " + NetServer.AddressText();
            }
            catch (Exception ex)
            {
                NetStatusText.Text = "تعذر النسخ: " + ex.Message;
            }
        }

        private void OpenBrowser_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(NetServer.AddressText()) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                NetStatusText.Text = "تعذر فتح المتصفح: " + ex.Message;
            }
        }

        private void Backup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var path = Backup.BackupNow();
                StatusText.Text = "تم إنشاء نسخة احتياطية: " + path;
            }
            catch (Exception ex)
            {
                StatusText.Text = "تعذر إنشاء النسخة الاحتياطية: " + ex.Message;
            }
        }

        private void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            StatusText.Text = "جاري فحص التحديثات...";
            try
            {
                var info = UpdateChecker.Check();
                if (info == null) StatusText.Text = "لا يوجد تحديث جديد. الإصدار الحالي " + UpdateChecker.CurrentVersion;
                else StatusText.Text = "يوجد تحديث جديد: " + info.Version + " — " + info.Url;
            }
            catch (Exception ex)
            {
                StatusText.Text = "تعذر فحص التحديثات: " + ex.Message;
            }
        }

        private void OpenData_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = System.IO.Path.GetDirectoryName(Db.DbPath);
                Process.Start("explorer.exe", "\"" + folder + "\"");
            }
            catch (Exception ex)
            {
                StatusText.Text = "تعذر فتح المجلد: " + ex.Message;
            }
        }
    }
}
