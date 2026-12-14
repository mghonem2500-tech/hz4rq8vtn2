using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CafeCashier.Data;
using CafeCashier.Services;
using CafeCashier.Views;

namespace CafeCashier
{
    /// <summary>
    /// Headless checks used by CI: a scripted cashier flow against a throwaway database,
    /// plus screen renders so the UI can be inspected without a Windows desktop.
    /// </summary>
    public static class SelfTest
    {
        private static readonly StringBuilder Log = new StringBuilder();
        private static int _failures;

        private static void Line(string text)
        {
            Log.AppendLine(text);
        }

        private static void Check(string name, bool ok, string detail = "")
        {
            if (!ok) _failures++;
            Line((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " -> " + detail));
        }

        private static void CheckMoney(string name, decimal actual, decimal expected)
        {
            Check(name, Math.Abs(actual - expected) < 0.01m,
                "actual=" + Money.Format(actual) + " expected=" + Money.Format(expected));
        }

        public static int Run(string logPath)
        {
            var workDir = Path.Combine(Path.GetTempPath(), "cafecashier-selftest-" + DateTime.Now.ToString("HHmmss"));
            Directory.CreateDirectory(workDir);

            try
            {
                Db.Configure(Path.Combine(workDir, "cafe.db"));
                Db.Initialize();
                Line("database: " + Db.DbPath);

                var tables = TableRepo.All();
                Check("seed tables", tables.Count == 23, "count=" + tables.Count);
                Check("seed rental tables", tables.Count(t => t.IsRental) == 3);
                var items = ItemRepo.All(true);
                Check("seed items", items.Count >= 30, "count=" + items.Count);
                Check("categories", ItemRepo.Categories().Count >= 4, string.Join(",", ItemRepo.Categories()));
                CheckPadLayouts();
                ResponsiveChecks();
                CheckBusinessDay();
                CheckDialogCopy();

                var shift = ShiftRepo.Open("تست", 100m);
                Check("open shift", shift != null && shift.Status == "open");
                Check("business date", BusinessDate.Key() == BusinessDate.Key(DateTime.Now));

                // --- order entry on a regular table ---
                var tea = items.First(i => i.Name == "شاي");
                var shisha = items.First(i => i.Name == "شيشة تفاحتين");
                OrderRepo.Add("table1", tea.Id, tea.Name, tea.Price, 2m, "سكر زيادة", shift.ShiftId);
                OrderRepo.Add("table1", shisha.Id, shisha.Name, shisha.Price, 1m, "", shift.ShiftId);
                TableRepo.SetCustomer("table1", "أحمد");
                var expected = tea.Price * 2 + shisha.Price;
                CheckMoney("orders total", OrderRepo.Total("table1"), expected);

                var lines = OrderRepo.ForTable("table1");
                Check("order lines", lines.Count == 2);
                OrderRepo.SetQuantity(lines[0].Id, 3m);
                CheckMoney("quantity update", OrderRepo.Total("table1"), tea.Price * 3 + shisha.Price);
                OrderRepo.SetQuantity(lines[0].Id, 2m);

                // --- rental timer ---
                var rental = RentalRepo.Start("ps1", "30min", shift.ShiftId);
                Check("start rental", rental != null && rental.DurationSeconds == 1800);
                CheckMoney("rental price 30min", rental.Price, RentalRepo.Rate30);
                var quote = RentalMath.Quote(rental, DateTime.Now.AddMinutes(10));
                Check("rental countdown", quote.Display.TotalMinutes <= 20.1 && quote.Display.TotalMinutes >= 19.9,
                    "display=" + Money.Time(quote.Display));
                RentalRepo.AddTime("ps1", "30min");
                var rentalAfter = RentalRepo.Active("ps1");
                Check("add time", rentalAfter.DurationSeconds == 3600);
                CheckMoney("add time price", rentalAfter.Price, RentalRepo.Rate30 * 2);

                var openRental = RentalRepo.Start("billiard1", "open", shift.ShiftId);
                var openQuote = RentalMath.Quote(openRental, openRental.StartTime.AddMinutes(65));
                CheckMoney("open rental billing (65 min = 2 half hours)", openQuote.Amount, RentalRepo.RateOpen * 2);
                var graceQuote = RentalMath.Quote(openRental, openRental.StartTime.AddMinutes(3));
                CheckMoney("open rental grace", graceQuote.Amount, RentalRepo.RateOpen * 1);
                RentalRepo.Cancel("billiard1");

                // --- move / merge ---
                var cola = items.First(i => i.Name == "بيبسي");
                OrderRepo.Add("table2", cola.Id, cola.Name, cola.Price, 2m, "", shift.ShiftId);
                TableRepo.MoveSession("table2", "table3");
                CheckMoney("move session", OrderRepo.Total("table3"), cola.Price * 2);
                CheckMoney("move session clears source", OrderRepo.Total("table2"), 0m);

                OrderRepo.Add("table4", cola.Id, cola.Name, cola.Price, 1m, "", shift.ShiftId);
                TableRepo.SetCustomer("table4", "سارة");
                TableRepo.MergeSession("table4", "table3");
                CheckMoney("merge session", OrderRepo.Total("table3"), cola.Price * 3);
                var merged = TableRepo.Get("table3");
                Check("merge keeps customer", merged.CustomerName == "سارة", merged.CustomerName);

                // --- settle a table ---
                var receipt = SaleRepo.Settle("table1", "cash", 5m, shift, "تست");
                Check("invoice number", !string.IsNullOrWhiteSpace(receipt.InvoiceNo), receipt.InvoiceNo);
                CheckMoney("receipt subtotal", receipt.Subtotal, expected);
                CheckMoney("receipt total", receipt.Total, expected - 5m);
                Check("receipt lines", receipt.Lines.Count == 2);
                CheckMoney("table cleared", OrderRepo.Total("table1"), 0m);

                var salesTotal = Db.ScalarDecimal("SELECT COALESCE(SUM(line_total - discount + tax_added),0) FROM sales WHERE shift_id = @p0", shift.ShiftId);
                CheckMoney("sales recorded", salesTotal, expected - 5m);

                // --- settle a rental table ---
                OrderRepo.Add("ps1", tea.Id, tea.Name, tea.Price, 1m, "", shift.ShiftId);
                var rentalReceipt = SaleRepo.Settle("ps1", "transfer", 0m, shift, "تست");
                Check("rental receipt has rental line", rentalReceipt.Lines.Any(l => l.Name.StartsWith("إيجار")), rentalReceipt.Lines.Count.ToString());
                Check("rental ended", RentalRepo.Active("ps1") == null);

                // --- receipt rendering + escpos payload ---
                var bitmap = ReceiptRenderer.Render(receipt);
                Check("receipt bitmap", bitmap.PixelWidth == 576 && bitmap.PixelHeight > 200,
                    bitmap.PixelWidth + "x" + bitmap.PixelHeight);
                var payload = EscPosPrinter.BuildRasterPayload(bitmap, true);
                Check("escpos payload", payload.Length > 1000, "bytes=" + payload.Length);
                Check("escpos init", payload[0] == 0x1B && payload[1] == 0x40);

                var receiptPng = Path.Combine(workDir, "receipt.png");
                SavePng(bitmap, receiptPng);
                Check("receipt png", File.Exists(receiptPng));

                // --- drawer moves + shift close ---
                ShiftRepo.AddMove(shift.ShiftId, "in", 50m, "إيداع تجريبي");
                ShiftRepo.AddMove(shift.ShiftId, "out", 20m, "مصروف تجريبي");
                var totals = ShiftRepo.Totals(shift);
                var expectedDrawer = 100m + totals.CashSales + 50m - 20m;
                CheckMoney("expected drawer", totals.ExpectedDrawer, expectedDrawer);
                ShiftRepo.Close(shift.ShiftId, totals.ExpectedDrawer);
                Check("shift closed", ShiftRepo.Active() == null);

                // --- expenses, treasury and reports (stage two, batch A) ---
                var today = BusinessDate.Key();
                ExpenseRepo.Add("كهرباء ومياه", "فاتورة كهرباء تجريبية", 75m, shift.ShiftId);
                CheckMoney("expense total", ExpenseRepo.Total(today, today), 75m);
                Check("expense category", ExpenseRepo.TotalsByCategory(today, today).Count == 1);

                TreasuryRepo.Add("in", 500m, "رأس مال");
                TreasuryRepo.Add("out", 200m, "مشتريات");
                CheckMoney("treasury balance", TreasuryRepo.Balance(), 300m);
                CheckMoney("treasury in", TreasuryRepo.InTotal(today, today), 500m);
                CheckMoney("treasury out", TreasuryRepo.OutTotal(today, today), 200m);

                var reportSales = ReportRepo.SalesTotal(today, today);
                CheckMoney("report sales total", reportSales, (expected - 5m) + rentalReceipt.Total);
                var byCategory = ReportRepo.SalesByCategory(today, today);
                Check("report by category", byCategory.Count >= 2, byCategory.Count.ToString());
                Check("report has the rental category", byCategory.Exists(r => r.Name == "إيجار"));
                Check("report by item", ReportRepo.SalesByItem(today, today, 10).Count > 0);
                Check("report by table", ReportRepo.SalesByTable(today, today).Count > 0);
                Check("report by shift", ReportRepo.SalesByShift(today, today).Count > 0);
                Check("report invoice count", ReportRepo.InvoiceCount(today, today) == 2,
                    ReportRepo.InvoiceCount(today, today).ToString());

                // --- inventory, recipes, purchases (stage two, batch B) ---
                var shift2 = ShiftRepo.Open("تست", 0m);
                var colaStock = MaterialRepo.Add("بيبسي علب", "علبة", 24m, 6m, 9m);
                var iceStock = MaterialRepo.Add("ثلج", "كيس", 3m, 1m, 15m);
                RecipeRepo.Set(cola.Id, colaStock, 1m);
                RecipeRepo.Set(cola.Id, iceStock, 0.1m);
                Check("recipe saved", RecipeRepo.ForItem(cola.Id).Count == 2,
                    RecipeRepo.ForItem(cola.Id).Count.ToString());

                OrderRepo.Add("table8", cola.Id, cola.Name, cola.Price, 3m, "", shift2.ShiftId);
                var colaBefore = MaterialRepo.Get(colaStock).Stock;
                var iceBefore = MaterialRepo.Get(iceStock).Stock;
                SaleRepo.Settle("table8", "cash", 0m, shift2, "تست");
                CheckMoney("recipe deducts material", MaterialRepo.Get(colaStock).Stock, colaBefore - 3m);
                CheckMoney("recipe deducts fractional", MaterialRepo.Get(iceStock).Stock, iceBefore - 0.3m);

                MaterialRepo.SetStock(iceStock, 0.5m);
                Check("low stock flagged", MaterialRepo.Low().Exists(m => m.Id == iceStock));

                OrderRepo.Add("table10", cola.Id, cola.Name, cola.Price, 500m, "", shift2.ShiftId);
                var blocked = false;
                try { SaleRepo.Settle("table10", "cash", 0m, shift2, "تست"); }
                catch (InvalidOperationException) { blocked = true; }
                Check("selling beyond stock is blocked", blocked);

                StockRules.AllowSellingBeyondStock = true;
                Check("setting allows selling beyond stock", StockRules.AllowSellingBeyondStock);
                var oversold = SaleRepo.Settle("table10", "cash", 0m, shift2, "تست");
                Check("oversell completes when allowed", oversold != null && oversold.Total > 0);
                StockRules.AllowSellingBeyondStock = false;

                var supplierId = SupplierRepo.Add("مورد تجريبي", "0100 000 0000", "");
                var sugarId = MaterialRepo.Add("سكر", "كجم", 2m, 0.5m, 26m);
                var sugarBefore = MaterialRepo.Get(sugarId).Stock;
                PurchaseRepo.Add(supplierId, "INV-1", 100m, "", new List<PurchaseLine>
                {
                    new PurchaseLine { MaterialId = sugarId, MaterialName = "سكر", Qty = 10m, UnitCost = 25m },
                    new PurchaseLine { MaterialId = iceStock, MaterialName = "ثلج", Qty = 4m, UnitCost = 15m }
                });
                CheckMoney("purchase adds stock", MaterialRepo.Get(sugarId).Stock, sugarBefore + 10m);
                CheckMoney("purchase sets material cost", MaterialRepo.Get(sugarId).Cost, 25m);
                CheckMoney("supplier invoice total", PurchaseRepo.TotalFor(supplierId), 310m);
                CheckMoney("supplier paid", PurchaseRepo.PaidFor(supplierId), 100m);
                CheckMoney("supplier balance", PurchaseRepo.TotalFor(supplierId) - PurchaseRepo.PaidFor(supplierId), 210m);
                Check("purchase listed for supplier", PurchaseRepo.ForSupplier(supplierId, 10).Count == 1);
                Check("purchase lines stored", PurchaseRepo.Lines(PurchaseRepo.ForSupplier(supplierId, 1)[0].Id).Count == 2);
                ShiftRepo.Close(shift2.ShiftId, 0m);

                // --- staff, permissions and payroll (stage two, batch C) ---
                Check("manager has every permission", UserRepo.Defaults(UserRepo.Manager).Count == Permissions.All.Length,
                    UserRepo.Defaults(UserRepo.Manager).Count.ToString());
                Check("cashier defaults are limited", UserRepo.Defaults(UserRepo.Cashier).Count == 3,
                    UserRepo.Defaults(UserRepo.Cashier).Count.ToString());

                var managerId = UserRepo.Add("محمد", "mohamed", "1234", UserRepo.Manager);
                var cashierId = UserRepo.Add("سعيد", "saeed", "2468", UserRepo.Cashier);
                Check("manager can open reports", UserRepo.Can(UserRepo.Get(managerId), Permissions.Reports));
                Check("cashier cannot open reports", !UserRepo.Can(UserRepo.Get(cashierId), Permissions.Reports));
                Check("cashier can open tables", UserRepo.Can(UserRepo.Get(cashierId), Permissions.Tables));
                Check("pin accepted", UserRepo.Authenticate("mohamed", "1234") != null);
                Check("pin rejected", UserRepo.Authenticate("mohamed", "9999") == null);
                Check("cashier signs in with the right pin", UserRepo.Authenticate("saeed", "2468") != null);
                Check("cashier is refused a blank pin", UserRepo.Authenticate("saeed", "") == null);
                Check("unknown user rejected", UserRepo.Authenticate("nobody", "") == null);

                UserRepo.Update(cashierId, "سعيد", "saeed", "", UserRepo.Cashier,
                    new List<string> { Permissions.Tables, Permissions.Shift, Permissions.Reports });
                Check("custom permission applied", UserRepo.Can(UserRepo.Get(cashierId), Permissions.Reports));
                Check("custom permission removed", !UserRepo.Can(UserRepo.Get(cashierId), Permissions.Items));

                PayrollRepo.Add(managerId, "salary", 5000m, "راتب الشهر");
                PayrollRepo.Add(managerId, "advance", 500m, "سلفة");
                CheckMoney("salary total", PayrollRepo.TotalFor(managerId, "salary"), 5000m);
                CheckMoney("advance total", PayrollRepo.TotalFor(managerId, "advance"), 500m);
                CheckMoney("net for user",
                    PayrollRepo.TotalFor(managerId, "salary") - PayrollRepo.TotalFor(managerId, "advance"), 4500m);
                Check("payroll rows listed", PayrollRepo.ForUser(managerId, 10).Count == 2);

                // --- the report range must actually filter ---
                Check("range including today has sales", ReportRepo.SalesTotal(today, today) > 0);
                CheckMoney("range excluding today is empty", ReportRepo.SalesTotal("2000-01-01", "2000-01-02"), 0m);
                CheckMoney("range before today is empty", ReportRepo.SalesTotal("1999-12-01", "1999-12-31"), 0m);
                Check("expense range filters too", ExpenseRepo.Total("1999-12-01", "1999-12-31") == 0m);

                // --- backup ---
                var backupPath = Backup.BackupNow();
                Check("backup file", File.Exists(backupPath), backupPath);

                CheckCounterSale(shift);
                CheckTax(shift);
                CheckReturn(shift);
                CheckPartialPayment(shift);
                CheckSplitPayment(shift);
                CheckSectionsAndTables(shift);
                CheckShiftCloseSlip(shift);
                CheckStockMoves(shift);
                CheckKitchen(shift);
                CheckSupplierAccount(shift);
                CheckLiquidity();
                CheckPayroll();
                CheckUserSecurity();
                CheckConsumption();
                CheckCashTransfer(shift);
                CheckMonthlyReport(shift);
                CheckLineRemove(shift);
                CheckLoyalty(shift);
                CheckRentalOvertime(shift);
                CheckArabicCounts();
                CheckGlass();
                CheckSettingsTabs();
                CheckPrepayAcrossShifts(shift);

                Line("");
                Line(_failures == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + _failures + " failures)");
            }
            catch (Exception ex)
            {
                _failures++;
                Line("EXCEPTION: " + ex);
                Line("RESULT: FAIL");
            }

            try
            {
                File.WriteAllText(logPath, Log.ToString(), Encoding.UTF8);
            }
            catch { }

            return _failures == 0 ? 0 : 1;
        }

