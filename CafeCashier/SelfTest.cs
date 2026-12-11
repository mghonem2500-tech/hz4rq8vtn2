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

                var tables = new TablesView();
                tables.Build();
                RenderElement(tables, Path.Combine(dir, "01-tables.png"));

                var detail = new TableDetailView("table1");
                detail.Load();
                RenderElement(detail, Path.Combine(dir, "02-order.png"));

                var rentalView = new TableDetailView("ps1");
                rentalView.Load();
                RenderElement(rentalView, Path.Combine(dir, "03-rental.png"));

                var shiftView = new ShiftView();
                shiftView.Refresh();
                RenderElement(shiftView, Path.Combine(dir, "04-shift.png"));

                var itemsView = new ItemsView();
                itemsView.Refresh();
                RenderElement(itemsView, Path.Combine(dir, "05-items.png"));

                var settingsView = new SettingsView();
                settingsView.LoadValues();
                settingsView.LoadPrinters();
                RenderElement(settingsView, Path.Combine(dir, "06-settings.png"));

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

            ShiftRepo.AddMove(shift.ShiftId, "in", 200m, "إيداع من المدير");
            ShiftRepo.AddMove(shift.ShiftId, "out", 75m, "شراء ثلج");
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
