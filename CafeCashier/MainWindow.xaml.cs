using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;
using CafeCashier.Views;

namespace CafeCashier
{
    public partial class MainWindow : Window
    {
        private UpdateInfo _update;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
            PreviewKeyDown += MainWindow_PreviewKeyDown;
            HookNavItems();
        }

        /// <summary>Two shortcuts and no more, so nothing collides: F2 to the search box, F9 to settle.</summary>
        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F2)
            {
                if (FocusSearchBox()) e.Handled = true;
            }
            else if (e.Key == Key.F9)
            {
                if (!Session.Can(Permissions.Tables)) return;
                var pos = ContentHost.Content as PosView;
                if (pos == null)
                {
                    ShowPos();
                    pos = ContentHost.Content as PosView;
                }
                if (pos != null && pos.BeginSettle()) e.Handled = true;
            }
        }

        /// <summary>Puts the cursor in the screen's search box, when the screen has one.</summary>
        private bool FocusSearchBox()
        {
            var box = FindSearchBox(ContentHost.Content as DependencyObject);
            if (box == null) return false;
            box.Focus();
            box.SelectAll();
            return true;
        }

        private static TextBox FindSearchBox(DependencyObject root)
        {
            if (root == null) return null;
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var box = child as TextBox;
                if (box != null && box.Name == "SearchBox") return box;
                var found = FindSearchBox(child);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>
        /// The first screen after the password is the step the program used to die on. Each stage
        /// is logged before it runs, so a log names the stage that failed, and a failure here is
        /// reported instead of ending the process.
        /// </summary>
        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                App.LogStep("main window loaded: brand");
                CafeNameText.Text = Brand.Name;
                if (BrandLogo != null) BrandLogo.Source = Brand.Logo();

                App.LogStep("main window loaded: permissions");
                ApplyPermissions();

                App.LogStep("main window loaded: header");
                RefreshHeader();

                App.LogStep("main window loaded: network");
                StartNetwork();

                App.LogStep("main window loaded: first screen");
                if (Session.Can(Permissions.Tables)) ShowDashboard();
                else if (ShiftRepo.Active() == null && Session.Can(Permissions.Shift)) ShowShift();
                else if (Session.Can(Permissions.Tables)) ShowTables();
                else ShowFirstAllowed();

                App.LogStep("main window loaded: screen is " +
                    (ContentHost.Content == null ? "none" : ContentHost.Content.GetType().Name));
            }
            catch (Exception ex)
            {
                App.Report("أول شاشة بعد تسجيل الدخول", ex);
            }
        }


        private void StartNetwork()
        {
            if (!NetServer.Enabled) return;
            if (NetServer.Running) { ShowNetChip(); return; }
            if (NetServer.Start(NetServer.SavedPort)) ShowNetChip();
            else
            {
                NetChip.Visibility = Visibility.Visible;
                NetChipText.Text = "الخادم متوقف";
            }
        }

        private void ShowNetChip()
        {
            NetChip.Visibility = Visibility.Visible;
            NetChipText.Text = "الهاتف: " + NetServer.AddressText();
        }

        protected override void OnClosed(EventArgs e)
        {
            NetServer.Stop();
            base.OnClosed(e);
        }

        private static readonly string[][] NavGroups =
        {
            new[] { "MenuSell", "GroupSell" },
            new[] { "MenuDaily", "GroupDaily" },
            new[] { "MenuStock", "GroupStock" },
            new[] { "MenuPurchases", "GroupPurchases" },
            new[] { "MenuMoney", "GroupMoney" },
            new[] { "MenuReports", "GroupReports" },
            new[] { "MenuSystem", "GroupSystem" }
        };

        private string _openGroup;

        /// <summary>
        /// Every page sits under one of the seven sections. A click on a section button opens its
        /// pages directly beneath it; a click anywhere else closes them. The panel is part of the
        /// window, not a popup, so it draws and screenshots with everything else.
        /// </summary>
        private void NavGroup_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button == null) return;
            var key = button.Tag as string;
            if (_openGroup == key) { CloseNavMenu(); return; }
            OpenNavGroup(key);
        }

        internal void OpenNavGroup(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            _openGroup = key;
            foreach (var pair in NavGroups)
            {
                var panel = FindName(pair[0]) as StackPanel;
                var button = FindName(pair[1]) as Button;
                if (panel == null || button == null) continue;
                panel.Visibility = pair[0] == key ? Visibility.Visible : Visibility.Collapsed;
                button.Style = (Style)FindResource(pair[0] == key ? "PrimaryButton" : "GhostButton");
            }

            NavMenuLayer.Visibility = Visibility.Visible;
            NavMenuPanel.UpdateLayout();
            // the section's own button is the anchor, not its panel; the panel's right edge lines up
            // with the button's right edge, which is the start edge in this right-to-left window
            string buttonName = null;
            foreach (var pair in NavGroups) if (pair[0] == key) buttonName = pair[1];
            var target = buttonName == null ? null : FindName(buttonName) as FrameworkElement;
            if (target != null)
            {
                NavMenuPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var width = NavMenuPanel.DesiredSize.Width;
                var origin = target.TranslatePoint(new Point(0, target.ActualHeight + 4), NavMenuLayer);
                var left = origin.X - width; // in this right-to-left window the point is the button's right edge
                if (left < 4) left = 4;
                Canvas.SetLeft(NavMenuPanel, left);
                Canvas.SetTop(NavMenuPanel, origin.Y);
            }
        }

        internal void CloseNavMenu()
        {
            _openGroup = null;
            NavMenuLayer.Visibility = Visibility.Collapsed;
            MarkActiveGroup();
        }

        private void NavMenuLayer_MouseDown(object sender, MouseButtonEventArgs e)
        {
            CloseNavMenu();
        }

        /// <summary>Marks the section that holds the page on screen, so the bar says where you are.</summary>
        private void MarkActiveGroup()
        {
            var primary = FindResource("PrimaryButton") as Style;
            var ghost = FindResource("GhostButton") as Style;
            foreach (var pair in NavGroups)
            {
                var button = FindName(pair[1]) as Button;
                var panel = FindName(pair[0]) as StackPanel;
                if (button == null || panel == null) continue;
                var active = false;
                foreach (var child in panel.Children)
                {
                    var item = child as Button;
                    if (item != null && item.Style == primary && item.Visibility == Visibility.Visible) active = true;
                }
                if (_openGroup != pair[0]) button.Style = active ? primary : ghost;
            }
        }

        /// <summary>A section whose pages are all hidden by permissions is not shown at all.</summary>
        private void HideEmptyGroups()
        {
            foreach (var pair in NavGroups)
            {
                var button = FindName(pair[1]) as Button;
                var panel = FindName(pair[0]) as StackPanel;
                if (button == null || panel == null) continue;
                var any = false;
                foreach (var child in panel.Children)
                {
                    var item = child as Button;
                    if (item != null && item.Visibility == Visibility.Visible) any = true;
                }
                button.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        /// <summary>Choosing a page closes the menu it was chosen from.</summary>
        private void HookNavItems()
        {
            foreach (var pair in NavGroups)
            {
                var panel = FindName(pair[0]) as StackPanel;
                if (panel == null) continue;
                foreach (var child in panel.Children)
                {
                    var item = child as Button;
                    if (item != null) item.Click += (s2, e2) => CloseNavMenu();
                }
            }
        }

        private bool AskSignIn()
        {
            var login = new LoginWindow { Owner = this };
            var ok = login.ShowDialog() == true;
            if (!ok) Close();
            return ok;
        }

        private void SignIn_Click(object sender, RoutedEventArgs e)
        {
            if (UserRepo.Count() == 0)
            {
                Messages.Info("المستخدمون", "لا يوجد موظفون مسجلون بعد. أضفهم من صفحة الموظفين.");
                return;
            }
            var login = new LoginWindow { Owner = this };
            if (login.ShowDialog() == true)
            {
                ApplyPermissions();
                RefreshHeader();
                ShowFirstAllowed();
            }
        }

        private void ApplyPermissions()
        {
            NavPos.Visibility = Visible(Session.Can(Permissions.Tables));
            NavReturns.Visibility = Visible(Session.Can(Permissions.Tables));
            NavSections.Visibility = Visible(Session.Can(Permissions.Tables));
            NavKitchen.Visibility = Visible(Session.Can(Permissions.Tables));
            NavSuppliers.Visibility = Visible(Session.Can(Permissions.Purchases));
            NavCustomers.Visibility = Visible(Session.Can(Permissions.Customers) && CustomerRepo.Enabled);
            NavDashboard.Visibility = Visible(Session.Can(Permissions.Tables) || Session.Can(Permissions.Reports));
            NavTables.Visibility = Visible(Session.Can(Permissions.Tables));
            NavShift.Visibility = Visible(Session.Can(Permissions.Shift));
            NavItems.Visibility = Visible(Session.Can(Permissions.Items));
            NavInventory.Visibility = Visible(Session.Can(Permissions.Inventory));
            NavQuickCount.Visibility = Visible(Session.Can(Permissions.Inventory));
            NavStockLog.Visibility = Visible(Session.Can(Permissions.Inventory));
            NavPurchases.Visibility = Visible(Session.Can(Permissions.Purchases));
            NavReports.Visibility = Visible(Session.Can(Permissions.Reports));
            NavShiftReport.Visibility = Visible(Session.Can(Permissions.Reports));
            NavTreasury.Visibility = Visible(Session.Can(Permissions.Treasury));
            NavExpenses.Visibility = Visible(Session.Can(Permissions.Expenses));
            NavStaff.Visibility = Visible(Session.Can(Permissions.Staff));
            NavConsumption.Visibility = Visible(Session.Can(Permissions.Staff));
            NavLogs.Visibility = Visible(Session.Can(Permissions.Settings));
            NavSettings.Visibility = Visible(Session.Can(Permissions.Settings));
            HideEmptyGroups();
        }

        private static Visibility Visible(bool allowed)
        {
            return allowed ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowFirstAllowed()
        {
            if (Session.Can(Permissions.Tables)) { ShowTables(); return; }
            if (Session.Can(Permissions.Shift)) { ShowShift(); return; }
            if (Session.Can(Permissions.Items)) { ShowItems(); return; }
            if (Session.Can(Permissions.Inventory)) { ShowInventory(); return; }
            if (Session.Can(Permissions.Purchases)) { ShowPurchases(); return; }
            if (Session.Can(Permissions.Reports)) { ShowReports(); return; }
            if (Session.Can(Permissions.Treasury)) { ShowTreasury(); return; }
            if (Session.Can(Permissions.Expenses)) { ShowExpenses(); return; }
            if (Session.Can(Permissions.Staff)) { ShowStaff(); return; }
            if (Session.Can(Permissions.Settings)) { ShowSettings(); return; }
        }

        internal void RenderShellChrome(string permission)
        {
            ApplyPermissions();
            RefreshHeader();
            SetActive(permission);
        }

        private void SetActive(string key)
        {
            var buttons = new System.Collections.Generic.Dictionary<string, System.Windows.Controls.Button>
            {
                { "pos", NavPos },
                { "dashboard", NavDashboard },
                { Permissions.Tables, NavTables },
                { Permissions.Shift, NavShift },
                { Permissions.Items, NavItems },
                { Permissions.Inventory, NavInventory },
                { "quickcount", NavQuickCount },
                { "stocklog", NavStockLog },
                { "sales", NavSales },
                { Permissions.Purchases, NavPurchases },
                { Permissions.Reports, NavReports },
                { "shiftreport", NavShiftReport },
                { Permissions.Treasury, NavTreasury },
                { Permissions.Expenses, NavExpenses },
                { Permissions.Staff, NavStaff },
                { "logs", NavLogs },
                { Permissions.Settings, NavSettings }
            };

            foreach (var pair in buttons)
            {
                pair.Value.Style = (Style)FindResource(pair.Key == key ? "PrimaryButton" : "GhostButton");
            }

            MarkActiveGroup();
        }

        public void ApplyBrand()
        {
            try
            {
                if (BrandLogo != null) BrandLogo.Source = Brand.Logo();
                if (CafeNameText != null) CafeNameText.Text = Brand.Name;
            }
            catch { }
        }

        public void RefreshHeader()
        {
            CafeNameText.Text = SettingsRepo.CafeName;
            BusinessDateText.Text = "يوم العمل: " + BusinessDate.WindowLabel(DateTime.Now);

            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                ShiftChipText.Text = "الوردية: مغلقة";
                ShiftChipText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
            }
            else
            {
                ShiftChipText.Text = "الوردية: مفتوحة · " + shift.CashierName;
                ShiftChipText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            }

            int occupied = 0;
            try
            {
                foreach (var status in TableRepo.Statuses())
                    if (status.IsOccupied) occupied++;
            }
            catch { }
            OccupiedChipText.Text = "مشغولة: " + occupied.ToString();

            var user = Session.Current;
            UserChipText.Text = user == null ? "بدون مستخدم" : user.Name + " · " + user.RoleLabel;
        }

        public void ShowUpdateBanner(UpdateInfo info)
        {
            _update = info;
            if (info == null) return;
            UpdateText.Text = "يوجد تحديث جديد (" + info.Version + ") - الإصدار الحالي " + UpdateChecker.CurrentVersion;
            UpdateBanner.Visibility = Visibility.Visible;
        }

        private void Update_Click(object sender, RoutedEventArgs e)
        {
            if (_update == null || string.IsNullOrWhiteSpace(_update.Url)) return;
            try { Process.Start(new ProcessStartInfo(_update.Url) { UseShellExecute = true }); }
            catch { }
        }

        private void HookScreenMotion()
        {
            var descriptor = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
                System.Windows.Controls.ContentControl.ContentProperty,
                typeof(System.Windows.Controls.ContentControl));
            if (descriptor != null)
                descriptor.AddValueChanged(ContentHost, (s, e) => Motion.Introduce(ContentHost.Content));
        }

        public void ShowTables()
        {
            SetActive(Permissions.Tables);
            var view = new TablesView();
            view.TableOpened += ShowTable;
            ContentHost.Content = view;
            RefreshHeader();
        }

        public void ShowTable(string tableId)
        {
            var view = new TableDetailView(tableId);
            view.BackRequested += ShowTables;
            ContentHost.Content = view;
            RefreshHeader();
        }

        public void ShowShift()
        {
            SetActive(Permissions.Shift);
            var view = new ShiftView();
            view.ShiftChanged += () => { RefreshHeader(); ShowTables(); };
            ContentHost.Content = view;
            RefreshHeader();
        }

        public void ShowItems()
        {
            SetActive(Permissions.Items);
            ContentHost.Content = new ItemsView();
            RefreshHeader();
        }

        public void ShowLogs()
        {
            SetActive("logs");
            var view = new LogsView();
            ContentHost.Content = view;
            view.Refresh();
            RefreshHeader();
        }

        public void ShowSettings()
        {
            SetActive(Permissions.Settings);
            var view = new SettingsView();
            view.SettingsChanged += () => { RefreshHeader(); ShowSettings(); };
            ContentHost.Content = view;
            RefreshHeader();
        }

        public void ShowStaff()
        {
            var view = new StaffView();
            view.StaffChanged += () => { ApplyPermissions(); RefreshHeader(); };
            ContentHost.Content = view;
            SetActive(Permissions.Staff);
            RefreshHeader();
        }

        private void NavStaff_Click(object sender, RoutedEventArgs e) { ShowStaff(); }

        public void ShowConsumption()
        {
            var view = new ConsumptionView();
            ContentHost.Content = view;
            SetActive(Permissions.Staff);
            RefreshHeader();
        }

        private void NavConsumption_Click(object sender, RoutedEventArgs e) { ShowConsumption(); }

        private void NavPos_Click(object sender, RoutedEventArgs e)
        {
            ShowPos();
        }

        private void NavReturns_Click(object sender, RoutedEventArgs e) { ShowReturns(); }

        private void NavSections_Click(object sender, RoutedEventArgs e) { ShowSections(); }

        private void NavKitchen_Click(object sender, RoutedEventArgs e) { ShowKitchen(); }

        private void NavSuppliers_Click(object sender, RoutedEventArgs e) { ShowSuppliers(); }

        private void NavCustomers_Click(object sender, RoutedEventArgs e) { ShowCustomers(); }

        public void ShowCustomers()
        {
            var view = new CustomersView();
            ContentHost.Content = view;
            view.Load();
            SetActive("customers");
            RefreshHeader();
        }

        public void ShowPurchaseOrder(List<PurchaseLine> lines, string supplierId)
        {
            var view = new PurchasesView();
            ContentHost.Content = view;
            SetActive("purchases");
            RefreshHeader();
            view.Prefill(lines, supplierId);
        }

        public void ShowSuppliers()
        {
            var view = new SupplierView();
            ContentHost.Content = view;
            view.Load();
            SetActive("suppliers");
            RefreshHeader();
        }

        public void ShowKitchen()
        {
            var view = new KitchenView();
            ContentHost.Content = view;
            view.Load();
            SetActive("kitchen");
            RefreshHeader();
        }

        public void ShowSections()
        {
            var view = new SectionsView();
            ContentHost.Content = view;
            view.Load();
            SetActive("sections");
            RefreshHeader();
        }

        public void ShowReturns()
        {
            var view = new ReturnsView();
            ContentHost.Content = view;
            view.Load();
            SetActive("pos");
            RefreshHeader();
        }

        public void ShowPos()
        {
            var view = new PosView();
            ContentHost.Content = view;
            view.Load();
            SetActive("pos");
            RefreshHeader();
        }

        private void NavDashboard_Click(object sender, RoutedEventArgs e)
        {
            ShowDashboard();
        }

        public void ShowDashboard()
        {
            var view = new DashboardView();
            ContentHost.Content = view;
            view.Load();
            SetActive("dashboard");
            RefreshHeader();
        }

        private void NavTables_Click(object sender, RoutedEventArgs e) { ShowTables(); }
        private void NavShift_Click(object sender, RoutedEventArgs e) { ShowShift(); }
        private void NavItems_Click(object sender, RoutedEventArgs e) { ShowItems(); }
        public void ShowReports()
        {
            SetActive(Permissions.Reports);
            ContentHost.Content = new ReportsView();
            RefreshHeader();
        }

        public void ShowShiftReport()
        {
            SetActive("shiftreport");
            var view = new ShiftReportView();
            ContentHost.Content = view;
            view.Refresh();
            RefreshHeader();
        }

        public void ShowTreasury()
        {
            SetActive(Permissions.Treasury);
            ContentHost.Content = new TreasuryView();
            RefreshHeader();
        }

        public void ShowExpenses()
        {
            SetActive(Permissions.Expenses);
            ContentHost.Content = new ExpensesView();
            RefreshHeader();
        }

        public void ShowStockLog()
        {
            SetActive("stocklog");
            var view = new StockLogView();
            ContentHost.Content = view;
            view.Refresh();
            RefreshHeader();
        }

        public void ShowSales()
        {
            SetActive("sales");
            var view = new SalesView();
            ContentHost.Content = view;
            view.Refresh();
            RefreshHeader();
        }

        public void ShowQuickCount()
        {
            SetActive("quickcount");
            var view = new QuickCountView();
            ContentHost.Content = view;
            view.Refresh();
            RefreshHeader();
        }

        public void ShowInventory()
        {
            SetActive(Permissions.Inventory);
            ContentHost.Content = new InventoryView();
            RefreshHeader();
        }

        public void ShowPurchases()
        {
            SetActive(Permissions.Purchases);
            ContentHost.Content = new PurchasesView();
            RefreshHeader();
        }

        private void NavInventory_Click(object sender, RoutedEventArgs e) { ShowInventory(); }
        private void NavSales_Click(object sender, RoutedEventArgs e) { ShowSales(); }
        private void NavQuickCount_Click(object sender, RoutedEventArgs e) { ShowQuickCount(); }
        private void NavStockLog_Click(object sender, RoutedEventArgs e) { ShowStockLog(); }
        private void NavPurchases_Click(object sender, RoutedEventArgs e) { ShowPurchases(); }
        private void NavReports_Click(object sender, RoutedEventArgs e) { ShowReports(); }
        private void NavShiftReport_Click(object sender, RoutedEventArgs e) { ShowShiftReport(); }
        private void NavTreasury_Click(object sender, RoutedEventArgs e) { ShowTreasury(); }
        private void NavExpenses_Click(object sender, RoutedEventArgs e) { ShowExpenses(); }
        private void NavLogs_Click(object sender, RoutedEventArgs e) { ShowLogs(); }
        private void NavSettings_Click(object sender, RoutedEventArgs e) { ShowSettings(); }
    }
}