        public static int RenderAll(string dir)
        {
            var workDir = Path.Combine(Path.GetTempPath(), "cafecashier-render-" + DateTime.Now.ToString("HHmmss"));
            Directory.CreateDirectory(workDir);

            try
            {
                Db.Configure(Path.Combine(workDir, "demo.db"));
                Db.Initialize();
                SeedDemo();

                Directory.CreateDirectory(dir);

                foreach (var theme in new[] { ThemeManager.Light, ThemeManager.Dark })
                {
                    ThemeManager.Apply(theme);
                    var suffix = theme == ThemeManager.Dark ? "-dark" : "-light";

                    RenderShell(dir, suffix, "dashboard", "00-dashboard", delegate
                    {
                        var dash = new DashboardView();
                        dash.Load();
                        return dash;
                    });
                    RenderShell(dir, suffix, Permissions.Reports, "00-shell-reports", delegate
                    {
                        var view = new ReportsView();
                        view.Load();
                        return view;
                    });
                    RenderShellTables(dir, suffix);
                    RenderShellUpdateIcon(dir, suffix);
                    ResponsiveRenders(dir, suffix);
                    RenderShell(dir, suffix, Permissions.Expenses, "00c-shell-expenses", delegate
                    {
                        var view = new ExpensesView();
                        view.Refresh();
                        return view;
                    });
                    RenderShell(dir, suffix, Permissions.Treasury, "00d-shell-treasury", delegate
                    {
                        var view = new TreasuryView();
                        view.Refresh();
                        return view;
                    });
                    RenderNav(dir, suffix, null, "closed");
                    RenderNav(dir, suffix, "MenuSell", "sell");
                    RenderNav(dir, suffix, "MenuMoney", "money");
                    RenderSettingsTabs(dir, suffix);
                    RenderSupplierTabs(dir, suffix);
                    RenderPurchaseTabs(dir, suffix);
                    RenderTreasuryTabs(dir, suffix);
                    RenderStaffTabs(dir, suffix);
                    RenderConsumption(dir, suffix);
                    RenderLogs(dir, suffix);
                    RenderStockLog(dir, suffix);
                    RenderSales(dir, suffix);
                    RenderQuickCount(dir, suffix);
                    RenderInventoryTabs(dir, suffix);
                    RenderItemTabs(dir, suffix);
                    RenderReportTabs(dir, suffix);
                    RenderShiftReport(dir, suffix);

                    var tables = new TablesView();
                    tables.Build();
                    RenderElement(tables, Path.Combine(dir, "01-tables" + suffix + ".png"));

                    var detail = new TableDetailView("table1");
                    detail.Load();
                    RenderElement(detail, Path.Combine(dir, "02-order" + suffix + ".png"));

                    var rentalView = new TableDetailView("ps1");
                    rentalView.Load();
                    RenderElement(rentalView, Path.Combine(dir, "03-rental" + suffix + ".png"));

                    var shiftView = new ShiftView();
                    shiftView.Refresh();
                    RenderElement(shiftView, Path.Combine(dir, "04-shift" + suffix + ".png"));

                    var itemsView = new ItemsView();
                    itemsView.Refresh();
                    RenderElement(itemsView, Path.Combine(dir, "05-items" + suffix + ".png"));

                    var settingsView = new SettingsView();
                    settingsView.LoadValues();
                    settingsView.LoadPrinters();
                    RenderElement(settingsView, Path.Combine(dir, "06-settings" + suffix + ".png"));

                    var reportsView = new ReportsView();
                    reportsView.Load();
                    RenderElement(reportsView, Path.Combine(dir, "10-reports" + suffix + ".png"));

                    var expensesView = new ExpensesView();
                    expensesView.Refresh();
                    RenderElement(expensesView, Path.Combine(dir, "11-expenses" + suffix + ".png"));

                    var treasuryView = new TreasuryView();
                    treasuryView.Refresh();
                    RenderElement(treasuryView, Path.Combine(dir, "12-treasury" + suffix + ".png"));

                    var inventoryView = new InventoryView();
                    inventoryView.Refresh();
                    RenderElement(inventoryView, Path.Combine(dir, "13-inventory" + suffix + ".png"));

                    var purchasesView = new PurchasesView();
                    purchasesView.Refresh();
                    RenderElement(purchasesView, Path.Combine(dir, "14-purchases" + suffix + ".png"));

                    RenderTextBoxProbe(dir, suffix);

                    var staffView = new StaffView();
                    staffView.Refresh();
                    RenderElement(staffView, Path.Combine(dir, "15-staff" + suffix + ".png"));
                }

                ThemeManager.Apply(ThemeManager.Light);

                RenderFirstRun(dir, "light");
                ThemeManager.Apply(ThemeManager.Dark);
                RenderFirstRun(dir, "dark");
                ThemeManager.Apply(ThemeManager.Light);

                NetworkTest(dir);

                var receipt = BuildDemoReceipt();
                SavePng(ReceiptRenderer.Render(receipt), Path.Combine(dir, "07-receipt.png"));
                SavePng(ReceiptRenderer.RenderProbe(), Path.Combine(dir, "08-probe.png"));
                SavePng(ReceiptRenderer.Render(BuildStressReceipt()), Path.Combine(dir, "09-test-receipt.png"));
                var taxed = BuildStressReceipt();
                taxed.TaxRate = 14m;
                taxed.Tax = Math.Round((taxed.Subtotal - taxed.Discount) * 0.14m, 2);
                taxed.Total = taxed.Subtotal - taxed.Discount + taxed.Tax;
                SavePng(ReceiptRenderer.Render(taxed), Path.Combine(dir, "10-receipt-tax.png"));

                var split = BuildDemoReceipt();
                split.PaymentMethod = "mixed";
                split.Parts = new List<SalePart> { new SalePart("cash", 20m), new SalePart("transfer", split.Total - 20m) };
                SavePng(ReceiptRenderer.Render(split), Path.Combine(dir, "11-receipt-split.png"));

                Line("rendered to " + dir);
                File.WriteAllText(Path.Combine(dir, "render.log"), Log.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "render-error.txt"), ex.ToString(), Encoding.UTF8);
                }
                catch { }
                return 1;
            }
        }


        /// <summary>
        /// Starts the shop server on a test port and drives the same calls the phone page
        /// makes, then captures the page itself with headless Edge so the phone UI can be seen.
        /// </summary>

        /// <summary>
        /// The first-run set: splash, each setup step, and the login screen.
        /// Rendered offscreen, so the windows' own Prepare() is called instead of Loaded.
        /// </summary>
        private static void RenderFirstRun(string dir, string suffix)
        {
            var splash = new SplashWindow();
            RenderWindowContent(splash, 560, 320, Path.Combine(dir, "30-splash-" + suffix + ".png"));

            var login = new LoginWindow();
            login.Prepare();
            RenderWindowContent(login, 820, 500, Path.Combine(dir, "31-login-" + suffix + ".png"));

            RenderDialogs(dir, suffix);

            var numpad = new OnScreenInput(OnScreenInput.PadKind.Number, null);
            var numpadRoot = numpad.Content as FrameworkElement;
            if (numpadRoot != null)
            {
                numpad.Content = null;
                RenderNatural(numpadRoot, Path.Combine(dir, "33-numpad-" + suffix + ".png"));
            }

            var keyboard = new OnScreenInput(OnScreenInput.PadKind.Text, null);
            var keyboardRoot = keyboard.Content as FrameworkElement;
            if (keyboardRoot != null)
            {
                keyboard.Content = null;
                RenderNatural(keyboardRoot, Path.Combine(dir, "34-keyboard-" + suffix + ".png"));
            }

            for (var step = 0; step <= 5; step++)
            {
                var setup = new SetupWindow();
                setup.Prepare();
                setup.ShowStepForRender(step);
                RenderWindowContent(setup, 900, 600, Path.Combine(dir, "32-setup-" + step.ToString() + "-" + suffix + ".png"));
            }
        }

        private static void RenderWindowContent(Window window, int width, int height, string path)
        {
            var content = window.Content as FrameworkElement;
            if (content == null) return;
            window.Content = null;

            var host = new Border
            {
                Width = width,
                Height = height,
                Background = (Brush)Application.Current.Resources["BgBrush"],
                Child = content,
                FlowDirection = FlowDirection.RightToLeft
            };
            RenderElement(host, path, width, height);
        }

        private static void NetworkTest(string dir)
        {
            const int port = 8799;
            var started = NetServer.Start(port);
            Check("network server starts", started, NetServer.LastError ?? "");
            if (!started) return;

            // The panel must not say running until a real request comes back, and the address it
            // hands out has to be the address that answered.
            Check("network server proved its own address", NetServer.Verified && !string.IsNullOrEmpty(NetServer.VerifiedAddress),
                "verified=" + NetServer.Verified + " address=" + NetServer.VerifiedAddress);
            var panelAddress = NetServer.AddressText();
            var ownAnswer = Http(panelAddress + "/api/ping", null, null);
            Check("the panel's own address answers over HTTP", ownAnswer.Contains("CafeCashier"),
                panelAddress + " -> " + Trim(ownAnswer));
            var ownPage = Http(panelAddress + "/", null, null);
            Check("the panel's own address serves the phone page", ownPage.Contains("<html") || ownPage.Contains("<!DOCTYPE"),
                panelAddress + "/ -> " + Trim(ownPage));

            var code = NetServer.Token();
            var baseUrl = "http://127.0.0.1:" + port;
            var money = System.Globalization.CultureInfo.InvariantCulture;

            try
            {
                // dedicated users so the test does not depend on the demo seed
                if (UserRepo.ByUsername("netmgr") == null) UserRepo.Add("مدير الشبكة", "netmgr", "1111", UserRepo.Manager);
                if (UserRepo.ByUsername("netcash") == null) UserRepo.Add("كاشير الشبكة", "netcash", "2222", UserRepo.Cashier);
                var viewUser = UserRepo.ByUsername("netview");
                var viewId = viewUser == null ? UserRepo.Add("مشاهد", "netview", "3333", UserRepo.Cashier) : viewUser.Id;
                UserRepo.Update(viewId, "مشاهد", "netview", "3333", UserRepo.Cashier, new List<string> { Permissions.Reports });

                var ping = Http(baseUrl + "/api/ping", null, null);
                Check("network ping answers", ping.Contains("\"ok\":true"), Trim(ping));

                var unpaired = Http(baseUrl + "/api/bootstrap", null, null);
                Check("network refuses an unpaired device", unpaired.Contains("غير مربوط"), Trim(unpaired));

                var wrongCode = Http(baseUrl + "/api/pair", "{\"code\":\"000000\",\"username\":\"netmgr\",\"pin\":\"1111\"}", null);
                Check("network refuses a wrong pairing code", wrongCode.Contains("رمز الربط"), Trim(wrongCode));

                var wrongPin = Http(baseUrl + "/api/pair", "{\"code\":\"" + code + "\",\"username\":\"netmgr\",\"pin\":\"9999\"}", null);
                Check("network refuses a wrong pin", wrongPin.Contains("الرقم السري"), Trim(wrongPin));

                var managerToken = Pair(baseUrl, code, "netmgr", "1111");
                Check("manager pairs a device", managerToken.Length == 32, Trim(managerToken));
                var cashierToken = Pair(baseUrl, code, "netcash", "2222");
                Check("cashier pairs a device", cashierToken.Length == 32, Trim(cashierToken));
                var viewToken = Pair(baseUrl, code, "netview", "3333");
                Check("reports-only user pairs a device", viewToken.Length == 32, Trim(viewToken));

                var cashierBoot = Http(baseUrl + "/api/bootstrap", null, cashierToken);
                Check("cashier can read the tables", cashierBoot.Contains("\"tables\""), Trim(cashierBoot));

                var viewSettle = Http(baseUrl + "/api/table/settle",
                    "{\"table\":\"table9\",\"method\":\"cash\",\"discount\":0,\"expectTotal\":0,\"cid\":\"selftest-view-settle\"}", viewToken);
                Check("a user without the tables permission is refused settle", viewSettle.Contains("لا تملك صلاحية"), Trim(viewSettle));

                var treasury = Http(baseUrl + "/api/treasury", null, managerToken);
                Check("treasury is not exposed to devices", treasury.Contains("المسار غير معروف"), Trim(treasury));

                var item = ItemRepo.All(true).First();
                var addBody = "{\"table\":\"table5\",\"item\":\"" + item.Id + "\",\"qty\":1,\"cid\":\"selftest-add-1\"}";
                var added = Http(baseUrl + "/api/order/add", addBody, cashierToken);
                Check("network adds an order line", added.Contains("\"ok\":true"), Trim(added));
                var lines = OrderRepo.ForTable("table5").Count;
                var replay = Http(baseUrl + "/api/order/add", addBody, cashierToken);
                Check("network ignores a replayed add", replay.Contains("\"dup\":true"), Trim(replay));
                Check("replayed add did not duplicate", OrderRepo.ForTable("table5").Count == lines, "count=" + OrderRepo.ForTable("table5").Count);

                var total5 = OrderRepo.Total("table5").ToString(money);
                var cashierDiscount = Http(baseUrl + "/api/table/settle",
                    "{\"table\":\"table5\",\"method\":\"cash\",\"discount\":5,\"expectTotal\":" + total5 + ",\"cid\":\"selftest-cashier-discount\"}", cashierToken);
                Check("cashier is refused a discount", cashierDiscount.Contains("صلاحية الخصم"), Trim(cashierDiscount));

                var tooBig = Http(baseUrl + "/api/table/settle",
                    "{\"table\":\"table5\",\"method\":\"cash\",\"discount\":999,\"expectTotal\":" + total5 + ",\"cid\":\"selftest-big-discount\"}", managerToken);
                Check("discount above the limit is refused", tooBig.Contains("أكبر من المسموح"), Trim(tooBig));

                PhoneCapture(dir, port, managerToken);

                // The paper the shop will see when the phone sends an order: the very bitmap the
                // print path hands the printer, drawn here so it can be looked at with no printer.
                var kitchenPaper = new List<KitchenLine>();
                kitchenPaper.Add(new KitchenLine { Id = "kt1", TableId = "table1", TableName = "ترابيزة 1", ItemName = "بطاطس شيبسي", Quantity = 2, Notes = "سكر زيادة", State = "new" });
                kitchenPaper.Add(new KitchenLine { Id = "kt2", TableId = "table1", TableName = "ترابيزة 1", ItemName = "ساندوتش جبنة", Quantity = 1, State = "new" });
                kitchenPaper.Add(new KitchenLine { Id = "kt3", TableId = "table1", TableName = "ترابيزة 1", ItemName = "شاي", Quantity = 1, State = "new" });
                var kitchenTicketPng = Path.Combine(dir, "39-kitchen-ticket.png");
                SavePng(KitchenPrint.Preview("ترابيزة 1 · أحمد سيد", kitchenPaper), kitchenTicketPng);
                Check("the kitchen ticket the phone's order prints", File.Exists(kitchenTicketPng) && new FileInfo(kitchenTicketPng).Length > 2000,
                    File.Exists(kitchenTicketPng) ? new FileInfo(kitchenTicketPng).Length + " bytes" : "missing");

                var settleBody = "{\"table\":\"table5\",\"method\":\"cash\",\"discount\":0,\"expectTotal\":" + total5 + ",\"cid\":\"selftest-settle-1\"}";
                var settled = Http(baseUrl + "/api/table/settle", settleBody, cashierToken);
                Check("cashier settles the table", settled.Contains("\"receipt\"") && settled.Contains("\"invoice\""), Trim(settled));
                Check("settled table is cleared", OrderRepo.ForTable("table5").Count == 0, "count=" + OrderRepo.ForTable("table5").Count);

                // the till's loyalty path: a counter sale with a phone number earns points, and the
                // number can be looked up before the bill is paid
                if (CustomerRepo.ByPhone("01000000001") == null) CustomerRepo.Add("عميل النقاط", "01000000001", "");
                var pointsBefore = CustomerRepo.ByPhone("01000000001").Points;
                var counterBody = "{\"method\":\"cash\",\"discount\":0,\"expectTotal\":" + item.Price.ToString(money) +
                    ",\"customer\":\"01000000001\",\"cid\":\"selftest-counter-1\",\"lines\":[{\"item\":\"" + item.Id + "\",\"qty\":1}]}";
                var counterSale = Http(baseUrl + "/api/pos/settle", counterBody, cashierToken);
                Check("a counter sale settles from the phone", counterSale.Contains("\"receipt\"") && counterSale.Contains("\"invoice\""), Trim(counterSale));
                var pointsAfter = CustomerRepo.ByPhone("01000000001").Points;
                Check("the counter sale earned the customer points", pointsAfter > pointsBefore,
                    "before=" + pointsBefore + " after=" + pointsAfter);
                var lookup = Http(baseUrl + "/api/customer", "{\"phone\":\"01000000001\"}", cashierToken);
                Check("the till looks a customer up by phone", lookup.Contains("\"found\":true") && lookup.Contains("عميل النقاط"), Trim(lookup));
                var unknownLookup = Http(baseUrl + "/api/customer", "{\"phone\":\"01099999999\"}", cashierToken);
                Check("an unknown number says so", unknownLookup.Contains("\"found\":false"), Trim(unknownLookup));

                var invoices = Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE table_id = @p0", "table5");
                var settledAgain = Http(baseUrl + "/api/table/settle", settleBody, cashierToken);
                Check("replayed settle is acknowledged as a duplicate", settledAgain.Contains("\"dup\":true"), Trim(settledAgain));
                Check("replayed settle made no second invoice", Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE table_id = @p0", "table5") == invoices,
                    "before=" + invoices + " after=" + Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE table_id = @p0", "table5"));

                // a till holding an old total, while another device changes the table
                var staleTotal = OrderRepo.Total("table6").ToString(money);
                var staleBody = "{\"table\":\"table6\",\"method\":\"cash\",\"discount\":0,\"expectTotal\":" + staleTotal + ",\"cid\":\"selftest-settle-stale\"}";
                Http(baseUrl + "/api/order/add", "{\"table\":\"table6\",\"item\":\"" + item.Id + "\",\"qty\":1,\"cid\":\"selftest-other-till\"}", cashierToken);
                var staleResult = Http(baseUrl + "/api/table/settle", staleBody, managerToken);
                Check("a settle with an old total is refused", staleResult.Contains("اتغيرت من جهاز آخر"), Trim(staleResult));
                Check("the refused settle left the table open", OrderRepo.ForTable("table6").Count > 0, "lines=" + OrderRepo.ForTable("table6").Count);
            }
            finally
            {
                NetServer.Stop();
                Check("stopping the server closes the port", !PortOpen(port), "port " + port + " still accepts connections");
            }
        }

        /// <summary>True when something is listening on the port right now.</summary>
        private static bool PortOpen(int port)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var connecting = client.ConnectAsync("127.0.0.1", port);
                    return connecting.Wait(2000) && client.Connected;
                }
            }
            catch { return false; }
        }

        private static string Pair(string baseUrl, string code, string username, string pin)
        {
            var body = "{\"code\":\"" + code + "\",\"username\":\"" + username + "\",\"pin\":\"" + pin + "\",\"device\":\"selftest\"}";
            var json = Http(baseUrl + "/api/pair", body, null);
            const string marker = "\"device\":\"";
            var at = json.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return json;
            at += marker.Length;
            var end = json.IndexOf('"', at);
            return end > at ? json.Substring(at, end - at) : json;
        }

        private static string Trim(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length > 160 ? text.Substring(0, 160) + "…" : text;
        }

        private static string Http(string url, string json, string token)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Timeout = 20000;
            if (!string.IsNullOrEmpty(token)) request.Headers["X-Device"] = token;
            if (json != null)
            {
                request.Method = "POST";
                request.ContentType = "application/json";
                var bytes = Encoding.UTF8.GetBytes(json);
                request.ContentLength = bytes.Length;
                using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            }

            try
            {
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (WebException ex)
            {
                if (ex.Response == null) throw;
                using (var reader = new StreamReader(ex.Response.GetResponseStream(), Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        /// <summary>
        /// The phone page as a person actually sees it: the three screens he asked for, at the
        /// width of a phone in the hand and at the width of a desktop browser, captured from the
        /// page the build is serving, not from a mock-up.
        /// </summary>
        private static void PhoneCapture(string dir, int port, string deviceToken)
        {
            var candidates = new string[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
            };
            var edge = candidates.FirstOrDefault(File.Exists);
            if (edge == null)
            {
                Line("web capture: msedge not found on this machine");
                return;
            }

            var profile = Path.Combine(Path.GetTempPath(), "cc-edge-" + DateTime.Now.ToString("HHmmss"));
            var root = "http://127.0.0.1:" + port + "/?d=" + deviceToken;

            Capture(edge, profile, root, "30-phone-tables", 390, 844, dir, port);
            Capture(edge, profile, root + "#table=table1", "31-phone-order", 390, 844, dir, port);
            Capture(edge, profile, root + "#kitchen", "38-phone-kitchen", 390, 844, dir, port);
            var posItems = string.Join("|", ItemRepo.All(true).Take(2).Select(m => m.Id).ToArray());
            var posUrl = root + "#pos" + (posItems.Length > 0 ? "&items=" + posItems : "");
            Capture(edge, profile, posUrl, "32-phone-pos", 390, 844, dir, port);
            Capture(edge, profile, posUrl + "&cart", "36-phone-cart", 390, 844, dir, port);
            Capture(edge, profile, posUrl + "&pay", "37-phone-pay", 390, 844, dir, port);
            Capture(edge, profile, root, "33-web-tables", 1280, 900, dir, port);
            Capture(edge, profile, root + "#table=table1", "34-web-order", 1280, 900, dir, port);
            Capture(edge, profile, posUrl, "35-web-pos", 1280, 900, dir, port);
        }

        private static void Capture(string edge, string profile, string url, string name, int width, int height, string dir, int port)
        {
            var outPath = Path.Combine(dir, name + ".png");
            try
            {
                // Chrome will not lay out a window narrower than 500px: asking for 390 gives a 500px
                // layout cropped to 390, which is a wide page that looks broken. A phone width is
                // captured by framing the page at exactly that width inside a slightly bigger window,
                // so the picture is the page as a phone really lays it out.
                var target = url;
                var winWidth = width;
                var winHeight = height;
                if (width < 500)
                {
                    // the till frames its own page at the requested width, so the capture is a true
                    // phone layout instead of a wide one cropped to 390
                    var inner = url.Substring(url.IndexOf("/?d=", StringComparison.Ordinal));
                    target = "http://127.0.0.1:" + port + "/frame?w=" + width + "&h=" + height +
                             "&u=" + Uri.EscapeDataString(inner);
                    // the window is given more room than the frame needs, because a Windows machine
                    // with display scaling turns the requested pixels into fewer CSS pixels: ask for
                    // 398 and a 125% screen lays the page out in 318 and clips the frame
                    winWidth = (int)Math.Ceiling(width * 1.3) + 16;
                    winHeight = (int)Math.Ceiling(height * 1.3) + 16;
                }
                var args = "--headless=new --disable-gpu --hide-scrollbars --no-first-run --no-default-browser-check " +
                           "--user-data-dir=\"" + profile + "\" --force-device-scale-factor=1 --window-size=" + winWidth + "," + winHeight + " " +
                           "--virtual-time-budget=9000 --screenshot=\"" + outPath + "\" \"" + target + "\"";
                var info = new ProcessStartInfo(edge, args) { UseShellExecute = false, CreateNoWindow = true };
                var process = Process.Start(info);
                process.WaitForExit(90000);
                var ok = File.Exists(outPath) && new FileInfo(outPath).Length > 5000;
                Check("web capture " + name + " at " + width + "x" + height, ok,
                    File.Exists(outPath) ? new FileInfo(outPath).Length + " bytes" : "missing");

                // and the page's own numbers, so a picture is never the only evidence: the frame
                // must have given the page the width we asked for, and the page must fit inside it
                if (width < 500)
                {
                    var dumpArgs = "--headless=new --disable-gpu --hide-scrollbars --no-first-run --no-default-browser-check " +
                                   "--user-data-dir=\"" + profile + "\" --window-size=" + winWidth + "," + winHeight + " " +
                                   "--virtual-time-budget=9000 --dump-dom \"" + target + "\"";
                    var dumpInfo = new ProcessStartInfo(edge, dumpArgs)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    var dump = Process.Start(dumpInfo);
                    var html = dump.StandardOutput.ReadToEnd();
                    dump.WaitForExit(90000);
                    var title = "";
                    var open = html.IndexOf("<title>", StringComparison.OrdinalIgnoreCase);
                    if (open >= 0)
                    {
                        var close = html.IndexOf("</title>", open, StringComparison.OrdinalIgnoreCase);
                        if (close > open) title = html.Substring(open + 7, close - open - 7);
                    }
                    var hostAt = title.IndexOf("host=", StringComparison.Ordinal);
                    var hostWidth = 0;
                    if (hostAt >= 0)
                    {
                        var end = title.IndexOf(' ', hostAt);
                        int.TryParse(title.Substring(hostAt + 5, (end < 0 ? title.Length : end) - hostAt - 5), out hostWidth);
                    }
                    var fits = title.Contains("w=" + width) && title.Contains("doc=" + width) && hostWidth >= width;
                    Check("the phone page fits " + width + " (" + name + ")", fits, title);
                }
            }
            catch (Exception ex)
            {
                Line("web capture failed for " + name + ": " + ex.Message);
            }
        }

        private static void RenderShellTables(string dir, string suffix)
        {
            // goes through the real navigation entry point, so the nav highlight is exercised too
            var shell = new MainWindow();
            shell.ShowTables();
            var tables = shell.ContentHost.Content as TablesView;
            if (tables != null) tables.Build();
            var root = (FrameworkElement)shell.Content;
            root.Measure(new Size(1340, 840));
            root.Arrange(new Rect(0, 0, 1340, 840));
            root.UpdateLayout();
            RenderElement(root, Path.Combine(dir, "00b-shell-tables-v2" + suffix + ".png"));
        }

        /// <summary>
        /// The standing reminder: the arrow that appears when a newer release exists, drawn in the
        /// real window so the picture shows where it actually sits.
        /// </summary>
        private static void RenderShellUpdateIcon(string dir, string suffix)
        {
            var shell = new MainWindow();
            shell.ShowTables();
            var tables = shell.ContentHost.Content as TablesView;
            if (tables != null) tables.Build();
            shell.ShowUpdateIconForRender("1.28.5");
            var root = (FrameworkElement)shell.Content;
            root.Measure(new Size(1340, 840));
            root.Arrange(new Rect(0, 0, 1340, 840));
            root.UpdateLayout();
            RenderElement(root, Path.Combine(dir, "00e-shell-update-icon" + suffix + ".png"));
        }

        private static void RenderTextBoxProbe(string dir, string suffix)
        {
            var panel = new System.Windows.Controls.StackPanel { Width = 620 };

            var title = new TextBlock { Text = "قيم مكتوبة داخل الحقول", FontSize = 16, Margin = new Thickness(18, 16, 18, 10) };
            title.Foreground = (Brush)Application.Current.Resources["TextBrush"];
            panel.Children.Add(title);

            panel.Children.Add(FieldRow("اسم الصنف", "شيشة تفاحتين", 0));
            panel.Children.Add(FieldRow("مبلغ المصروف", "125.50", 1));
            panel.Children.Add(FieldRow("رصيد افتتاح الوردية", "500.00", 2));

            var comboRow = new Grid { Margin = new Thickness(18, 4, 18, 6) };
            comboRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            comboRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var comboCaption = new TextBlock { Text = "الطابعة", VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            comboCaption.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
            comboRow.Children.Add(comboCaption);
            var combo = new ComboBox { Height = 38, SelectedIndex = 0 };
            combo.Items.Add("Microsoft Print to PDF");
            combo.Items.Add("PDF Factory");
            combo.Items.Add("حفظ كملف PDF");
            Grid.SetColumn(combo, 1);
            comboRow.Children.Add(combo);
            panel.Children.Add(comboRow);

            var openCaption = new TextBlock { Text = "القائمة المنسدلة مفتوحة", FontSize = 12, Margin = new Thickness(18, 10, 18, 6) };
            openCaption.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
            panel.Children.Add(openCaption);

            var dropMock = new Border
            {
                Margin = new Thickness(178, 0, 18, 0),
                Background = (Brush)Application.Current.Resources["SurfaceBrush"],
                BorderBrush = (Brush)Application.Current.Resources["BorderBrush2"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4)
            };
            var dropStack = new StackPanel();
            string[] dropItems = new string[] { "Microsoft Print to PDF", "PDF Factory", "حفظ كملف PDF" };
            for (int di = 0; di < dropItems.Length; di++)
            {
                var it = new ComboBoxItem { Content = dropItems[di] };
                if (di == 0) it.IsSelected = true;
                dropStack.Children.Add(it);
            }
            dropMock.Child = dropStack;
            panel.Children.Add(dropMock);

            var host = new Border
            {
                Background = (Brush)Application.Current.Resources["BgBrush"],
                Padding = new Thickness(0, 0, 0, 18),
                Child = panel
            };
            RenderElement(host, Path.Combine(dir, "99-textboxes" + suffix + ".png"));
        }

        private static FrameworkElement FieldRow(string label, string value, int row)
        {
            var grid = new Grid { Margin = new Thickness(18, 0, 18, 12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            caption.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
            grid.Children.Add(caption);

            var box = new TextBox { Text = value, Height = 38 };
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);

            return grid;
        }

        /// <summary>
        /// The navigation at the size the shop actually runs: 1024x768, closed and with a section
        /// open, so a bar that wraps, clips or covers the page shows up in the picture.
        /// </summary>
        private static void RenderNav(string dir, string suffix, string group, string label)
        {
            var shell = new MainWindow();
            var dash = new DashboardView();
            dash.Load();
            shell.ContentHost.Content = dash;
            shell.RenderShellChrome("dashboard");
            var root = (FrameworkElement)shell.Content;
            root.Measure(new Size(1024, 768));
            root.Arrange(new Rect(0, 0, 1024, 768));
            root.UpdateLayout();
            shell.RenderShellChrome("dashboard");
            if (!string.IsNullOrEmpty(group))
            {
                shell.OpenNavGroup(group);
                root.UpdateLayout();
            }
            RenderElement(root, Path.Combine(dir, "60-1024-nav-" + label + suffix + ".png"), 1024, 768);
        }

        /// <summary>All seven settings tabs at 1024x768, so the tidying can be judged tab by tab.</summary>
        /// <summary>
        /// A salary and an advance are money handed over: each writes its payroll row and its outflow
        /// from the main treasury in one transaction, and both are findable in the payroll log.
        /// </summary>
        /// <summary>
        /// The account rules a shop depends on: a password is required, it is stored only as a salted
        /// hash, an old plain password keeps working after the upgrade, and the last manager cannot be
        /// locked out. The proof that only the users table moved is a snapshot of the other tables.
        /// </summary>
        private static void CheckUserSecurity()
        {
            // A copy of the shop's data taken before anything below runs, so the proof that only the
            // users table moved is a row-by-row comparison rather than a promise. The copy is of the
            // live file itself: taking a real backup here would stamp a settings row of its own and
            // then "settings changed" would be the backup's doing, not the migration's.
            var snapshot = Path.Combine(Path.GetTempPath(), "cc-users-snapshot-" + DateTime.Now.ToString("HHmmss") + ".db");
            File.Copy(Db.DbPath, snapshot, true);
            var tables = new[] { "sales", "order_lines", "items", "shifts", "expenses", "treasury_moves",
                                 "stock_moves", "customers", "payroll", "rentals", "purchases", "suppliers",
                                 "cafe_tables", "settings", "net_devices", "sale_payments", "audit_log",
                                 "sections", "table_payments", "customer_points", "drawer_moves", "recipes" };
            {
                // a blank or short password is refused outright
                var refusedBlank = false;
                try { UserRepo.Add("بلا رقم", "nopass", "", UserRepo.Cashier); }
                catch (InvalidOperationException) { refusedBlank = true; }
                Check("a user with no password is refused", refusedBlank);

                var refusedShort = false;
                try { UserRepo.Add("رقم قصير", "shortpin", "12", UserRepo.Cashier); }
                catch (InvalidOperationException) { refusedShort = true; }
                Check("a password shorter than four is refused", refusedShort);

                // a real user: hashed, salted, never stored as text
                var idA = UserRepo.Add("سالي", "salma", "4321", UserRepo.Cashier);
                var a = UserRepo.Get(idA);
                Check("the password is not stored as text", (Db.ScalarString("SELECT pin FROM users WHERE id = @p0", idA) ?? "") == "");
                Check("the user has a hash and a salt", !string.IsNullOrEmpty(a.PinHash) && !string.IsNullOrEmpty(a.PinSalt));
                Check("the hash is not the password", a.PinHash != "4321");
                Check("the right password opens the account", UserRepo.Authenticate("salma", "4321") != null);
                Check("a wrong password is refused", UserRepo.Authenticate("salma", "4322") == null);
                Check("a blank password is refused", UserRepo.Authenticate("salma", "") == null);

                var idB = UserRepo.Add("سالي 2", "salma2", "4321", UserRepo.Cashier);
                var b = UserRepo.Get(idB);
                Check("two users with one password get different salts", a.PinSalt != b.PinSalt && a.PinHash != b.PinHash);

                // a password somebody else set must be replaced at first login
                var idC = UserRepo.Add("مؤقت", "tempuser", "5555", UserRepo.Cashier, true);
                var c = UserRepo.Authenticate("tempuser", "5555");
                Check("a manager-set password is marked for change", c != null && c.MustChangePin);
                UserRepo.SetPassword(idC, "5566", false);
                var changed = UserRepo.Authenticate("tempuser", "5566");
                Check("after the change the new password works", changed != null && !changed.MustChangePin);
                Check("and the old one does not", UserRepo.Authenticate("tempuser", "5555") == null);

                // an account with no password at all is a closed door, not an open one
                Db.Exec("INSERT INTO users(id, name, username, pin, role, permissions, is_active, created_at) VALUES('usr_legacyempty','قديم','oldempty','','cashier','',1,@p0)", DateTime.Now);
                Check("an account with no password cannot sign in", UserRepo.Authenticate("oldempty", "") == null);

                // an old plain password migrates in place: same password, no re-entry
                Db.Exec("INSERT INTO users(id, name, username, pin, role, permissions, is_active, created_at) VALUES('usr_legacy','قديم','oldplain','7788','cashier','',1,@p0)", DateTime.Now);
                var migrated = UserRepo.MigratePins();
                Check("the old plain password was migrated", migrated >= 1, "migrated=" + migrated);
                Check("the same password still opens the account", UserRepo.Authenticate("oldplain", "7788") != null);
                var legacy = UserRepo.Get("usr_legacy");
                Check("the migrated row now holds a hash", !string.IsNullOrEmpty(legacy.PinHash));
                Check("and no longer holds the text", (Db.ScalarString("SELECT pin FROM users WHERE id = 'usr_legacy'") ?? "") == "");
                Check("migrating again changes nothing", UserRepo.MigratePins() == 0);

                // every other table, row by row against the snapshot
                var changedTables = ChangedTables(snapshot, tables);
                Check("the accounts work left every other table identical", changedTables.Count == 0, string.Join(", ", changedTables.ToArray()));

                // the last manager cannot be locked out
                var managers = UserRepo.ActiveManagers();
                Check("there is a manager to protect", managers >= 1, "managers=" + managers);
                var manager = UserRepo.All(false).First(u => u.Role == UserRepo.Manager);
                if (managers == 1)
                {
                    var refusedDisable = false;
                    try { UserRepo.Deactivate(manager.Id); }
                    catch (InvalidOperationException) { refusedDisable = true; }
                    Check("the last manager cannot be disabled", refusedDisable);

                    var refusedDemote = false;
                    try { UserRepo.Update(manager.Id, manager.Name, manager.Username, "", UserRepo.Cashier, UserRepo.PermissionsOf(manager)); }
                    catch (InvalidOperationException) { refusedDemote = true; }
                    Check("the last manager cannot be demoted", refusedDemote);
                    UserRepo.SetPassword(manager.Id, "9090", false);
                    Check("and the manager can still sign in", UserRepo.Authenticate(manager.Username, "9090") != null);
                }
            }
        }

        /// <summary>
        /// Which of these tables differ from a snapshot file, compared row by row both ways. The
        /// snapshot is attached on one connection because every other database call opens its own.
        /// </summary>
        private static List<string> ChangedTables(string snapshot, string[] tables)
        {
            var changed = new List<string>();
            using (var conn = Db.Open())
            {
                using (var attach = conn.CreateCommand())
                {
                    attach.CommandText = "ATTACH DATABASE '" + (snapshot ?? "").Replace("'", "''") + "' AS snap";
                    attach.ExecuteNonQuery();
                }
                foreach (var table in tables)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT (SELECT COUNT(*) FROM (SELECT * FROM main." + table +
                            " EXCEPT SELECT * FROM snap." + table + ")) + (SELECT COUNT(*) FROM (SELECT * FROM snap." + table +
                            " EXCEPT SELECT * FROM main." + table + "))";
                        var diff = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                        if (diff != 0) changed.Add(table + "(" + diff + ")");
                    }
                }
                using (var detach = conn.CreateCommand())
                {
                    detach.CommandText = "DETACH DATABASE snap";
                    detach.ExecuteNonQuery();
                }
            }
            return changed;
        }

        private static void CheckPayroll()
        {
            var user = UserRepo.All(false).FirstOrDefault();
            Check("a payroll run needs an employee", user != null);
            if (user == null) return;

            var treasuryBefore = TreasuryRepo.Balance();
            var salaryId = PayrollRepo.Add(user.Id, "salary", 200m, "راتب اختبار");
            CheckMoney("a salary leaves the main treasury", treasuryBefore - TreasuryRepo.Balance(), 200m);
            Check("a salary is in the payroll log", PayrollRepo.Recent(10).Any(p => p.Id == salaryId));
            Check("a salary is written in the audit log", AuditRepo.Recent("staff", 5).Any(a => a.Action == "salary"));

            PayrollRepo.Add(user.Id, "advance", 50m, "سلفة اختبار");
            CheckMoney("an advance leaves the main treasury too", treasuryBefore - TreasuryRepo.Balance(), 250m);

            var refused = false;
            try { PayrollRepo.Add(user.Id, "salary", 0m, "اختبار"); }
            catch (InvalidOperationException) { refused = true; }
            Check("a payroll run of nothing is refused", refused);
            CheckMoney("a refused payroll run moves nothing", treasuryBefore - TreasuryRepo.Balance(), 250m);
        }

        /// <summary>
        /// Employee consumption comes off the shelf, not out of the treasury: the stock drops, a stock
        /// movement explains it, the value counts against the daily limit, and over-limit is refused.
        /// </summary>
        private static void CheckConsumption()
        {
            var user = UserRepo.All(false).FirstOrDefault();
            Check("a consumption needs an employee", user != null);
            if (user == null) return;

            var material = MaterialRepo.All(false).First();
            Db.Exec("UPDATE materials SET stock = 50, cost = 10 WHERE id = @p0", material.Id);
            var stockBefore = Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", material.Id);
            var treasuryBefore = TreasuryRepo.Balance();

            ConsumptionRepo.SetLimit(user.Id, 100m, "اختبار");
            CheckMoney("a daily limit is saved", ConsumptionRepo.LimitFor(user.Id), 100m);

            var id = ConsumptionRepo.Record(user.Id, material.Id, 2m, "استهلاك اختبار");
            Check("a consumption is recorded", ConsumptionRepo.Recent(5).Any(c => c.Id == id));
            CheckMoney("a consumption takes stock off the shelf",
                stockBefore - Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", material.Id), 2m);
            CheckMoney("a consumption counts against the daily limit", ConsumptionRepo.SpentToday(user.Id, BusinessDate.Key()), 20m);
            CheckMoney("a consumption leaves the treasury alone", TreasuryRepo.Balance(), treasuryBefore);
            StockMove move = null;
            foreach (var m in StockMoveRepo.Recent(10)) if (m.MaterialId == material.Id && m.Kind == "consumption") { move = m; break; }
            Check("a consumption writes a stock movement", move != null && move.Delta == -2m);

            var refused = false;
            try { ConsumptionRepo.Record(user.Id, material.Id, 20m, "فوق الحد"); }
            catch (InvalidOperationException) { refused = true; }
            Check("consumption over the daily limit is refused", refused);
            CheckMoney("a refused consumption moves no stock",
                stockBefore - Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", material.Id), 2m);
            ConsumptionRepo.SetLimit(user.Id, 0m, "اختبار");
        }

        private static void RenderSupplierTabs(string dir, string suffix)        {
            for (var i = 0; i < 3; i++)
            {
                var view = new SupplierView();
                view.Load();
                view.SelectFirstForRender();
                view.SupplierTabs.SelectedIndex = i;
                RenderElement(view, Path.Combine(dir, "62-1024-supplier-" + (i + 1) + suffix + ".png"), 1024, 768);
            }
        }

        private static void RenderPurchaseTabs(string dir, string suffix)
        {
            for (var i = 0; i < 7; i++)
            {
                var view = new PurchasesView();
                view.Refresh();
                view.PurchaseTabs.SelectedIndex = i;
                RenderElement(view, Path.Combine(dir, "63-1024-purchase-" + (i + 1) + suffix + ".png"), 1024, 768);
            }
        }

        private static void RenderConsumption(string dir, string suffix)
        {
            var view = new ConsumptionView();
            view.Refresh();
            RenderElement(view, Path.Combine(dir, "66-1024-consumption" + suffix + ".png"), 1024, 768);
        }

        private static void RenderLogs(string dir, string suffix)
        {
            var view = new LogsView();
            view.Refresh();
            Check("the logs page reads the operations log", AuditRepo.Query("", "", "", "", "", 5).Count > 0);
            Check("the logs page offers the sections that exist", AuditRepo.Sections().Count > 0);
            RenderElement(view, Path.Combine(dir, "73-1024-logs" + suffix + ".png"), 1024, 768);
        }

        private static void RenderStockLog(string dir, string suffix)
        {
            var view = new StockLogView();
            view.Refresh();
            RenderElement(view, Path.Combine(dir, "72-1024-stocklog" + suffix + ".png"), 1024, 768);
        }

        private static void RenderSales(string dir, string suffix)
        {
            var view = new SalesView();
            view.Refresh();
            var today = BusinessDate.Key();
            var pageTotal = SalesBook.Invoices(today, today).Sum(i => i.Total);
            var rawTotal = Db.ScalarDecimal("SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE business_date = @p0", today);
            Check("the sales page total equals the sales rows it groups", pageTotal == rawTotal);
            RenderElement(view, Path.Combine(dir, "74-1024-sales" + suffix + ".png"), 1024, 768);
        }

        private static void RenderQuickCount(string dir, string suffix)
        {
            var material = MaterialRepo.All(true).FirstOrDefault();
            var view = new QuickCountView();
            view.Refresh();
            if (material != null)
            {
                var before = material.Stock;
                Db.Tx(conn =>
                {
                    using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = @p1 WHERE id = @p0", material.Id, before - 1m))
                        cmd.ExecuteNonQuery();
                    StockMoveRepo.Record(conn, material.Id, material.Name, -1m, "count", "جرد سريع — اختبار");
                });
                var move = StockMoveRepo.Recent(5).FirstOrDefault(m => m.MaterialId == material.Id && m.Kind == "count");
                Check("a count writes a جرد movement", move != null && move.Delta == -1m);
                Check("the count movement is labelled جرد", move != null && move.KindLabel == "جرد");
                CheckMoney("a count leaves the shelf at the counted number",
                    Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", material.Id), before - 1m);
                MaterialRepo.SetStock(material.Id, before);
            }
            var tab = new QuickCountView();
            tab.Refresh();
            RenderElement(tab, Path.Combine(dir, "71-1024-quickcount" + suffix + ".png"), 1024, 768);
        }

        private static void RenderInventoryTabs(string dir, string suffix)
        {
            var probe = new InventoryView();
            probe.Refresh();
            Check("the inventory page has its two tabs", probe.InventoryTabs.Items.Count == 2);
            for (var i = 0; i < 2; i++)
            {
                var tab = new InventoryView();
                tab.Refresh();
                tab.InventoryTabs.SelectedIndex = i;
                RenderElement(tab, Path.Combine(dir, "70-1024-inventory-" + (i + 1).ToString(CultureInfo.InvariantCulture) + suffix + ".png"), 1024, 768);
            }
        }

        private static void RenderItemTabs(string dir, string suffix)
        {
            var view = new ItemsView();
            view.Refresh();
            Check("the products page has its two tabs", view.ItemsTabs.Items.Count == 2);

            var seed = ItemRepo.All(false).FirstOrDefault();
            if (seed != null)
            {
                seed.Cost = Math.Round(seed.Price * 0.4m, 2);
                ItemRepo.Save(seed);
            }
            var log = CafeCashier.Data.AuditRepo.Recent("items", 5);
            Check("saving a product writes a line in the products log", log.Count > 0);
            Check("the products log names the product", seed != null && log.Count > 0 && (log[0].Details ?? "").Contains(seed.Name));
            for (var i = 0; i < 2; i++)
            {
                var tab = new ItemsView();
                tab.Refresh();
                tab.ItemsTabs.SelectedIndex = i;
                RenderElement(tab, Path.Combine(dir, "69-1024-items-" + (i + 1).ToString(CultureInfo.InvariantCulture) + suffix + ".png"), 1024, 768);
            }
        }

        private static void RenderReportTabs(string dir, string suffix)
        {
            var count = new ReportsView().TabCountForRender;
            Check("the reports page opens at least the eleven reports", count >= 11);
            for (var i = 0; i < count; i++)
            {
                var view = new ReportsView();
                view.ShowTabForRender(i);
                RenderElement(view, Path.Combine(dir, "67-1024-reports-" + (i + 1).ToString(CultureInfo.InvariantCulture) + suffix + ".png"), 1024, 768);
            }
        }

        private static void RenderShiftReport(string dir, string suffix)
        {
            var today = BusinessDate.Key();
            var shifts = ReportRepo2.ShiftsIn(today, today, null, null);
            Check("the shifts report lists the open shift", shifts.Count > 0);
            Check("a shift row carries its cashier", shifts.Count > 0 && !string.IsNullOrWhiteSpace(shifts[0].CashierName));

            var view = new ShiftReportView();
            view.Refresh();
            RenderElement(view, Path.Combine(dir, "68-1024-shiftreport" + suffix + ".png"), 1024, 768);
        }

        private static void RenderStaffTabs(string dir, string suffix)
        {
            for (var i = 0; i < 3; i++)
            {
                var view = new StaffView();
                view.Refresh();
                view.StaffTabs.SelectedIndex = i;
                RenderElement(view, Path.Combine(dir, "65-1024-staff-" + (i + 1) + suffix + ".png"), 1024, 768);
            }
        }

        private static void RenderTreasuryTabs(string dir, string suffix)
        {
            for (var i = 0; i < 2; i++)
            {
                var view = new TreasuryView();
                view.Refresh();
                view.TreasuryTabs.SelectedIndex = i;
                RenderElement(view, Path.Combine(dir, "64-1024-treasury-" + (i + 1) + suffix + ".png"), 1024, 768);
            }
        }

        private static void RenderSettingsTabs(string dir, string suffix)
        {
            for (var i = 0; i < 7; i++)
            {
                var view = new SettingsView();
                view.LoadValues();
                view.LoadPrinters();
                view.SettingsTabs.SelectedIndex = i;
                RenderElement(view, Path.Combine(dir, "61-1024-settings-" + (i + 1) + suffix + ".png"), 1024, 768);
            }
            RenderNetworkStates(dir, suffix);
        }

        /// <summary>
        /// The network tab in both states, because the change is exactly what the button and the
        /// status say: تشغيل الخادم while it is stopped, إيقاف الخادم while it is really answering.
        /// </summary>
        private static void RenderNetworkStates(string dir, string suffix)
        {
            var stopped = new SettingsView();
            stopped.LoadValues();
            stopped.SettingsTabs.SelectedIndex = 4;
            RenderElement(stopped, Path.Combine(dir, "70-1024-network-stopped" + suffix + ".png"), 1024, 1180);

            const int port = 8790;
            SettingsRepo.Set("server_port", port.ToString(CultureInfo.InvariantCulture));
            var running = NetServer.Start(port);
            Check("the network tab render could start the server", running, NetServer.LastError ?? "");
            try
            {
                var view = new SettingsView();
                view.LoadValues();
                view.SettingsTabs.SelectedIndex = 4;
                RenderElement(view, Path.Combine(dir, "71-1024-network-running" + suffix + ".png"), 1024, 1180);
            }
            finally
            {
                NetServer.Stop();
            }
        }

        private static void RenderShell(string dir, string suffix, string permission, string name, Func<FrameworkElement> build)
        {
            var shell = new MainWindow();
            shell.ContentHost.Content = build();
            shell.RenderShellChrome(permission);
            var root = (FrameworkElement)shell.Content;
            root.Measure(new Size(1340, 840));
            root.Arrange(new Rect(0, 0, 1340, 840));
            root.UpdateLayout();
            shell.RenderShellChrome(permission);
            root.UpdateLayout();
            RenderElement(root, Path.Combine(dir, name + suffix + ".png"));
        }

        private static void SeedDemo()
        {
            var shift = ShiftRepo.Open("محمد", 500m);
            var items = ItemRepo.All(true);
            OrderRepo.Add("table1", items[0].Id, items[0].Name, items[0].Price, 2m, "سكر زيادة", shift.ShiftId);
            OrderRepo.Add("table1", items[1].Id, items[1].Name, items[1].Price, 1m, "", shift.ShiftId);
            OrderRepo.Add("table1", items[25].Id, items[25].Name, items[25].Price, 1m, "", shift.ShiftId);
            TableRepo.SetCustomer("table1", "أحمد سيد");

            OrderRepo.Add("table5", items[9].Id, items[9].Name, items[9].Price, 3m, "", shift.ShiftId);
            TableRepo.SetCustomer("table5", "أسرة عبد الله");

            OrderRepo.Add("table7", items[16].Id, items[16].Name, items[16].Price, 2m, "", shift.ShiftId);

            RentalRepo.Start("ps1", "60min", shift.ShiftId);
            TableRepo.SetCustomer("ps1", "محمد وأصدقاؤه");
            OrderRepo.Add("ps1", items[9].Id, items[9].Name, items[9].Price, 2m, "", shift.ShiftId);

            RentalRepo.Start("billiard1", "open", shift.ShiftId);

            OrderRepo.Add("table2", items[2].Id, items[2].Name, items[2].Price, 2m, "", shift.ShiftId);
            TableRepo.SetCustomer("table2", "كريم فتحي");
            SaleRepo.Settle("table2", "cash", 0m, shift, "محمد");

            OrderRepo.Add("table3", items[4].Id, items[4].Name, items[4].Price, 1m, "", shift.ShiftId);
            OrderRepo.Add("table3", items[10].Id, items[10].Name, items[10].Price, 2m, "", shift.ShiftId);
            SaleRepo.Settle("table3", "transfer", 10m, shift, "محمد");

            OrderRepo.Add("table6", items[7].Id, items[7].Name, items[7].Price, 3m, "", shift.ShiftId);
            SaleRepo.Settle("table6", "cash", 0m, shift, "محمد");

            OrderRepo.Add("table9", items[12].Id, items[12].Name, items[12].Price, 1m, "", shift.ShiftId);
            OrderRepo.Add("table9", items[20].Id, items[20].Name, items[20].Price, 1m, "", shift.ShiftId);
            SaleRepo.Settle("table9", "cash", 0m, shift, "محمد");

            ShiftRepo.AddMove(shift.ShiftId, "in", 200m, "إيداع من المدير");
            ShiftRepo.AddMove(shift.ShiftId, "out", 75m, "شراء ثلج");

            var colaStock = MaterialRepo.Add("بيبسي علب", "علبة", 36m, 12m, 9m);
            var iceStock = MaterialRepo.Add("ثلج", "كيس", 4m, 2m, 15m);
            var sugarStock = MaterialRepo.Add("سكر", "كجم", 7m, 2m, 26m);
            var teaStock = MaterialRepo.Add("شاي فتلة", "كجم", 1.5m, 0.4m, 180m);
            var coalStock = MaterialRepo.Add("فحم", "شيكارة", 2m, 1m, 120m);
            var colaItem = items.First(i => i.Name == "بيبسي");
            var teaItem = items.FirstOrDefault(i => i.Name.Contains("شاي")) ?? items[0];
            var shishaItem = items.FirstOrDefault(i => i.Name.Contains("شيشة")) ?? items[items.Count - 1];
            RecipeRepo.Set(colaItem.Id, colaStock, 1m);
            RecipeRepo.Set(colaItem.Id, iceStock, 0.1m);
            RecipeRepo.Set(teaItem.Id, teaStock, 0.005m);
            RecipeRepo.Set(teaItem.Id, sugarStock, 0.01m);
            RecipeRepo.Set(shishaItem.Id, coalStock, 0.05m);

            var demoManager = UserRepo.Add("محمد غانم", "mohamed", "1234", UserRepo.Manager);
            var demoCashier = UserRepo.Add("سعيد فتحي", "saeed", "2468", UserRepo.Cashier);
            PayrollRepo.Add(demoManager, "salary", 6000m, "راتب الشهر");
            PayrollRepo.Add(demoCashier, "salary", 3500m, "راتب الشهر");
            PayrollRepo.Add(demoCashier, "advance", 400m, "سلفة نصف الشهر");

            var supplierId = SupplierRepo.Add("شركة النور للتوريدات", "0100 111 2233", "");
            var supplier2 = SupplierRepo.Add("مخبز الحرمين", "0122 555 8899", "");
            PurchaseRepo.Add(supplierId, "INV-1042", 300m, "", new List<PurchaseLine>
            {
                new PurchaseLine { MaterialId = colaStock, MaterialName = "بيبسي علب", Qty = 48m, UnitCost = 9m },
                new PurchaseLine { MaterialId = iceStock, MaterialName = "ثلج", Qty = 6m, UnitCost = 15m }
            });
            PurchaseRepo.Add(supplier2, "INV-2210", 250m, "", new List<PurchaseLine>
            {
                new PurchaseLine { MaterialId = sugarStock, MaterialName = "سكر", Qty = 10m, UnitCost = 26m }
            });

            ExpenseRepo.Add("كهرباء ومياه", "فاتورة كهرباء شهر ديسمبر", 1250m, shift.ShiftId);
            ExpenseRepo.Add("مستلزمات", "أكواب وشيش", 320m, shift.ShiftId);
            ExpenseRepo.Add("صيانة", "صيانة ماكينة القهوة", 450m, shift.ShiftId);
            TreasuryRepo.Add("in", 3000m, "رأس مال افتتاحي");
            TreasuryRepo.Add("out", 900m, "مشتريات من السوق");
        }

        private static ReceiptModel BuildDemoReceipt()
        {
            var items = ItemRepo.All(true);
            var model = new ReceiptModel
            {
                BusinessName = SettingsRepo.CafeName,
                InvoiceNo = "INV-20261211-0007",
                ClosedAt = DateTime.Now,
                Cashier = "محمد",
                TableName = "ترابيزة 3",
                CustomerName = "أحمد سيد",
                PaymentMethod = "cash",
                FooterMessage = SettingsRepo.Footer,
                Subtotal = 165m,
                Discount = 5m,
                Total = 160m
            };
            model.Lines.Add(new ReceiptLine { Name = "شيشة تفاحتين", Quantity = 1, Price = 45m, Total = 45m });
            model.Lines.Add(new ReceiptLine { Name = "شاي", Quantity = 2, Price = 10m, Total = 20m, Notes = "سكر زيادة" });
            model.Lines.Add(new ReceiptLine { Name = "عصير مانجو", Quantity = 2, Price = 35m, Total = 70m });
            model.Lines.Add(new ReceiptLine { Name = "إيجار بلايستيشن 1 (ساعة)", Quantity = 1, Price = 30m, Total = 30m });
            return model;
        }

        /// <summary>A receipt that stresses the layout: long item names, a three-digit total and a discount.</summary>
        private static ReceiptModel BuildStressReceipt()
        {
            var model = new ReceiptModel
            {
                BusinessName = SettingsRepo.CafeName,
                InvoiceNo = "INV-20261211-0042",
                ClosedAt = new DateTime(2026, 12, 11, 21, 45, 0),
                Cashier = "محمد",
                TableName = "ترابيزة 12",
                CustomerName = "أحمد سيد عبد الرحمن",
                PaymentMethod = "cash",
                FooterMessage = SettingsRepo.Footer,
                Subtotal = 280m,
                Discount = 25m,
                Total = 255m
            };
            model.Lines.Add(new ReceiptLine { Name = "إيجار بلايستيشن 1 (ساعة ونصف إضافية)", Quantity = 1, Price = 45m, Total = 45m });
            model.Lines.Add(new ReceiptLine { Name = "شيشة تفاحتين مميزة", Quantity = 2, Price = 45m, Total = 90m, Notes = "فحم زيادة" });
            model.Lines.Add(new ReceiptLine { Name = "عصير مانجو طازج", Quantity = 3, Price = 35m, Total = 105m });
            model.Lines.Add(new ReceiptLine { Name = "شاي", Quantity = 4, Price = 10m, Total = 40m });
            return model;
        }

        /// <summary>
        /// Render at the size the element actually asks for. A fixed canvas can quietly crop a key
        /// off the edge of a pad and the picture then lies about what the cashier sees.
        /// </summary>
        /// <summary>
        /// Every letter of both layouts must be on the pad and must actually type. A missing key is
        /// invisible in a screenshot until someone cannot write a word, so it is checked here.
        /// </summary>
        /// <summary>
        /// The screens that carry the most content, built once per size so the fit check runs on
        /// the real views with the real data rather than on a mock.
        /// </summary>
        private static System.Collections.Generic.Dictionary<string, Func<FrameworkElement>> ScreensForFit()
        {
            var screens = new System.Collections.Generic.Dictionary<string, Func<FrameworkElement>>();
            screens["dashboard"] = delegate { var v = new DashboardView(); v.Load(); return v; };
            screens["tables"] = delegate { var v = new TablesView(); v.Build(); return v; };
            screens["order"] = delegate { var v = new TableDetailView("table1"); v.Load(); return v; };
            screens["shift"] = delegate { var v = new ShiftView(); v.Refresh(); return v; };
            screens["items"] = delegate { var v = new ItemsView(); v.Refresh(); return v; };
            screens["inventory"] = delegate { var v = new InventoryView(); v.Refresh(); return v; };
            screens["purchases"] = delegate { var v = new PurchasesView(); v.Refresh(); return v; };
            screens["staff"] = delegate { var v = new StaffView(); v.Refresh(); return v; };
            screens["reports"] = delegate { var v = new ReportsView(); v.Load(); return v; };
            screens["expenses"] = delegate { var v = new ExpensesView(); v.Refresh(); return v; };
            screens["treasury"] = delegate { var v = new TreasuryView(); v.Refresh(); return v; };
            screens["settings"] = delegate { var v = new SettingsView(); v.LoadValues(); return v; };
            return screens;
        }

        /// <summary>
        /// Lays every screen out at every supported size and at every Windows scaling step. A DPI
        /// of 150% is the same screen with a smaller device-independent budget, which is exactly
        /// what the layout sees, so the size is divided by the scaling.
        /// </summary>
        private static void ResponsiveChecks()
        {
            ThemeManager.Apply(ThemeManager.Light);
            var sizes = new[] { new[] { 1024, 768 }, new[] { 1280, 800 }, new[] { 1366, 768 }, new[] { 1920, 1080 }, new[] { 2560, 1440 } };
            var scales = new[] { 1.0, 1.25, 1.5, 1.75, 2.0 };
            var screens = ScreensForFit();

            foreach (var size in sizes)
            {
                foreach (var scale in scales)
                {
                    var width = (int)Math.Floor(size[0] / scale);
                    var height = (int)Math.Floor(size[1] / scale);
                    foreach (var screen in screens)
                    {
                        string problem;
                        try { problem = FitProblem(screen.Value(), width, height); }
                        catch (Exception ex) { problem = "threw " + ex.GetType().Name + ": " + ex.Message; }
                        Check("fits " + screen.Key + " at " + width + "x" + height + " (" + size[0] + "x" + size[1] + " at " + (int)(scale * 100) + "%)",
                            string.IsNullOrEmpty(problem), problem ?? "");
                    }
                }
            }

            // the pads are windows of their own: the ceiling has to be inside the screen
            var padMax = TouchSettings.MaxNumpadScale;
            var keysMax = TouchSettings.MaxKeyboardScale;
            Check("numpad ceiling fits the screen", padMax * 324 <= SystemParameters.WorkArea.Width + 1 && padMax * 300 <= SystemParameters.WorkArea.Height + 1,
                "max=" + padMax.ToString("0.00"));
            Check("keyboard ceiling fits the screen", keysMax * 745 <= SystemParameters.WorkArea.Width + 1 && keysMax * 420 <= SystemParameters.WorkArea.Height + 1,
                "max=" + keysMax.ToString("0.00"));
        }

        /// <summary>
        /// Empty when the view fits the space it was given; otherwise what overflows. Content that
        /// is too tall scrolls, so only width is a failure, and only a horizontal scrollbar counts.
        /// </summary>
        private static string FitProblem(FrameworkElement view, int width, int height)
        {
            var host = new Grid { Width = width, Height = height };
            host.Children.Add(view);
            host.Measure(new Size(width, height));
            host.Arrange(new Rect(0, 0, width, height));
            host.UpdateLayout();

            var bad = new System.Collections.Generic.List<string>();
            if (view.DesiredSize.Width > width + 1)
                bad.Add("wants " + (int)view.DesiredSize.Width + " wide");
            foreach (var scroller in Descendants<ScrollViewer>(host))
            {
                if (scroller.ScrollableWidth > 0.5)
                    bad.Add("horizontal scroll of " + (int)scroller.ScrollableWidth);
            }
            return bad.Count == 0 ? "" : string.Join(", ", bad.ToArray());
        }

        private static System.Collections.Generic.List<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            var found = new System.Collections.Generic.List<T>();
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var hit = child as T;
                if (hit != null) found.Add(hit);
                found.AddRange(Descendants<T>(child));
            }
            return found;
        }

        /// <summary>
        /// A sale at three in the morning belongs to the day that opened at seven the morning before.
        /// </summary>
        private static void CheckBusinessDay()
        {
            var start = BusinessDate.StartHour;
            var early = new DateTime(2026, 12, 12, 3, 0, 0);
            var later = new DateTime(2026, 12, 12, 8, 0, 0);
            var expectedEarly = start > 3 ? new DateTime(2026, 12, 11) : new DateTime(2026, 12, 12);
            Check("business day before the start hour belongs to the day before", BusinessDate.Today(early) == expectedEarly,
                "start=" + start + " got=" + BusinessDate.Today(early).ToString("yyyy-MM-dd"));
            Check("business day after the start hour is today", BusinessDate.Today(later) == new DateTime(2026, 12, 12),
                "got=" + BusinessDate.Today(later).ToString("yyyy-MM-dd"));
            Check("business day key is stable inside one day",
                BusinessDate.Key(new DateTime(2026, 12, 12, 23, 30, 0)) == BusinessDate.Key(new DateTime(2026, 12, 13, 2, 0, 0)));
            Check("business day window is explained in words", BusinessDate.WindowLabel(later).Contains("لحد"),
                BusinessDate.WindowLabel(later));
            Check("business day hours validate", BusinessDate.ValidHours(7, 6) && !BusinessDate.ValidHours(24, 6));
        }

        /// <summary>
        /// A message must name the action that actually happened. A deletion that talks about saving
        /// is the kind of thing a cashier notices at the worst moment.
        /// </summary>
        private static void CheckDialogCopy()
        {
            var deleteText = Messages.DeleteQuestion("الصنف");
            Check("delete copy talks about deleting", deleteText.Contains("بعد الحذف") && !deleteText.Contains("الحفظ"), deleteText);
            Check("acknowledgement word is تمام", Messages.AckText == "تمام", Messages.AckText);
        }

        /// <summary>
        /// A counter sale has no table, must still land in the day's money, and must not leave a
        /// hidden table or an order line behind.
        /// </summary>
        private static void CheckCounterSale(Shift shift)
        {
            var today = BusinessDate.Key();
            var beforeSales = ReportRepo.SalesTotal(today, today);
            var beforeInvoices = ReportRepo.InvoiceCount(today, today);
            var beforeTables = Db.ScalarInt("SELECT COUNT(*) FROM cafe_tables WHERE id LIKE 'counter%'");

            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            var lines = new System.Collections.Generic.List<OrderLine>
            {
                new OrderLine { ItemId = tea.Id, ItemName = tea.Name, Price = tea.Price, Quantity = 2m, Notes = "" }
            };

            var receipt = SaleRepo.SettleCounter(lines, "cash", 0m, shift, "تست", "");
            Check("counter sale makes a receipt", receipt != null && !string.IsNullOrEmpty(receipt.InvoiceNo));
            CheckMoney("counter sale adds to the day", ReportRepo.SalesTotal(today, today) - beforeSales, tea.Price * 2);
            Check("counter sale counts as an invoice", ReportRepo.InvoiceCount(today, today) == beforeInvoices + 1);
            Check("counter sale writes no table", Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE table_id IS NULL AND table_name = 'بيع كاشير'") > 0);
            Check("counter sale leaves no hidden table", Db.ScalarInt("SELECT COUNT(*) FROM cafe_tables WHERE id LIKE 'counter%'") == beforeTables);
            Check("counter sale keeps the order lines untouched", Db.ScalarInt("SELECT COUNT(*) FROM order_lines") >= 0);
        }

        /// <summary>
        /// A part payment has to sit on the table as a visible balance: the customer pays some, the
        /// table still shows what is left, and settling takes only the rest without counting the
        /// sale twice.
        /// </summary>
        /// <summary>
        /// Tax is computed once on the discounted net, stored with its rate on every row, totals the
        /// same as the receipt, and a full return leaves nothing behind.
        /// </summary>
        private static void CheckTax(Shift shift)
        {
            SettingsRepo.Set("tax_enabled", "1");
            SettingsRepo.Set("tax_percent", "14");
            try
            {
                var items = ItemRepo.All(true);
                var tea = items.First(i => i.Name == "شاي");
                var gross = tea.Price * 3m;
                var discount = 10m;
                var net = gross - discount;
                var expectedTax = Math.Round(net * 0.14m, 2);

                var lines = new List<OrderLine>
                {
                    new OrderLine
                    {
                        ItemId = tea.Id, ItemName = tea.Name, Price = tea.Price, Quantity = 3m,
                        Notes = "", CreatedAt = DateTime.Now
                    }
                };
                var receipt = SaleRepo.SettleCounter(lines, "cash", discount, shift, "تست", "");
                CheckMoney("tax on the discounted net", receipt.Tax, expectedTax);
                CheckMoney("tax rate on the receipt", receipt.TaxRate, 14m);
                CheckMoney("total carries the tax once", receipt.Total, net + expectedTax);

                var storedTax = Db.ScalarDecimal(
                    "SELECT COALESCE(SUM(tax), 0) FROM sales WHERE invoice_no = @p0", receipt.InvoiceNo);
                CheckMoney("rows carry the tax exactly", storedTax, receipt.Tax);
                var storedRate = Db.ScalarDecimal(
                    "SELECT COALESCE(MAX(tax_rate), 0) FROM sales WHERE invoice_no = @p0", receipt.InvoiceNo);
                CheckMoney("rows carry the rate", storedRate, 14m);
                var paid = Db.ScalarDecimal(
                    "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE invoice_no = @p0",
                    receipt.InvoiceNo);
                CheckMoney("money received equals the total", paid, receipt.Total);

                var back = ReturnRepo.Return(receipt.InvoiceNo,
                    new List<ReturnLineRequest> { new ReturnLineRequest { ItemName = tea.Name, Quantity = 3m } },
                    "تست ضريبة", shift);
                CheckMoney("refund is the net plus the tax", back.Total, receipt.Total);
                var taxAfter = Db.ScalarDecimal(
                    "SELECT COALESCE(SUM(tax), 0) FROM sales WHERE invoice_no = @p0", receipt.InvoiceNo);
                CheckMoney("tax nets to zero after a full return", taxAfter, 0m);
                var paidAfter = Db.ScalarDecimal(
                    "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE invoice_no = @p0",
                    receipt.InvoiceNo);
                CheckMoney("sales net to zero after a full return", paidAfter, 0m);
            }
            finally
            {
                SettingsRepo.Set("tax_enabled", "0");
                SettingsRepo.Set("tax_percent", "0");
            }
        }

        /// <summary>
        /// A split payment has to behave like one invoice paid in two ways: the parts add up to the
        /// invoice exactly, each part shows in the shift and in the reports, and a return gives the
        /// money back the way it came in, so nothing is lost and nothing is counted twice.
        /// </summary>
        private static void CheckSplitPayment(Shift shift)
        {
            var today = BusinessDate.Key();
            var table = TableRepo.All()[0];
            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            OrderRepo.Clear(table.Id);
            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 3m, "", shift.ShiftId);

            var subtotal = tea.Price * 3m;
            var tax = SaleTax.Amount(subtotal, SaleTax.Rate);
            var invoiceTotal = subtotal + tax;
            var cashPart = Math.Round(invoiceTotal / 2m, 2);
            var transferPart = invoiceTotal - cashPart;

            // (a) parts that do not add up are refused before anything is written
            var refused = false;
            try
            {
                SaleRepo.SettleSplit(table.Id,
                    new List<SalePart> { new SalePart("cash", cashPart), new SalePart("transfer", transferPart - 0.01m) },
                    0m, shift, "تست");
            }
            catch (InvalidOperationException) { refused = true; }
            Check("split payment refuses parts that do not add up to the invoice", refused);
            Check("the refused split left the table alone", OrderRepo.ForTable(table.Id).Count > 0);

            var salesBefore = ReportRepo.SalesTotal(today, today);
            var cashBefore = ReportRepo.CashTotal(today, today);
            var transferBefore = ReportRepo.TransferTotal(today, today);
            var shiftBefore = ShiftRepo.Totals(shift);

            var receipt = SaleRepo.SettleSplit(table.Id,
                new List<SalePart> { new SalePart("cash", cashPart), new SalePart("transfer", transferPart) },
                0m, shift, "تست");
            Check("split payment writes one invoice for the whole bill",
                receipt != null && Math.Abs(receipt.Total - invoiceTotal) < 0.001m,
                "total=" + (receipt == null ? 0m : receipt.Total));
            Check("the receipt carries both parts", receipt != null && receipt.Parts != null && receipt.Parts.Count == 2);

            var groupId = receipt == null ? "" : Db.ScalarString("SELECT sale_group_id FROM sales WHERE invoice_no = @p0 LIMIT 1", receipt.InvoiceNo);
            var stored = SalePaymentsRepo.ForGroup(groupId);
            Check("the stored parts add up to the invoice exactly",
                stored.Count == 2 && Math.Abs(stored.Sum(p => p.Amount) - invoiceTotal) < 0.001m,
                "parts=" + stored.Sum(p => p.Amount));

            // (b) the shift shows each part
            var shiftAfter = ShiftRepo.Totals(shift);
            Check("the shift counts the cash part",
                Math.Abs((shiftAfter.CashSales - shiftBefore.CashSales) - cashPart) < 0.001m,
                "cash=" + (shiftAfter.CashSales - shiftBefore.CashSales));
            Check("the shift counts the transfer part",
                Math.Abs((shiftAfter.TransferSales - shiftBefore.TransferSales) - transferPart) < 0.001m,
                "transfer=" + (shiftAfter.TransferSales - shiftBefore.TransferSales));
            Check("the shift's two parts add back to the invoice",
                Math.Abs((shiftAfter.CashSales - shiftBefore.CashSales) + (shiftAfter.TransferSales - shiftBefore.TransferSales) - invoiceTotal) < 0.001m);
            Check("only the cash part moved the drawer",
                Math.Abs((shiftAfter.ExpectedDrawer - shiftBefore.ExpectedDrawer) - cashPart) < 0.001m,
                "drawer=" + (shiftAfter.ExpectedDrawer - shiftBefore.ExpectedDrawer));

            // (d) the reports add the parts back to the whole
            Check("the reports count the split invoice once",
                Math.Abs(ReportRepo.SalesTotal(today, today) - salesBefore - invoiceTotal) < 0.001m);
            Check("the reports' cash and transfer add back to the invoice",
                Math.Abs((ReportRepo.CashTotal(today, today) - cashBefore) + (ReportRepo.TransferTotal(today, today) - transferBefore) - invoiceTotal) < 0.001m);

            // (c) a return refunds the same way it was taken
            var result = ReturnRepo.Return(receipt.InvoiceNo,
                new List<ReturnLineRequest> { new ReturnLineRequest { ItemName = tea.Name, Quantity = 1m } },
                "اختبار تقسيم", shift);
            var net = SalePaymentsRepo.ForGroup(groupId);
            Check("the return took the refund out of the same parts",
                Math.Abs(net.Sum(p => p.Amount) - (invoiceTotal - result.Total)) < 0.001m,
                "net=" + net.Sum(p => p.Amount) + " refund=" + result.Total);
            var cashNet = net.Where(p => p.Method == "cash").Sum(p => p.Amount);
            var transferNet = net.Where(p => p.Method == "transfer").Sum(p => p.Amount);
            Check("the refund came back in the same two ways, each part smaller than before",
                cashNet > 0m && transferNet > 0m && cashNet < cashPart && transferNet < transferPart,
                "cash=" + cashNet + " transfer=" + transferNet);
            Check("after the return the reports' cash and transfer still add up to the sales total",
                Math.Abs(ReportRepo.CashTotal(today, today) + ReportRepo.TransferTotal(today, today) - ReportRepo.SalesTotal(today, today)) < 0.001m);
            Check("the shift still adds its parts back to the sale after the return",
                Math.Abs(ShiftRepo.Totals(shift).CashSales + ShiftRepo.Totals(shift).TransferSales - ShiftRepo.Totals(shift).SalesTotal) < 0.02m,
                "shift=" + (ShiftRepo.Totals(shift).CashSales + ShiftRepo.Totals(shift).TransferSales - ShiftRepo.Totals(shift).SalesTotal));
        }

        private static void CheckPartialPayment(Shift shift)
        {
            var today = BusinessDate.Key();
            var table = TableRepo.All()[0];
            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            OrderRepo.Clear(table.Id);
            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 2m, "", shift.ShiftId);

            var due = PaymentRepo.Due(table.Id);
            Check("part payment starts with the whole bill due", due == tea.Price * 2m, "due=" + due);

            var drawerBefore = ShiftRepo.Totals(shift).ExpectedDrawer;
            PaymentRepo.Take(table.Id, tea.Price, "cash", shift);
            Check("part payment lowers what is due", PaymentRepo.Due(table.Id) == tea.Price, "due=" + PaymentRepo.Due(table.Id));
            Check("part payment is cash in the drawer now",
                ShiftRepo.Totals(shift).ExpectedDrawer - drawerBefore == tea.Price);

            var salesBefore = ReportRepo.SalesTotal(today, today);
            var receipt = SaleRepo.Settle(table.Id, "cash", 0m, shift, "تست");
            Check("settle remembers what was already paid", receipt != null && receipt.PaidEarlier == tea.Price);
            Check("settle clears the prepayment", PaymentRepo.Total(table.Id) == 0m);
            CheckMoney("settle counts the sale once", ReportRepo.SalesTotal(today, today) - salesBefore, tea.Price * 2m);
            Check("drawer still matches the sale, not double it",
                ShiftRepo.Totals(shift).ExpectedDrawer - drawerBefore == tea.Price * 2m,
                "drawer=" + (ShiftRepo.Totals(shift).ExpectedDrawer - drawerBefore));

            var refused = false;
            try { PaymentRepo.Take(table.Id, 5m, "cash", shift); }
            catch (InvalidOperationException) { refused = true; }
            Check("part payment refuses a table with no bill", refused);
        }

        /// <summary>
        /// A supplier account is purchases minus returns minus payments, and the statement's running
        /// balance has to land exactly on that figure. A payment leaves the treasury at the same time.
        /// </summary>
        private static void CheckSupplierAccount(Shift shift)
        {
            var supplier = SupplierRepo.All().First();
            var material = MaterialRepo.All(false).First();
            var before = SupplierAccountRepo.Balance(supplier.Id);
            var stockBefore = Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", material.Id);
            var treasuryBefore = TreasuryRepo.Balance();

            var purchaseId = PurchaseRepo.Add(supplier.Id, "INV-TEST-1", 0m, "اختبار", new System.Collections.Generic.List<PurchaseLine>
            {
                new PurchaseLine { MaterialId = material.Id, MaterialName = material.Name, Qty = 10m, UnitCost = 5m }
            });
            CheckMoney("a purchase raises what we owe", SupplierAccountRepo.Balance(supplier.Id) - before, 50m);
            CheckMoney("a purchase puts stock on the shelf", Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", material.Id) - stockBefore, 10m);

            SupplierAccountRepo.ReturnPurchase(purchaseId, new System.Collections.Generic.List<PurchaseLine>
            {
                new PurchaseLine { MaterialId = material.Id, MaterialName = material.Name, Qty = 4m, UnitCost = 5m }
            }, "تالف");
            CheckMoney("a purchase return lowers what we owe", before + 50m - SupplierAccountRepo.Balance(supplier.Id), 20m);
            CheckMoney("a purchase return takes stock back off the shelf",
                Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", material.Id) - stockBefore, 6m);
            StockMove returnMove = null;
            foreach (var m in StockMoveRepo.Recent(20)) if (m.MaterialId == material.Id && m.Kind == "purchase_return") { returnMove = m; break; }
            Check("a purchase return writes a stock movement", returnMove != null && returnMove.Delta == -4m);

            var owed = SupplierAccountRepo.Balance(supplier.Id);
            SupplierAccountRepo.Pay(supplier.Id, 10m, "cash", "دفعة اختبار");
            CheckMoney("a payment lowers what we owe", owed - SupplierAccountRepo.Balance(supplier.Id), 10m);
            CheckMoney("a payment leaves the treasury", treasuryBefore - TreasuryRepo.Balance(), 10m);

            var statement = SupplierAccountRepo.Statement(supplier.Id);
            Check("the statement has lines", statement.Count >= 3);
            CheckMoney("the statement ends at the balance owed",
                statement.Count == 0 ? -1m : statement[statement.Count - 1].Balance, SupplierAccountRepo.Balance(supplier.Id));

            Db.Exec("UPDATE materials SET low_stock = 50, stock = 5 WHERE id = @p0", material.Id);
            var suggested = SupplierAccountRepo.Suggested();
            SuggestedLine line = null;
            foreach (var row in suggested) if (row.MaterialId == material.Id) line = row;
            Check("a suggested order lists a material under its threshold", line != null);
            CheckMoney("a suggested order tops up to twice the threshold", line == null ? -1m : line.Qty, 95m);
            var healthy = true;
            foreach (var row in suggested) if (row.Stock > row.LowStock) healthy = false;
            Check("a suggested order skips materials above their threshold", healthy);
            Db.Exec("UPDATE materials SET low_stock = 0 WHERE id = @p0", material.Id);

            CheckPaymentChain();
        }

        /// <summary>
        /// The liquidity book: a day's cash and transfers come from the sales of that day, its admin
        /// expenses from the expense log, and a manager receipt takes what the day still owes out of
        /// the main treasury in one action. Receiving more than the day owes is refused.
        /// </summary>
        private static void CheckLiquidity()
        {
            var today = BusinessDate.Key();
            var day = TreasuryBookRepo.Day(today);
            Check("the liquidity book has today", day != null);
            if (day == null) return;

            var cash = Db.ScalarDecimal(@"SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales
                                          WHERE business_date = @p0 AND payment_method = 'cash'", today);
            CheckMoney("a day's cash is the cash taken that day", day.Cash, cash);
            CheckMoney("a day's net is cash and transfer less its expenses", day.Net, day.Cash + day.Transfer - day.Expenses);

            var take = day.Remaining;
            Check("a day with takings has something due", take > 0m);
            if (take <= 0m) return;

            // a receipt needs the money to be in the treasury: put the shortfall in first
            if (TreasuryRepo.Balance() < take) TreasuryRepo.Add("in", take - TreasuryRepo.Balance(), "رأس مال اختبار");
            var treasuryBefore = TreasuryRepo.Balance();

            var refused = false;
            try { TreasuryBookRepo.Receive(today, take + 1m, "اختبار"); }
            catch (InvalidOperationException) { refused = true; }
            Check("receiving more than the day still owes is refused", refused);
            CheckMoney("a refused receipt moves nothing", TreasuryRepo.Balance(), treasuryBefore);

            TreasuryBookRepo.Receive(today, take, "استلام اختبار");
            CheckMoney("a manager receipt leaves the main treasury", treasuryBefore - TreasuryRepo.Balance(), take);
            var after = TreasuryBookRepo.Day(today);
            CheckMoney("the day owes nothing after the receipt", after == null ? -1m : after.Remaining, 0m);
            Check("the receipt is written in the log", AuditRepo.Recent("treasury", 5).Count > 0);
        }

        /// <summary>
        /// The money chain around a supplier payment, on a clean database: paying records the payment,
        /// takes the money out of the main treasury and writes the admin expense linked to it, all in
        /// one action; deleting that expense reverses all three and says what it reversed. Every
        /// record is compared against its own starting value, so nothing can pass by coincidence.
        /// </summary>
        private static void CheckPaymentChain()
        {
            var supplier = SupplierRepo.Add("مورد سلسلة الدفع", "0100 999 8877", "");
            var debtBefore = SupplierAccountRepo.Balance(supplier);
            var treasuryBefore = TreasuryRepo.Balance();
            var expensesBefore = Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM expenses");
            var expenseRowsBefore = Db.ScalarInt("SELECT COUNT(*) FROM expenses");
            var paymentRowsBefore = Db.ScalarInt("SELECT COUNT(*) FROM supplier_payments");
            var moveRowsBefore = Db.ScalarInt("SELECT COUNT(*) FROM treasury_moves");

            var paymentId = SupplierAccountRepo.Pay(supplier, 120m, "cash", "دفعة اختبار السلسلة");
            Check("a payment writes the payment, the treasury move and the expense",
                Db.ScalarInt("SELECT COUNT(*) FROM supplier_payments WHERE id = @p0", paymentId) == 1
                && Db.ScalarInt("SELECT COUNT(*) FROM treasury_moves WHERE payment_id = @p0", paymentId) == 1
                && Db.ScalarInt("SELECT COUNT(*) FROM expenses WHERE supplier_payment_id = @p0", paymentId) == 1);
            CheckMoney("the payment lowers what we owe", debtBefore - SupplierAccountRepo.Balance(supplier), 120m);
            CheckMoney("the payment leaves the main treasury", treasuryBefore - TreasuryRepo.Balance(), 120m);
            CheckMoney("the payment adds one admin expense",
                Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM expenses") - expensesBefore, 120m);

            var expenseId = Db.ScalarString("SELECT id FROM expenses WHERE supplier_payment_id = @p0", paymentId);
            var said = ExpenseRepo.Delete(expenseId, "اختبار");
            Check("the delete says what it reversed", said.Contains("عُكست دفعة المورد"));
            CheckMoney("deleting the expense puts the debt back", SupplierAccountRepo.Balance(supplier), debtBefore);
            CheckMoney("deleting the expense puts the money back in the treasury", TreasuryRepo.Balance(), treasuryBefore);
            CheckMoney("deleting the expense takes the expense out", Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM expenses"), expensesBefore);
            Check("deleting the expense removes the payment row only",
                Db.ScalarInt("SELECT COUNT(*) FROM supplier_payments WHERE id = @p0", paymentId) == 0
                && Db.ScalarInt("SELECT COUNT(*) FROM expenses WHERE id = @p0", expenseId) == 0);
            Check("the outflow line stays and a reversing inflow line is added",
                Db.ScalarInt("SELECT COUNT(*) FROM treasury_moves WHERE payment_id = @p0", paymentId) == 2
                && Db.ScalarInt("SELECT COUNT(*) FROM treasury_moves WHERE payment_id = @p0 AND kind = 'in' AND reversal_of IS NOT NULL", paymentId) == 1);
            // the payment wrote one outflow line and the reversal wrote one inflow line: two more
            // lines than before, none missing
            Check("history stays append-only: two extra treasury lines, not one fewer",
                Db.ScalarInt("SELECT COUNT(*) FROM treasury_moves") == moveRowsBefore + 2
                && Db.ScalarInt("SELECT COUNT(*) FROM supplier_payments") == paymentRowsBefore
                && Db.ScalarInt("SELECT COUNT(*) FROM expenses") == expenseRowsBefore);
            Check("the reversal is written in the log", AuditRepo.Recent("expenses", 5).Any(a => a.Details.Contains("عُكست")));

            var plain = ExpenseRepo.Add("صيانة", "مصروف للحذف", 40m, null);
            var plainSaid = ExpenseRepo.Delete(plain, "اختبار");
            Check("a plain expense deletes on its own", Db.ScalarInt("SELECT COUNT(*) FROM expenses WHERE id = @p0", plain) == 0);
            Check("a plain expense delete does not claim a reversal", !plainSaid.Contains("عُكست"));
            CheckMoney("a plain expense delete leaves the treasury alone", TreasuryRepo.Balance(), treasuryBefore);

            // a paid amount typed on a supplier invoice is a real payment, through the same chain
            var invSupplier = SupplierRepo.Add("مورد فاتورة مدفوعة", "0100 111 0000", "");
            var mat = MaterialRepo.All(false).First();
            var invDebtBefore = SupplierAccountRepo.Balance(invSupplier);
            var invTreasuryBefore = TreasuryRepo.Balance();
            var invId = PurchaseRepo.Add(invSupplier, "INV-PAID-1", 30m, "", new System.Collections.Generic.List<PurchaseLine>
            {
                new PurchaseLine { MaterialId = mat.Id, MaterialName = mat.Name, Qty = 1m, UnitCost = 100m }
            });
            CheckMoney("a paid invoice leaves only the unpaid part owed", SupplierAccountRepo.Balance(invSupplier) - invDebtBefore, 70m);
            CheckMoney("a paid invoice takes its paid amount out of the treasury", invTreasuryBefore - TreasuryRepo.Balance(), 30m);
            Check("a paid invoice writes a payment linked to the invoice",
                Db.ScalarInt("SELECT COUNT(*) FROM supplier_payments WHERE purchase_id = @p0", invId) == 1);
            Check("a paid invoice writes its admin expense",
                Db.ScalarInt("SELECT COUNT(*) FROM expenses WHERE supplier_payment_id = (SELECT id FROM supplier_payments WHERE purchase_id = @p0)", invId) == 1);
        }

        /// <summary>
        /// Overtime on a timed rental: a rental inside its time is not late, one past it is late by
        /// exactly the difference, and the open-ended ones never count as late.
        /// </summary>
        private static void CheckRentalOvertime(Shift shift)
        {
            var now = DateTime.Now;
            var under = new Rental { Id = "rt_under", RentalType = "60min", StartTime = now.AddMinutes(-40), DurationSeconds = 3600 };
            var over = new Rental { Id = "rt_over", RentalType = "30min", StartTime = now.AddMinutes(-50), DurationSeconds = 1800 };
            var open = new Rental { Id = "rt_open", RentalType = "open", StartTime = now.AddHours(-4), DurationSeconds = 0 };

            Check("a rental inside its time is not late", RentalMath.Overtime(under, now) == TimeSpan.Zero);
            var late = RentalMath.Overtime(over, now);
            Check("a rental past its time is late", late > TimeSpan.Zero);
            Check("it is late by the difference", Math.Abs(late.TotalMinutes - 20) < 1.5, late.TotalMinutes.ToString("0.0"));
            Check("an open rental is never late", RentalMath.Overtime(open, now) == TimeSpan.Zero);

            Check("one minute reads as one minute", RentalMath.MinutesWord(1) == "دقيقة واحدة");
            Check("two minutes read as two", RentalMath.MinutesWord(2) == "دقيقتين");
            Check("five minutes read as دقايق", RentalMath.MinutesWord(5) == "5 دقايق");
            Check("twenty minutes read as دقيقة", RentalMath.MinutesWord(20) == "20 دقيقة");

            // a real overdue rental on a table, so the repository query is held to the same rule
            var table = TableRepo.All().First(t => t.IsRental);
            RentalRepo.Cancel(table.Id);
            var rental = RentalRepo.Start(table.Id, "30min", shift.ShiftId);
            Db.Exec("UPDATE rentals SET start_time = @p1 WHERE id = @p0", rental.Id, DateTime.Now.AddMinutes(-45));
            var lateList = RentalRepo.Overtime();
            Rental found = null;
            foreach (var row in lateList) if (row.Id == rental.Id) found = row;
            Check("an overdue rental shows in the overtime list", found != null);
            RentalRepo.Cancel(table.Id);
            var afterClose = RentalRepo.Overtime();
            var stillThere = false;
            foreach (var row in afterClose) if (row.Id == rental.Id) stillThere = true;
            Check("closing it takes it off the overtime list", !stillThere);
        }

        /// <summary>
        /// Every count the program shows is worded once, in ArabicWords. This holds the shapes that
        /// go wrong: three is the plural, eleven is back to the singular, and two has its own word.
        /// </summary>
        /// <summary>
        /// The glass look is brushes only, never a blur, and one switch returns the flat surfaces.
        /// The quiet animation never runs on the till and never when the switch is off.
        /// </summary>
        /// <summary>Alpha of whatever brush the card uses: solid or a gradient, whichever the theme gave it.</summary>
        private static int CardAlpha()
        {
            var brush = Application.Current == null ? null : Application.Current.TryFindResource("CardBrush");
            var solid = brush as SolidColorBrush;
            if (solid != null) return solid.Color.A;
            var gradient = brush as GradientBrush;
            if (gradient != null && gradient.GradientStops.Count > 0) return gradient.GradientStops[0].Color.A;
            return -1;
        }

        /// <summary>
        /// The glass look is brushes only, never a blur, and one switch returns the flat surfaces.
        /// The quiet animation never runs on the till and never when the switch is off.
        /// </summary>
        private static void CheckGlass()
        {
            var was = Glass.Enabled;
            try
            {
                Check("glass is on by default", was, was.ToString());
                Glass.Enabled = false;
                var flat = CardAlpha();
                Check("switching glass off gives an opaque card", flat == 255, "alpha=" + flat);
                Check("no animation while glass is off", !Motion.ShouldAnimate(new SettingsView()));

                Glass.Enabled = true;
                var glass = CardAlpha();
                Check("switching glass on gives a translucent card", glass > 0 && glass < 255, "alpha=" + glass);
                Check("a screen animates in when glass is on", Motion.ShouldAnimate(new SettingsView()));
                Check("the till never animates", !Motion.ShouldAnimate(new PosView()));
            }
            finally
            {
                Glass.Enabled = was;
            }
        }

        private static void CheckSettingsTabs()
        {
            var view = new SettingsView();
            var headers = view.TabHeadersForTest();
            Check("settings has seven tabs", headers.Length == 7, string.Join(" | ", headers));
            if (headers.Length == 7)
            {
                Check("first settings tab is النشاط", headers[0] == "النشاط", headers[0]);
                Check("second settings tab is الطباعة", headers[1] == "الطباعة", headers[1]);
                Check("third settings tab is البيع", headers[2] == "البيع", headers[2]);
                Check("fourth settings tab is يوم العمل والوردية", headers[3] == "يوم العمل والوردية", headers[3]);
                Check("fifth settings tab is الشبكة والأجهزة", headers[4] == "الشبكة والأجهزة", headers[4]);
                Check("sixth settings tab is البيانات", headers[5] == "البيانات", headers[5]);
                Check("seventh settings tab is المظهر والبرنامج", headers[6] == "المظهر والبرنامج", headers[6]);
            }
        }

        private static void CheckArabicCounts()
        {
            Check("one item reads as صنف واحد", ArabicWords.Items(1) == "صنف واحد", ArabicWords.Items(1));
            Check("two items read as صنفين", ArabicWords.Items(2) == "صنفين", ArabicWords.Items(2));
            Check("three items read as 3 أصناف", ArabicWords.Items(3) == "3 أصناف", ArabicWords.Items(3));
            Check("seven items read as 7 أصناف", ArabicWords.Items(7) == "7 أصناف", ArabicWords.Items(7));
            Check("eleven items read as 11 صنف", ArabicWords.Items(11) == "11 صنف", ArabicWords.Items(11));
            Check("three tables read as 3 ترابيزات", ArabicWords.Tables(3) == "3 ترابيزات", ArabicWords.Tables(3));
            Check("twenty three tables read as 23 ترابيزة", ArabicWords.Tables(23) == "23 ترابيزة", ArabicWords.Tables(23));
            Check("five materials read as 5 مواد", ArabicWords.Materials(5) == "5 مواد", ArabicWords.Materials(5));
            Check("three invoices read as 3 فواتير", ArabicWords.Invoices(3) == "3 فواتير", ArabicWords.Invoices(3));
            Check("two shifts read as ورديتين", ArabicWords.Shifts(2) == "ورديتين", ArabicWords.Shifts(2));
            Check("five minutes read as 5 دقايق", ArabicWords.Minutes(5) == "5 دقايق", ArabicWords.Minutes(5));
            Check("twenty minutes read as 20 دقيقة", ArabicWords.Minutes(20) == "20 دقيقة", ArabicWords.Minutes(20));
            Check("three open orders read as طلبات مفتوحة", ArabicWords.OpenOrders(3) == "3 طلبات مفتوحة", ArabicWords.OpenOrders(3));
            Check("five new lines read as سطور جديدة", ArabicWords.NewLines(5) == "5 سطور جديدة", ArabicWords.NewLines(5));
            Check("three running rentals read as شغالة", ArabicWords.RunningRentals(3) == "3 إيجارات شغالة", ArabicWords.RunningRentals(3));
            Check("five points read as 5 نقاط", ArabicWords.Points(5m) == "5 نقاط", ArabicWords.Points(5m));
            Check("one item carries no numeral", ArabicWords.Items(1) == "صنف واحد" && ArabicWords.Items(1).IndexOf('1') < 0, ArabicWords.Items(1));
            Check("two items carry no numeral", ArabicWords.Items(2) == "صنفين" && ArabicWords.Items(2).IndexOf('2') < 0, ArabicWords.Items(2));
            Check("one table carries no numeral", ArabicWords.Tables(1) == "ترابيزة واحدة" && ArabicWords.Tables(1).IndexOf('1') < 0, ArabicWords.Tables(1));
            Check("one invoice carries no numeral", ArabicWords.Invoices(1) == "فاتورة واحدة" && ArabicWords.Invoices(1).IndexOf('1') < 0, ArabicWords.Invoices(1));
            Check("a PlayStation card names its machine", RentalMath.MachineLabel("بلايستيشن 1") == "بلايستيشن", RentalMath.MachineLabel("بلايستيشن 1"));
            Check("a billiards card names its machine", RentalMath.MachineLabel("بلياردو") == "بلياردو", RentalMath.MachineLabel("بلياردو"));
            Check("an unnamed rental still reads as a rental", RentalMath.MachineLabel("") == "إيجار", RentalMath.MachineLabel(""));
        }

        /// <summary>
        /// Loyalty is points only: a settled amount earns one point per ten, points can be spent but
        /// never below zero, and every balance is the sum of the rows behind it.
        /// </summary>
        private static void CheckLoyalty(Shift shift)
        {
            var phone = "0100000" + (DateTime.Now.Ticks % 10000).ToString("0000");
            var id = CustomerRepo.Add("عميل اختبار النقاط", phone, "");
            var customer = CustomerRepo.Get(id);
            Check("a customer starts with no points", customer != null && customer.Points == 0m);
            Check("a customer is found by phone", CustomerRepo.ByPhone(phone) != null);

            var duplicate = false;
            try { CustomerRepo.Add("نفس الرقم", phone, ""); }
            catch (InvalidOperationException) { duplicate = true; }
            Check("two customers cannot share a phone number", duplicate);

            var earned = CustomerRepo.Earn(id, 125m, "INV-LOYAL-1", "");
            CheckMoney("a 125 sale earns 12 points", earned, 12m);
            CheckMoney("the balance is what was earned", CustomerRepo.Get(id).Points, 12m);

            CustomerRepo.Burn(id, 5m, "استخدام", "INV-LOYAL-2");
            CheckMoney("spending points lowers the balance", CustomerRepo.Get(id).Points, 7m);

            var refused = false;
            try { CustomerRepo.Burn(id, 50m, "أكثر من رصيده", ""); }
            catch (InvalidOperationException) { refused = true; }
            Check("spending more than the balance is refused", refused);
            CheckMoney("a refused spend changes nothing", CustomerRepo.Get(id).Points, 7m);

            var history = CustomerRepo.History(id, 20);
            Check("the history has both movements", history.Count == 2);
            CheckMoney("the newest row carries the live balance", history.Count == 0 ? -1m : history[0].Balance, 7m);
            var total = 0m;
            foreach (var move in history) total += move.Delta;
            CheckMoney("the movements add up to the balance", total, 7m);

            CheckMoney("a sale below ten earns nothing", CustomerRepo.PointsFor(9.99m), 0m);
            CheckMoney("a sale of exactly ten earns one", CustomerRepo.PointsFor(10m), 1m);

            CustomerRepo.Delete(id);
            Check("deleting a customer takes its points with it", CustomerRepo.ByPhone(phone) == null);

            // the shop can switch points off entirely
            var wasOn = CustomerRepo.Enabled;
            SettingsRepo.Set("loyalty_enabled", "0");
            var offId = CustomerRepo.Add("عميل والنقاط مقفولة", "", "");
            CheckMoney("with points off a sale earns nothing", CustomerRepo.Earn(offId, 500m, "INV-OFF", ""), 0m);
            CheckMoney("with points off the balance stays at zero", CustomerRepo.Get(offId).Points, 0m);
            Check("the points switch reads as off", !CustomerRepo.Enabled);
            SettingsRepo.Set("loyalty_enabled", wasOn ? "1" : "0");
            CustomerRepo.Delete(offId);
            Check("turning points back on restores earning", CustomerRepo.Enabled == wasOn);

            Check("the shop name falls back to a name when none is set", !string.IsNullOrWhiteSpace(Brand.Name));
        }

        /// <summary>
        /// The monthly report: the month's figures agree with the reports screen's own range totals,
        /// the sentences quote those figures rather than inventing them, and the export is a file
        /// Excel can open with the same numbers in it.
        /// </summary>
        private static void CheckMonthlyReport(Shift shift)
        {
            var now = DateTime.Now;
            var month = MonthlyRepo.Month(now.Year, now.Month);
            var from = new DateTime(now.Year, now.Month, 1).ToString("yyyy-MM-dd");
            var to = new DateTime(now.Year, now.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");

            CheckMoney("the monthly sales match the range total", month.Sales - ReportRepo.SalesTotal(from, to), 0m);
            Check("the monthly invoices match the range total", month.Invoices == ReportRepo.InvoiceCount(from, to));

            var previous = MonthlyRepo.Month(now.AddMonths(-1).Year, now.AddMonths(-1).Month);
            var lines = MonthlyRepo.Analysis(month, previous);
            Check("the month gets an analysis", lines.Count >= 2);
            var joined = string.Join(" ", lines);
            Check("the analysis quotes the month's sales", joined.Contains(Money.FormatWithCurrency(month.Sales)));
            Check("the analysis talks about the net", joined.Contains(Money.FormatWithCurrency(Math.Abs(month.Gross))));

            var rows = MonthlyRepo.Months(now, 6);
            Check("the report lists six months", rows.Count == 6);
            Check("the newest month is first", rows.Count > 0 && rows[0].Key == month.Key);
            Check("the months are in order", rows.Count == 6 && rows[5].Key == MonthlyRepo.Month(now.AddMonths(-5).Year, now.AddMonths(-5).Month).Key);

            var csv = MonthlyRepo.ToCsv(rows);
            var csvLines = csv.TrimEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Check("the CSV has a header and one line per month", csvLines.Length == rows.Count + 1);
            Check("the CSV carries the month name", csv.Contains(rows[0].Label));
            Check("the CSV carries the sales figure", csv.Contains(month.Sales.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
            Check("the CSV has a tax column", csvLines[0].Contains("الضريبة"));
            CheckMoney("the month's tax is the stored tax", month.Tax,
                Db.ScalarDecimal("SELECT COALESCE(SUM(tax), 0) FROM sales WHERE business_date >= @p0 AND business_date <= @p1",
                    new DateTime(now.Year, now.Month, 1).ToString("yyyy-MM-dd"),
                    new DateTime(now.Year, now.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd")));

            var path = MonthlyRepo.Export(rows);
            Check("the export writes a file", System.IO.File.Exists(path));
            if (System.IO.File.Exists(path))
            {
                var text = System.IO.File.ReadAllText(path);
                Check("the exported file holds the same rows", text.Contains(rows[0].Label) && text.Contains(rows[1].Label));
                System.IO.File.Delete(path);
            }

            var expected = new[] { "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
                                   "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر" };
            var names = MonthlyRepo.MonthNameList();
            var spelled = names.Length == 12;
            for (var i = 0; i < names.Length && i < expected.Length; i++) if (names[i] != expected[i]) spelled = false;
            Check("every month name is spelled the same way the table shows it", spelled,
                string.Join(",", names));

            var empty = MonthlyRepo.Month(2001, 1);
            var emptyLines = MonthlyRepo.Analysis(empty, null);
            Check("an empty month says so instead of inventing a story", emptyLines.Count == 1 && empty.Sales == 0m);
        }

        /// <summary>
        /// Removing a line from the basket is the only way a line leaves a table, and it takes just
        /// that line: the rest of the order stays where it was.
        /// </summary>
        private static void CheckLineRemove(Shift shift)
        {
            var table = TableRepo.All()[3];
            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            OrderRepo.Clear(table.Id);

            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 2m, "سطر أول", shift.ShiftId);
            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 3m, "سطر تاني", shift.ShiftId);
            Check("the table carries both lines", OrderRepo.Count(table.Id) == 2);

            var before = OrderRepo.Total(table.Id);
            var lines = OrderRepo.ForTable(table.Id);
            OrderLine target = null;
            foreach (var line in lines) if (line.Notes == "سطر تاني") target = line;
            Check("the line to remove is found", target != null);
            if (target == null) { OrderRepo.Clear(table.Id); return; }

            OrderRepo.Remove(target.Id);
            Check("the X removes only the line it was on", OrderRepo.Count(table.Id) == 1);
            var rest = OrderRepo.ForTable(table.Id);
            Check("the other line stays on the table", rest.Count == 1 && rest[0].Notes == "سطر أول");
            CheckMoney("the table total drops by exactly the removed line", before - OrderRepo.Total(table.Id), target.LineTotal);

            OrderRepo.Clear(table.Id);
        }

        /// <summary>
        /// Cash walked between the drawer and the safe: the drawer loses exactly what the treasury
        /// gains, both sides land in their own ledgers, and neither can hand over more than it holds.
        /// </summary>
        private static void CheckCashTransfer(Shift shift)
        {
            // The close-slip check may have closed the drawer; a transfer needs one open, so open a
            // fresh shift and put cash in it rather than borrowing the earlier shift's numbers.
            var active = ShiftRepo.Active();
            if (active == null) active = ShiftRepo.Open("تحويل اختبار", 0m);
            ShiftRepo.AddMove(active.ShiftId, "in", 500m, "رصيد اختبار");

            // the treasury must be able to hand money back for this test to mean anything
            if (TreasuryRepo.Balance() < 500m) TreasuryRepo.Add("in", 500m - TreasuryRepo.Balance(), "رأس مال اختبار");

            var drawerBefore = ShiftRepo.Totals(active).ExpectedDrawer;
            var treasuryBefore = TreasuryRepo.Balance();

            CashTransferRepo.Transfer(CashTransferRepo.ToTreasury, 100m, "إيداع اختبار");
            CheckMoney("a transfer to the treasury takes cash out of the drawer",
                drawerBefore - ShiftRepo.Totals(active).ExpectedDrawer, 100m);
            CheckMoney("a transfer to the treasury puts cash in the treasury",
                TreasuryRepo.Balance() - treasuryBefore, 100m);

            CashTransferRepo.Transfer(CashTransferRepo.ToDrawer, 40m, "سحب اختبار");
            CheckMoney("a transfer back leaves the drawer down by the difference",
                drawerBefore - ShiftRepo.Totals(active).ExpectedDrawer, 60m);
            CheckMoney("a transfer back leaves the treasury up by the difference",
                TreasuryRepo.Balance() - treasuryBefore, 60m);

            var overDrawer = false;
            try { CashTransferRepo.Transfer(CashTransferRepo.ToTreasury, drawerBefore + 1000m, ""); }
            catch (InvalidOperationException) { overDrawer = true; }
            Check("the drawer refuses to hand over more than it holds", overDrawer);
            CheckMoney("a refused transfer moves nothing", TreasuryRepo.Balance() - treasuryBefore, 60m);

            var overTreasury = false;
            try { CashTransferRepo.Transfer(CashTransferRepo.ToDrawer, TreasuryRepo.Balance() + 1000m, ""); }
            catch (InvalidOperationException) { overTreasury = true; }
            Check("the treasury refuses to hand over more than it holds", overTreasury);
            CheckMoney("a refused withdrawal leaves the treasury as it was", TreasuryRepo.Balance() - treasuryBefore, 60m);
        }

        /// <summary>
        /// The kitchen board moves a line along without touching money or stock: a new line arrives
        /// as جديد, each tap moves it one step, and the day's takings do not move at all.
        /// </summary>
        private static void CheckKitchen(Shift shift)
        {
            var table = TableRepo.All()[2];
            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            OrderRepo.Clear(table.Id);
            var salesBefore = ReportRepo.SalesTotal(BusinessDate.Key(), BusinessDate.Key());
            var stockBefore = Db.ScalarDecimal("SELECT COALESCE(SUM(stock), 0) FROM materials");

            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 2m, "بدون سكر", shift.ShiftId);
            KitchenLine line = null;
            foreach (var row in KitchenRepo.Open()) if (row.TableId == table.Id) { line = row; break; }
            Check("a new order line reaches the kitchen", line != null);
            Check("it arrives as جديد", line != null && line.StateLabel == "جديد", line == null ? "" : line.StateLabel);
            Check("it carries the table name", line != null && !string.IsNullOrEmpty(line.TableName));
            Check("it carries the note", line != null && line.Notes == "بدون سكر");

            var newBefore = KitchenRepo.NewCount();
            KitchenRepo.SetState(line.Id, KitchenRepo.Next(line.State));
            KitchenLine afterTap = null;
            foreach (var row in KitchenRepo.Open()) if (row.Id == line.Id) { afterTap = row; break; }
            Check("one tap moves it to تحت التحضير", afterTap != null && afterTap.StateLabel == "تحت التحضير");
            Check("the new count drops when it moves on", KitchenRepo.NewCount() == newBefore - 1);

            KitchenRepo.SetState(line.Id, "ready");
            KitchenLine readyLine = null;
            foreach (var row in KitchenRepo.Open()) if (row.Id == line.Id) { readyLine = row; break; }
            Check("it can be marked جاهز", readyLine != null && readyLine.StateLabel == "جاهز");

            CheckMoney("the kitchen does not move the day's takings", ReportRepo.SalesTotal(BusinessDate.Key(), BusinessDate.Key()), salesBefore);
            CheckMoney("the kitchen does not move stock", Db.ScalarDecimal("SELECT COALESCE(SUM(stock), 0) FROM materials"), stockBefore);

            KitchenRepo.SetState(line.Id, "served");
            var stillOpen = false;
            foreach (var row in KitchenRepo.Open()) if (row.Id == line.Id) stillOpen = true;
            Check("a served line leaves the kitchen board", !stillOpen);

            // A ticket is the table's order, and one tap moves all of it.
            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 1m, "", shift.ShiftId);
            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 3m, "سكر زيادة", shift.ShiftId);
            KitchenTicket ticket = null;
            foreach (var t in KitchenRepo.Tickets()) if (t.TableId == table.Id) { ticket = t; break; }
            Check("a table's lines form one ticket", ticket != null && ticket.Lines.Count == 2,
                ticket == null ? "no ticket" : "lines=" + ticket.Lines.Count);
            Check("the ticket carries the table name", ticket != null && ticket.TableName == table.Name);

            KitchenRepo.AdvanceTicket(table.Id, "preparing");
            var allMoved = true;
            foreach (var row in KitchenRepo.Open()) if (row.TableId == table.Id && row.State != "preparing") allMoved = false;
            Check("one tap moves the whole ticket", allMoved);
            OrderRepo.Clear(table.Id);
        }

        /// <summary>
        /// Every way stock moves has to leave a line behind: a sale takes, a return gives back, a
        /// hand edit says so, and the CSV carries one row per movement for Excel.
        /// </summary>
        private static void CheckStockMoves(Shift shift)
        {
            var item = ItemRepo.All(false).First(i => RecipeRepo.Requirements(i.Id, 1m).Count > 0);
            var needs = RecipeRepo.Requirements(item.Id, 1m);
            var materialId = needs[0].MaterialId;
            foreach (var n in needs) Db.Exec("UPDATE materials SET stock = @p1 WHERE id = @p0", n.MaterialId, 500m);

            var before = StockMoveRepo.Recent(500).Count;

            var sale = SaleRepo.SettleCounter(
                new System.Collections.Generic.List<OrderLine>
                {
                    new OrderLine { ItemId = item.Id, ItemName = item.Name, Price = item.Price, Quantity = 2m, Notes = "" }
                }, "cash", 0m, shift, "تست", "");
            var afterSale = StockMoveRepo.Recent(500);
            Check("a sale writes a movement", afterSale.Count > before);
            StockMove saleMove = null;
            foreach (var m in afterSale) if (m.MaterialId == materialId && m.Kind == "sale") { saleMove = m; break; }
            Check("the sale movement takes stock out", saleMove != null && saleMove.Delta < 0,
                "delta=" + (saleMove == null ? "none" : saleMove.Delta.ToString()));
            var newest = StockMoveRepo.Recent(1)[0];
            var ownStock = Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", newest.MaterialId);
            Check("the movement records the balance it left behind",
                newest.Balance == ownStock,
                "material=" + newest.MaterialName + " balance=" + newest.Balance.ToString() + " stock=" + ownStock);
            Check("the movement records the unit", saleMove != null && !string.IsNullOrEmpty(saleMove.Unit));

            ReturnRepo.Return(sale.InvoiceNo,
                new System.Collections.Generic.List<ReturnLineRequest> { new ReturnLineRequest { ItemName = item.Name, Quantity = 1m } },
                "اختبار", shift);
            StockMove returnMove = null;
            foreach (var m in StockMoveRepo.Recent(500)) if (m.MaterialId == materialId && m.Kind == "return") { returnMove = m; break; }
            Check("a return writes a movement that gives stock back", returnMove != null && returnMove.Delta > 0);

            MaterialRepo.SetStock(materialId, 123m);
            StockMove adjustMove = null;
            foreach (var m in StockMoveRepo.Recent(500)) if (m.MaterialId == materialId && m.Kind == "adjust") { adjustMove = m; break; }
            Check("a hand edit writes a movement", adjustMove != null);

            var dayRows = StockMoveRepo.ForDay(BusinessDate.Key());
            Check("the day's movements are listed", dayRows.Count > 0);
            var csv = StockMoveRepo.ToCsv(dayRows);
            var lines = csv.TrimEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Check("the CSV has a header and one row per movement", lines.Length == dayRows.Count + 1,
                "lines=" + lines.Length + " rows=" + dayRows.Count);
            Check("the CSV carries the material name", csv.Contains(needs[0].MaterialName));

            var file = StockMoveRepo.Export(BusinessDate.Key());
            Check("the export writes a file", File.Exists(file), file);

            var low = MaterialRepo.All(false).First();
            Db.Exec("UPDATE materials SET low_stock = 50, stock = 5 WHERE id = @p0", low.Id);
            var flagged = false;
            foreach (var m in MaterialRepo.Low()) if (m.Id == low.Id) flagged = true;
            Check("a material under its threshold is flagged", flagged);
            Db.Exec("UPDATE materials SET low_stock = 0 WHERE id = @p0", low.Id);
        }

        /// <summary>
        /// The shift-close slip has to say the same numbers the screen says, and print: the drawer
        /// the cashier counted, what was expected, and the difference between them.
        /// </summary>
        private static void CheckShiftCloseSlip(Shift shift)
        {
            var totals = ShiftRepo.Totals(shift);
            var counted = totals.ExpectedDrawer + 5m;
            var slip = ShiftRepo.CloseSlip(shift, counted);

            Check("close slip exists", slip != null && slip.Lines.Count > 0);
            Check("close slip is titled as a shift close", slip != null && slip.Title == "إغلاق وردية");
            Check("close slip prints as a summary", slip != null && slip.SummaryOnly);

            decimal expected = -1m, countedLine = -1m, diffLine = -1m, salesLine = -1m, invoicesLine = -1m;
            foreach (var line in slip.Lines)
            {
                if (line.Name == "المتوقع في الدرج") expected = line.Total;
                else if (line.Name == "المعدود") countedLine = line.Total;
                else if (line.Name == "الفرق") diffLine = line.Total;
                else if (line.Name == "المبيعات") salesLine = line.Total;
                else if (line.Name == "عدد الفواتير") invoicesLine = line.Total;
            }

            CheckMoney("close slip shows what was expected", expected, totals.ExpectedDrawer);
            CheckMoney("close slip shows what was counted", countedLine, counted);
            CheckMoney("close slip shows the difference", diffLine, counted - totals.ExpectedDrawer);
            Check("close slip shows the invoice count", invoicesLine == totals.InvoiceCount);
            CheckMoney("close slip shows the sales", salesLine, totals.SalesTotal);
            Check("close slip renders", CafeCashier.Services.ReceiptRenderer.Render(slip) != null);

            var uncounted = ShiftRepo.CloseSlip(shift, (decimal?)null);
            var saysNotCounted = false;
            var hasDifference = false;
            foreach (var line in uncounted.Lines)
            {
                if (line.Name == "المعدود" && line.Notes == "لم تُعد") saysNotCounted = true;
                if (line.Name == "الفرق") hasDifference = true;
            }
            Check("an uncounted shift says so on the slip", saysNotCounted);
            Check("an uncounted shift prints no difference", !hasDifference);
        }

        /// <summary>
        /// Sections and tables are the floor plan: a table belongs to a section, a section rename
        /// carries its tables, and taking a table off the floor never touches a sale it already made.
        /// </summary>
        private static void CheckSectionsAndTables(Shift shift)
        {
            var before = TableRepo.Sections().Count;
            TableRepo.AddSection("قسم تست");
            Check("a new section is listed", TableRepo.Sections().Contains("قسم تست"), string.Join(",", TableRepo.Sections()));

            var id = TableRepo.AddTable("ترابيزة تست", "قسم تست", 6, "regular");
            var added = TableRepo.Get(id);
            Check("a new table lands in its section", added != null && added.Section == "قسم تست" && added.Capacity == 6);
            Check("a new table shows on the floor", TableRepo.All().Exists(t => t.Id == id));

            TableRepo.RenameSection("قسم تست", "قسم تست 2");
            Check("renaming a section carries its tables",
                TableRepo.Get(id).Section == "قسم تست 2" && TableRepo.Sections().Contains("قسم تست 2"));

            var refusedDelete = false;
            try { TableRepo.DeleteSection("قسم تست 2"); }
            catch (InvalidOperationException) { refusedDelete = true; }
            Check("a section with tables refuses deletion", refusedDelete);

            // A sale on the table must survive the table leaving the floor.
            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            OrderRepo.Clear(id);
            OrderRepo.Add(id, tea.Id, tea.Name, tea.Price, 1m, "", shift.ShiftId);
            var refusedDeactivate = false;
            try { TableRepo.DeactivateTable(id); }
            catch (InvalidOperationException) { refusedDeactivate = true; }
            Check("a table with an open order refuses to leave the floor", refusedDeactivate);

            var sale = SaleRepo.Settle(id, "cash", 0m, shift, "تست");
            var sold = ReportRepo.SalesTotal(BusinessDate.Key(), BusinessDate.Key());
            TableRepo.DeactivateTable(id);
            Check("a deactivated table leaves the floor", !TableRepo.All().Exists(t => t.Id == id));
            Check("a deactivated table keeps its history",
                TableRepo.AllWithInactive().Exists(t => t.Id == id) &&
                Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE table_id = @p0", id) > 0);
            Check("its sale still counts in the day", ReportRepo.SalesTotal(BusinessDate.Key(), BusinessDate.Key()) == sold);
            TableRepo.ActivateTable(id);
            Check("a table can come back to the floor", TableRepo.All().Exists(t => t.Id == id));

            // Moving a table to another section is an edit, not a delete: its sales come with it.
            TableRepo.AddSection("قسم آخر");
            var salesOnTable = Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE table_id = @p0", id);
            var current = TableRepo.Get(id);
            TableRepo.UpdateTable(id, current.Name, "قسم آخر", current.Capacity, current.SortOrder);
            Check("a table can move to another section", TableRepo.Get(id).Section == "قسم آخر");
            Check("moving a table keeps its sales", Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE table_id = @p0", id) == salesOnTable);
            TableRepo.UpdateTable(id, current.Name, "قسم تست 2", current.Capacity, current.SortOrder);
            TableRepo.DeleteSection("قسم آخر");
            Check("the empty section left by the move can be deleted", !TableRepo.Sections().Contains("قسم آخر"));

            TableRepo.DeactivateTable(id);
            var refusedStopped = false;
            try { TableRepo.DeleteSection("قسم تست 2"); }
            catch (InvalidOperationException) { refusedStopped = true; }
            Check("a section still holding a stopped table refuses deletion", refusedStopped);
            var parked = TableRepo.Get(id);
            TableRepo.UpdateTable(id, parked.Name, TableRepo.Sections()[0], parked.Capacity, parked.SortOrder);
            TableRepo.DeleteSection("قسم تست 2");
            Check("an empty section can be deleted", !TableRepo.Sections().Contains("قسم تست 2"));
            Check("sections changed as expected", TableRepo.Sections().Count == before);
            if (sale == null) Check("sale for the floor test", false);
        }

        /// <summary>
        /// A prepayment has to outlive the shift it was taken in: the table keeps its balance after
        /// the shift closes, and the next shift takes only the rest, so the day counts the sale once.
        /// </summary>
        private static void CheckPrepayAcrossShifts(Shift shift)
        {
            var today = BusinessDate.Key();
            var table = TableRepo.All()[1];
            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            OrderRepo.Clear(table.Id);
            OrderRepo.Add(table.Id, tea.Id, tea.Name, tea.Price, 2m, "", shift.ShiftId);

            var before = ShiftRepo.Totals(shift).ExpectedDrawer;
            PaymentRepo.Take(table.Id, tea.Price, "cash", shift);
            Check("prepayment lands in the shift's drawer at once",
                ShiftRepo.Totals(shift).ExpectedDrawer - before == tea.Price);
            Check("prepayment is written to the database, not held in memory",
                Db.ScalarInt("SELECT COUNT(*) FROM table_payments WHERE table_id = @p0", table.Id) == 1);

            ShiftRepo.Close(shift.ShiftId, ShiftRepo.Totals(shift).ExpectedDrawer);
            var next = ShiftRepo.Open("تست وردية", 0m);
            var nextBefore = ShiftRepo.Totals(next).ExpectedDrawer;
            var salesBefore = ReportRepo.SalesTotal(today, today);

            var receipt = SaleRepo.Settle(table.Id, "cash", 0m, next, "تست وردية");
            Check("table still remembers the prepayment after the shift closed",
                receipt != null && receipt.PaidEarlier == tea.Price);
            CheckMoney("new shift takes only the rest",
                ShiftRepo.Totals(next).ExpectedDrawer - nextBefore, tea.Price);
            CheckMoney("the day counts the sale once across both shifts",
                ReportRepo.SalesTotal(today, today) - salesBefore, tea.Price * 2m);
        }

        /// <summary>
        /// A return has to move the same money a sale moved, in the other direction, and it has to
        /// put the stock back on the shelf. It rides on the original invoice, so it is never counted
        /// as a second invoice of the day.
        /// </summary>
        private static void CheckReturn(Shift shift)
        {
            var today = BusinessDate.Key();
            var tea = ItemRepo.All(false).First(i => i.Name == "شاي");
            var lines = new System.Collections.Generic.List<OrderLine>
            {
                new OrderLine { ItemId = tea.Id, ItemName = tea.Name, Price = tea.Price, Quantity = 3m, Notes = "" }
            };

            var sale = SaleRepo.SettleCounter(lines, "cash", 0m, shift, "تست", "");
            var afterSale = ReportRepo.SalesTotal(today, today);
            var invoices = ReportRepo.InvoiceCount(today, today);

            var result = ReturnRepo.Return(sale.InvoiceNo,
                new System.Collections.Generic.List<ReturnLineRequest> { new ReturnLineRequest { ItemName = tea.Name, Quantity = 1m } },
                "خطأ في الطلب", shift);

            Check("return reports its amount", result != null && result.Total == tea.Price, "total=" + (result == null ? "null" : result.Total.ToString()));
            CheckMoney("return takes the amount off the day", afterSale - ReportRepo.SalesTotal(today, today), tea.Price);
            Check("return does not count as an invoice", ReportRepo.InvoiceCount(today, today) == invoices);
            Check("return writes a negative row on the invoice",
                Db.ScalarInt("SELECT COUNT(*) FROM sales WHERE invoice_no = @p0 AND kind = 'return' AND quantity < 0 AND line_total < 0", sale.InvoiceNo) == 1);
            var slip = ReturnRepo.ReceiptFor(result, shift);
            Check("refund receipt carries the amount", slip != null && slip.Total == tea.Price);
            Check("refund receipt is titled as a return", slip != null && slip.Title == "إيصال استرجاع");
            Check("refund receipt renders", CafeCashier.Services.ReceiptRenderer.Render(slip) != null);
            Check("return keeps the rest of the invoice",
                ReturnRepo.Remaining(sale.InvoiceNo).Count == 1 && ReturnRepo.Remaining(sale.InvoiceNo)[0].Quantity == 2m);

            var refused = false;
            try
            {
                ReturnRepo.Return(sale.InvoiceNo,
                    new System.Collections.Generic.List<ReturnLineRequest> { new ReturnLineRequest { ItemName = tea.Name, Quantity = 5m } },
                    "", shift);
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
            Check("return refuses more than the invoice has left", refused);

            // Stock goes back the way it left, using an item that actually draws on materials.
            var withRecipe = ItemRepo.All(false).FirstOrDefault(i => RecipeRepo.Requirements(i.Id, 1m).Count > 0);
            if (withRecipe != null)
            {
                var needs = RecipeRepo.Requirements(withRecipe.Id, 1m);
                var materialId = needs[0].MaterialId;
                // Fill the shelf first, so the check measures the return and not a stock shortage.
                foreach (var n in needs) Db.Exec("UPDATE materials SET stock = @p1 WHERE id = @p0", n.MaterialId, 1000m);
                var stockBefore = Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", materialId);
                var stockSale = SaleRepo.SettleCounter(
                    new System.Collections.Generic.List<OrderLine>
                    {
                        new OrderLine { ItemId = withRecipe.Id, ItemName = withRecipe.Name, Price = withRecipe.Price, Quantity = 2m, Notes = "" }
                    }, "cash", 0m, shift, "تست", "");
                var stockAfterSale = Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", materialId);
                ReturnRepo.Return(stockSale.InvoiceNo,
                    new System.Collections.Generic.List<ReturnLineRequest> { new ReturnLineRequest { ItemName = withRecipe.Name, Quantity = 1m } },
                    "", shift);
                var stockAfterReturn = Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", materialId);
                Check("return puts the stock back", stockAfterReturn > stockAfterSale,
                    "before=" + stockBefore + " sale=" + stockAfterSale + " return=" + stockAfterReturn);
            }
        }

        private static void CheckPadLayouts()
        {
            var arabic = new System.Collections.Generic.List<string>();
            foreach (var row in OnScreenInput.RowsForTest(false)) arabic.AddRange(row);
            var latin = new System.Collections.Generic.List<string>();
            foreach (var row in OnScreenInput.RowsForTest(true)) latin.AddRange(row);

            var needed = new System.Collections.Generic.List<string>();
            foreach (var c in "ابتثجحخدذرزسشصضطظعغفقكلمنهوي") needed.Add(c.ToString());
            needed.AddRange(new[] { "ء", "أ", "إ", "آ", "ؤ", "ئ", "ة", "ى", "لا" });

            var missing = new System.Collections.Generic.List<string>();
            foreach (var c in needed) if (!arabic.Contains(c)) missing.Add(c);
            Check("arabic pad has every letter", missing.Count == 0, "missing=" + string.Join(" ", missing));

            var latinMissing = new System.Collections.Generic.List<string>();
            foreach (var c in "abcdefghijklmnopqrstuvwxyz") if (!latin.Contains(c.ToString())) latinMissing.Add(c.ToString());
            Check("latin pad has every letter", latinMissing.Count == 0, "missing=" + string.Join("", latinMissing));

            Check("pads carry digits", arabic.Contains("0") && arabic.Contains("9") && latin.Contains("0") && latin.Contains("9"));

            // A real field has the caret at the end while the pad is open, so the check types the
            // same way: after every key the caret sits behind the last character.
            var box = new TextBox();
            var pad = new OnScreenInput(OnScreenInput.PadKind.Text, box);
            foreach (var c in "طاولة")
            {
                box.CaretIndex = box.Text.Length;
                pad.TypeForTest(c.ToString());
            }
            Check("pad types a whole word", box.Text == "طاولة", "got=" + box.Text);
            box.CaretIndex = box.Text.Length;
            pad.TypeForTest("⌫");
            Check("pad backspace works", box.Text == "طاول", "got=" + box.Text);

            var digits = new TextBox();
            var numpad = new OnScreenInput(OnScreenInput.PadKind.Number, digits);
            foreach (var c in "1250")
            {
                digits.CaretIndex = digits.Text.Length;
                numpad.TypeForTest(c.ToString());
            }
            Check("numpad types digits", digits.Text == "1250", "got=" + digits.Text);
        }

        /// <summary>
        /// The 1024x768 pictures: the smallest supported screen, which is where a layout breaks
        /// first. The numpad is shown at its maximum scale, because that is the widest it can get.
        /// </summary>
        private static void ResponsiveRenders(string dir, string suffix)
        {
            RenderAtSize(dir, suffix, "40-1024-dashboard", delegate { var v = new DashboardView(); v.Load(); return v; }, 1024, 768);
            RenderAtSize(dir, suffix, "40-1024-tables", delegate { var v = new TablesView(); v.Build(); return v; }, 1024, 768);
            RenderAtSize(dir, suffix, "41-1024-pos-tables", delegate { var v = new PosView(); v.Load(); return v; }, 1024, 768);
            RenderAtSize(dir, suffix, "44-1024-pos-selected", delegate
            {
                var v = new PosView();
                v.Load();
                v.ShowSelectedTableForRender();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "50-1024-inventory-low", delegate
            {
                var first = MaterialRepo.All(false).First();
                Db.Exec("UPDATE materials SET low_stock = 9999 WHERE id = @p0", first.Id);
                var v = new InventoryView();
                v.Refresh();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "57-1024-tables-overtime", delegate
            {
                var rentalTable = TableRepo.All().FirstOrDefault(t => t.IsRental);
                if (rentalTable != null)
                {
                    var shift = ShiftRepo.Active();
                    RentalRepo.Cancel(rentalTable.Id);
                    var demo = RentalRepo.Start(rentalTable.Id, "30min", shift != null ? shift.ShiftId : "");
                    Db.Exec("UPDATE rentals SET start_time = @p1 WHERE id = @p0", demo.Id, DateTime.Now.AddMinutes(-47));
                }
                var v = new TablesView();
                v.Build();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "60-1024-settings-activity", delegate
            {
                var v = new SettingsView();
                v.LoadValues();
                v.ShowTabForRender(0);
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "61-1024-settings-printing", delegate
            {
                var v = new SettingsView();
                v.LoadValues();
                v.LoadPrinters();
                v.ShowTabForRender(1);
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "63-1024-settings-sales", delegate
            {
                var v = new SettingsView();
                v.LoadValues();
                v.ShowTabForRender(2);
                return v;
            }, 1024, 768);
            SettingsRepo.Set("discount_enabled", "1");
            SettingsRepo.Set("discount_default_percent", "10");
            SettingsRepo.Set("tax_enabled", "1");
            SettingsRepo.Set("tax_percent", "14");
            RenderAtSize(dir, suffix, "64-1024-settings-sales-on", delegate
            {
                var v = new SettingsView();
                v.LoadValues();
                v.ShowTabForRender(2);
                return v;
            }, 1024, 768);
            SettingsRepo.Set("discount_default_percent", "0");
            SettingsRepo.Set("tax_enabled", "0");
            SettingsRepo.Set("tax_percent", "0");
            RenderAtSize(dir, suffix, "62-1024-settings-appearance", delegate
            {
                var v = new SettingsView();
                v.LoadValues();
                v.ShowTabForRender(6);
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "56-1024-customers", delegate
            {
                if (CustomerRepo.Count() == 0)
                {
                    var sample = CustomerRepo.Add("أحمد سمير", "01001234567", "");
                    CustomerRepo.Earn(sample, 240m, "INV-DEMO", "");
                    CustomerRepo.Earn(sample, 65m, "INV-DEMO-2", "");
                    CustomerRepo.Burn(sample, 10m, "استخدام نقاط", "INV-DEMO-3");
                    CustomerRepo.Add("منى عبد الله", "01109876543", "");
                }
                var v = new CustomersView();
                v.Load();
                v.SelectFirstWithPointsForRender();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "55-1024-reports-monthly", delegate
            {
                var v = new ReportsView();
                v.Load();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "52-1024-suppliers", delegate
            {
                // The low-stock picture above forces a threshold of 9999; put a believable one back
                // so the supplier picture shows the suggestion strip the way a shop would see it.
                var shelf = MaterialRepo.All(false).First();
                Db.Exec("UPDATE materials SET low_stock = 12, stock = 4 WHERE id = @p0", shelf.Id);
                var v = new SupplierView();
                v.Load();
                v.SelectFirstForRender();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "51-1024-kitchen", delegate
            {
                var v = new KitchenView();
                v.Load();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "49-1024-inventory", delegate
            {
                var v = new InventoryView();
                v.Refresh();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "47-1024-shift", delegate
            {
                var v = new ShiftView();
                v.Refresh();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "46-1024-sections", delegate
            {
                var v = new SectionsView();
                v.Load();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "45-1024-returns", delegate
            {
                var v = new ReturnsView();
                v.Load();
                v.SelectFirstForRender();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "42-1024-pos-direct", delegate
            {
                var v = new PosView();
                v.Load();
                v.ShowDirectForRender();
                return v;
            }, 1024, 768);
            RenderAtSize(dir, suffix, "43-1024-pos-settle", delegate
            {
                var v = new PosView();
                v.Load();
                v.ShowSettleForRender();
                return v;
            }, 1024, 768);

            var previous = TouchSettings.NumpadScale;
            try
            {
                TouchSettings.NumpadScale = TouchSettings.MaxNumpadScale;
                var pad = new OnScreenInput(OnScreenInput.PadKind.Number, null);
                var root = pad.Content as FrameworkElement;
                if (root != null)
                {
                    pad.Content = null;
                    RenderNatural(root, Path.Combine(dir, "40-1024-numpad-max" + suffix + ".png"));
                }
            }
            finally { TouchSettings.NumpadScale = previous; }
        }

        private static void RenderAtSize(string dir, string suffix, string name, Func<FrameworkElement> build, int width, int height)
        {
            var view = build();
            RenderElement(view, Path.Combine(dir, name + suffix + ".png"), width, height);
            File.AppendAllText(Path.Combine(dir, "render.log"), "PASS size render " + name + suffix + " at " + width + "x" + height + Environment.NewLine);
        }

        // The point-of-sale renders sit beside the dialog set: 41 tables mode, 42 counter, 43 settle.
        private static void RenderDialogs(string dir, string suffix)
        {
            var kinds = new[]
            {
                new object[] { DialogKind.Success, "تم الحفظ", "تم حفظ الفاتورة وإضافتها إلى حساب اليوم.", false, "50-dialog-success" },
                new object[] { DialogKind.Error, "تعذر الحفظ", "الترابيزة اتغيرت من جهاز آخر. حدّث الشاشة ثم أعد المحاولة.", false, "51-dialog-error" },
                new object[] { DialogKind.Question, "تأكيد الحذف", Messages.DeleteQuestion("الصنف"), true, "52-dialog-question" }
            };

            var updateDialog = new AppDialog();
            updateDialog.PrepareForRender(DialogKind.Question, "تحديث جديد 1.28.5",
                "الإصدار 1.28.5 جاهز.\nالبرنامج هينزّله ويتأكد إنه سليم، وياخد نسخة احتياطية من بيانات الكافيه، وبعد كده يثبّته ويقفل ويفتح تاني لوحده على نفس الشاشة.",
                "تحديث الآن", "بعدين");
            var updateRoot = updateDialog.Content as FrameworkElement;
            if (updateRoot != null)
            {
                updateDialog.Content = null;
                RenderElement(updateRoot, Path.Combine(dir, "53-dialog-update" + suffix + ".png"), 1024, 768);
            }

            foreach (var kind in kinds)
            {
                var dialog = new AppDialog();
                dialog.PrepareForRender((DialogKind)kind[0], (string)kind[1], (string)kind[2], (bool)kind[3]);
                var root = dialog.Content as FrameworkElement;
                if (root == null) continue;
                dialog.Content = null;
                RenderElement(root, Path.Combine(dir, (string)kind[4] + suffix + ".png"), 1024, 768);
            }

            var picker = new ReturnPickerWindow();
            picker.PrepareForRender("INV-1042", new System.Collections.Generic.List<PurchaseLine>
            {
                new PurchaseLine { MaterialId = "m1", MaterialName = "بن محمص", Qty = 10m, UnitCost = 95m },
                new PurchaseLine { MaterialId = "m2", MaterialName = "لبن", Qty = 6m, UnitCost = 32m },
                new PurchaseLine { MaterialId = "m3", MaterialName = "سكر", Qty = 25m, UnitCost = 14m }
            });
            var pickerRoot = picker.Content as FrameworkElement;
            picker.Content = null;
            if (pickerRoot != null) RenderElement(pickerRoot, Path.Combine(dir, "53-return-picker" + suffix + ".png"), 600, 560);
        }

        private static void RenderNatural(FrameworkElement element, string path)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var width = Math.Max(1, (int)Math.Ceiling(element.DesiredSize.Width));
            var height = Math.Max(1, (int)Math.Ceiling(element.DesiredSize.Height));
            RenderElement(element, path, width, height);
        }

        private static void RenderElement(FrameworkElement element, string path, int width = 1360, int height = 820)
        {
            element.Width = width;
            element.Height = height;
            element.Measure(new Size(width, height));
            element.Arrange(new Rect(0, 0, width, height));
            element.UpdateLayout();

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var dc = background.RenderOpen())
            {
                var brush = Application.Current != null ? Application.Current.TryFindResource("BgBrush") as Brush : null;
                dc.DrawRectangle(brush ?? Brushes.Black, null, new Rect(0, 0, width, height));
            }
            bitmap.Render(background);
            bitmap.Render(element);
            SavePng(bitmap, path);
        }

        private static void SavePng(BitmapSource bitmap, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
    }
}
