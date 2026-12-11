using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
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

                var salesTotal = Db.ScalarDecimal("SELECT COALESCE(SUM(line_total - discount),0) FROM sales WHERE shift_id = @p0", shift.ShiftId);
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

                // --- backup ---
                var backupPath = Backup.BackupNow();
                Check("backup file", File.Exists(backupPath), backupPath);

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
                }

                ThemeManager.Apply(ThemeManager.Light);

                var receipt = BuildDemoReceipt();
                SavePng(ReceiptRenderer.Render(receipt), Path.Combine(dir, "07-receipt.png"));
                SavePng(ReceiptRenderer.RenderProbe(), Path.Combine(dir, "08-probe.png"));
                SavePng(ReceiptRenderer.Render(BuildStressReceipt()), Path.Combine(dir, "09-test-receipt.png"));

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
