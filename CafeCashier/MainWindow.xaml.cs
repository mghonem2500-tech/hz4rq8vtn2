using System;
using System.Diagnostics;
using System.Windows;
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
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            CafeNameText.Text = SettingsRepo.CafeName;
            RefreshHeader();
            if (ShiftRepo.Active() == null) ShowShift();
            else ShowTables();
        }

        public void RefreshHeader()
        {
            CafeNameText.Text = SettingsRepo.CafeName;
            BusinessDateText.Text = "يوم العمل: " + BusinessDate.Label(DateTime.Now);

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

        public void ShowTables()
        {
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
            var view = new ShiftView();
            view.ShiftChanged += () => { RefreshHeader(); ShowTables(); };
            ContentHost.Content = view;
            RefreshHeader();
        }

        public void ShowItems()
        {
            ContentHost.Content = new ItemsView();
            RefreshHeader();
        }

        public void ShowSettings()
        {
            var view = new SettingsView();
            view.SettingsChanged += () => { RefreshHeader(); ShowSettings(); };
            ContentHost.Content = view;
            RefreshHeader();
        }

        private void NavTables_Click(object sender, RoutedEventArgs e) { ShowTables(); }
        private void NavShift_Click(object sender, RoutedEventArgs e) { ShowShift(); }
        private void NavItems_Click(object sender, RoutedEventArgs e) { ShowItems(); }
        public void ShowReports()
        {
            ContentHost.Content = new ReportsView();
            RefreshHeader();
        }

        public void ShowTreasury()
        {
            ContentHost.Content = new TreasuryView();
            RefreshHeader();
        }

        public void ShowExpenses()
        {
            ContentHost.Content = new ExpensesView();
            RefreshHeader();
        }

        public void ShowInventory()
        {
            ContentHost.Content = new InventoryView();
            RefreshHeader();
        }

        public void ShowPurchases()
        {
            ContentHost.Content = new PurchasesView();
            RefreshHeader();
        }

        private void NavInventory_Click(object sender, RoutedEventArgs e) { ShowInventory(); }
        private void NavPurchases_Click(object sender, RoutedEventArgs e) { ShowPurchases(); }
        private void NavReports_Click(object sender, RoutedEventArgs e) { ShowReports(); }
        private void NavTreasury_Click(object sender, RoutedEventArgs e) { ShowTreasury(); }
        private void NavExpenses_Click(object sender, RoutedEventArgs e) { ShowExpenses(); }
        private void NavSettings_Click(object sender, RoutedEventArgs e) { ShowSettings(); }
    }
}
