using System;
using System.Collections.Generic;
using System.Globalization;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// Everything the home screen shows, read straight from the day's real figures.
    /// No stored totals: every number is a query, so the screen cannot drift from the books.
    /// </summary>
    public static class DashboardRepo
    {
        public class Snapshot
        {
            public string BusinessDate { get; set; }
            public decimal Sales { get; set; }
            public int Orders { get; set; }
            public decimal AverageBill { get; set; }
            public decimal Cash { get; set; }
            public decimal Transfer { get; set; }
            public decimal Discounts { get; set; }
            public decimal Expenses { get; set; }
            public decimal Net { get; set; }

            public bool ShiftOpen { get; set; }
            public string ShiftCashier { get; set; }
            public decimal ShiftFloat { get; set; }
            public decimal ShiftTotal { get; set; }

            public int TablesTotal { get; set; }
            public int TablesOpen { get; set; }
            public string LongestTableName { get; set; }
            public int LongestTableMinutes { get; set; }
            public int RentalsRunning { get; set; }
            public int RentalAccrued { get; set; }
            public int OldestRentalMinutes { get; set; }

            public List<NameQty> TopByQuantity { get; set; }
            public List<NameQty> TopByValue { get; set; }
            public List<NameQty> SlowMovers { get; set; }
            public List<NameQty> BestHours { get; set; }
            public List<NameQty> Hourly { get; set; }

            public List<NameQty> LowStock { get; set; }
            public List<NameQty> OutOfStock { get; set; }
            public List<string> RunningOut { get; set; }

            public List<NameQty> StaffToday { get; set; }

            public decimal SameDayLastWeek { get; set; }
            public decimal TrailingAverage { get; set; }
            public List<string> Insights { get; set; }

            public Snapshot()
            {
                TopByQuantity = new List<NameQty>();
                TopByValue = new List<NameQty>();
                SlowMovers = new List<NameQty>();
                BestHours = new List<NameQty>();
                Hourly = new List<NameQty>();
                LowStock = new List<NameQty>();
                OutOfStock = new List<NameQty>();
                RunningOut = new List<string>();
                StaffToday = new List<NameQty>();
                Insights = new List<string>();
            }
        }

        public class NameQty
        {
            public string Name { get; set; }
            public decimal Value { get; set; }
            public int Count { get; set; }
        }

        public static Snapshot Build()
        {
            var today = BusinessDate.Key();
            var snapshot = new Snapshot { BusinessDate = today };

            snapshot.Sales = ReportRepo.SalesTotal(today, today);
            snapshot.Orders = ReportRepo.InvoiceCount(today, today);
            snapshot.Discounts = ReportRepo.DiscountTotal(today, today);
            snapshot.Cash = ReportRepo.CashTotal(today, today);
            snapshot.Transfer = ReportRepo.TransferTotal(today, today);
            snapshot.Expenses = ExpenseRepo.Total(today, today);
            snapshot.Net = snapshot.Sales - snapshot.Expenses;
            snapshot.AverageBill = snapshot.Orders > 0 ? Math.Round(snapshot.Sales / snapshot.Orders, 2) : 0m;

            var shift = ShiftRepo.Active();
            if (shift != null)
            {
                var totals = ShiftRepo.Totals(shift);
                snapshot.ShiftOpen = true;
                snapshot.ShiftCashier = shift.CashierName;
                snapshot.ShiftFloat = shift.StartCash;
                snapshot.ShiftTotal = totals.SalesTotal;
            }

            // tables
            try
            {
                var statuses = TableRepo.Statuses();
                snapshot.TablesTotal = statuses.Count;
                var longest = 0;
                foreach (var status in statuses)
                {
                    if (!status.IsOccupied) continue;
                    snapshot.TablesOpen++;
                    var since = status.ActiveRental != null
                        ? status.ActiveRental.StartTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                        : Db.ScalarString("SELECT MAX(closed_at) FROM sales WHERE table_id = @p0", status.Table.Id);
                    if (string.IsNullOrEmpty(since))
                    {
                        since = Db.ScalarString("SELECT MAX(created_at) FROM order_lines WHERE table_id = @p0", status.Table.Id);
                    }
                    DateTime started;
                    if (DateTime.TryParse(since, CultureInfo.InvariantCulture, DateTimeStyles.None, out started))
                    {
                        var minutes = (int)Math.Max(0, (DateTime.Now - started).TotalMinutes);
                        if (minutes > longest)
                        {
                            longest = minutes;
                            snapshot.LongestTableName = status.Table.Name;
                            snapshot.LongestTableMinutes = minutes;
                        }
                    }
                    if (status.ActiveRental != null)
                    {
                        snapshot.RentalsRunning++;
                        var running = (int)Math.Max(0, (DateTime.Now - status.ActiveRental.StartTime).TotalMinutes);
                        snapshot.RentalAccrued += running;
                        if (running > snapshot.OldestRentalMinutes) snapshot.OldestRentalMinutes = running;
                    }
                }
            }
            catch { }

            // items
            try
            {
                foreach (var row in ReportRepo.SalesByItem(today, today, 50))
                {
                    snapshot.TopByValue.Add(new NameQty { Name = row.Name, Value = row.Total });
                }
                snapshot.TopByValue.Sort(delegate (NameQty a, NameQty b) { return b.Value.CompareTo(a.Value); });
                if (snapshot.TopByValue.Count > 5) snapshot.TopByValue = snapshot.TopByValue.GetRange(0, 5);

                var byQty = Db.Query(@"SELECT item_name AS name, SUM(quantity) AS qty
                                       FROM sales WHERE business_date = @p0
                                       GROUP BY item_name ORDER BY qty DESC LIMIT 5",
                    r => new NameQty { Name = Db.S(r, "name"), Value = Db.D(r, "qty") }, today);
                snapshot.TopByQuantity = byQty;

                var slow = Db.Query(@"SELECT i.name AS name
                                      FROM items i
                                      WHERE i.is_active = 1
                                        AND NOT EXISTS (SELECT 1 FROM sales s WHERE s.item_name = i.name AND s.business_date >= @p0)
                                      ORDER BY i.sort_order LIMIT 4",
                    r => new NameQty { Name = Db.S(r, "name") },
                    DateTime.Now.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                snapshot.SlowMovers = slow;

                // the whole day, hour by hour, so the chart and the "strongest hour" line come from
                // one series and cannot disagree
                var hours = Db.Query(@"SELECT substr(closed_at, 12, 2) AS hr, SUM(line_total - discount + tax_added) AS total
                                       FROM sales WHERE business_date = @p0
                                       GROUP BY hr ORDER BY hr",
                    r => new NameQty { Name = Db.S(r, "hr"), Value = Db.D(r, "total") }, today);
                snapshot.Hourly = hours;

                var ranked = new List<NameQty>(hours);
                ranked.Sort(delegate (NameQty a, NameQty b) { return b.Value.CompareTo(a.Value); });
                if (ranked.Count > 3) ranked = ranked.GetRange(0, 3);
                snapshot.BestHours = ranked;
            }
            catch { }

            // stock
            try
            {
                foreach (var material in MaterialRepo.All(false))
                {
                    if (material.Stock <= 0m) snapshot.OutOfStock.Add(new NameQty { Name = material.Name, Value = material.Stock });
                    else if (material.Stock <= material.LowStock) snapshot.LowStock.Add(new NameQty { Name = material.Name, Value = material.Stock });
                }

                var usage = Db.Query(@"SELECT m.name AS name, m.stock AS stock, SUM(r.qty * s.quantity) AS used
                                       FROM sales s
                                       JOIN items i ON i.name = s.item_name
                                       JOIN recipes r ON r.item_id = i.id
                                       JOIN materials m ON m.id = r.material_id
                                       WHERE s.business_date = @p0
                                       GROUP BY m.id, m.name, m.stock",
                    r => new { Name = Db.S(r, "name"), Stock = Db.D(r, "stock"), Used = Db.D(r, "used") }, today);
                foreach (var row in usage)
                {
                    if (row.Used <= 0m) continue;
                    var days = Math.Floor(row.Stock / row.Used);
                    if (days <= 3m)
                    {
                        snapshot.RunningOut.Add(row.Name + " (" + ArabicWords.Days((int)days) + ")");
                    }
                }
            }
            catch { }

            // staff today
            try
            {
                snapshot.StaffToday = Db.Query(@"SELECT COALESCE(NULLIF(sh.cashier_name, ''), 'بدون اسم') AS name,
                                                        SUM(s.line_total - s.discount) AS total,
                                                        COUNT(DISTINCT s.sale_group_id) AS bills
                                                 FROM sales s LEFT JOIN shifts sh ON sh.shift_id = s.shift_id
                                                 WHERE s.business_date = @p0
                                                 GROUP BY sh.cashier_name ORDER BY total DESC",
                    r => new NameQty { Name = Db.S(r, "name"), Value = Db.D(r, "total"), Count = Db.I(r, "bills") }, today);
            }
            catch { }

            // comparisons
            try
            {
                var lastWeek = DateTime.Now.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                snapshot.SameDayLastWeek = ReportRepo.SalesTotal(lastWeek, lastWeek);

                decimal total = 0m;
                var days = 0;
                for (var i = 1; i <= 7; i++)
                {
                    var key = DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var value = ReportRepo.SalesTotal(key, key);
                    if (value > 0m) { total += value; days++; }
                }
                snapshot.TrailingAverage = days > 0 ? Math.Round(total / days, 2) : 0m;
            }
            catch { }

            BuildInsights(snapshot);
            return snapshot;
        }

        /// <summary>
        /// An hour as a cashier says it: 2 صباحاً, 1 بعد الظهر, 11 بالليل.
        /// </summary>
        public static string HourLabel(int hour)
        {
            var suffix = hour < 12 ? "صباحاً" : (hour < 18 ? "بعد الظهر" : "بالليل");
            var shown = hour % 12;
            if (shown == 0) shown = 12;
            return "الساعة " + shown.ToString(CultureInfo.InvariantCulture) + " " + suffix;
        }

        private static void BuildInsights(Snapshot s)
        {
            var money = CultureInfo.InvariantCulture;

            if (s.Sales > 0m && s.SameDayLastWeek > 0m)
            {
                var change = (s.Sales - s.SameDayLastWeek) / s.SameDayLastWeek * 100m;
                if (Math.Abs(change) >= 5m)
                {
                    var word = change > 0m ? "أعلى" : "أقل";
                    s.Insights.Add("مبيعات اليوم " + word + " من نفس اليوم الأسبوع اللي فات بنسبة "
                        + Math.Abs(Math.Round(change, 0)).ToString(money) + "٪.");
                }
            }
            else if (s.Sales > 0m && s.SameDayLastWeek == 0m)
            {
                s.Insights.Add("مفيش مبيعات مسجّلة لنفس اليوم الأسبوع اللي فات، فالمقارنة مش متاحة.");
            }

            if (s.TrailingAverage > 0m && s.Sales > 0m)
            {
                var diff = s.Sales - s.TrailingAverage;
                if (Math.Abs(diff) >= s.TrailingAverage * 0.1m)
                {
                    s.Insights.Add((diff > 0m ? "فوق" : "تحت") + " متوسط آخر ٧ أيام بـ "
                        + Money.Format(Math.Abs(diff)) + " جنيه.");
                }
            }

            if (s.BestHours.Count > 0)
            {
                int parsed;
                if (int.TryParse(s.BestHours[0].Name, out parsed))
                {
                    s.Insights.Add("أقوى ساعة في اليوم لحد الآن هي " + HourLabel(parsed)
                        + " بمبيعات " + Money.Format(s.BestHours[0].Value) + " جنيه.");
                }
            }

            if (s.LongestTableMinutes >= 60 && !string.IsNullOrEmpty(s.LongestTableName))
            {
                var rest = s.LongestTableMinutes % 60;
                s.Insights.Add(s.LongestTableName + " مفتوحة من " + (s.LongestTableMinutes / 60).ToString(money)
                    + " ساعة" + (rest > 0 ? " و" + ArabicWords.Minutes(rest) : "") + "، أطول ترابيزة اليوم.");
            }

            if (s.TopByQuantity.Count > 0 && s.TopByQuantity[0].Value > 0m)
            {
                s.Insights.Add("أكثر صنف ماشي النهاردة " + s.TopByQuantity[0].Name + " بعدد "
                    + ((int)s.TopByQuantity[0].Value).ToString(money) + ".");
            }

            if (s.SlowMovers.Count > 0)
            {
                s.Insights.Add(s.SlowMovers[0].Name + " مفيش له مبيعات من أسبوع، يمكن تشيله من القائمة.");
            }

            if (s.Expenses > 0m && s.TrailingAverage > 0m && s.Expenses > s.TrailingAverage * 0.25m)
            {
                s.Insights.Add("مصروفات اليوم " + Money.Format(s.Expenses) + " جنيه، نسبة كبيرة من متوسط مبيعات اليوم.");
            }

            if (s.OutOfStock.Count > 0)
            {
                s.Insights.Add("خلص من المخزون: " + s.OutOfStock[0].Name + ". لازم يتشترى قبل الوردية الجاية.");
            }
            else if (s.RunningOut.Count > 0)
            {
                s.Insights.Add(s.RunningOut[0] + " مش هيكفي الأسبوع على معدل الاستهلاك النهاردة.");
            }

            if (s.RentalsRunning > 0)
            {
                var average = s.RentalAccrued / Math.Max(1, s.RentalsRunning);
                if (average < 1)
                {
                    s.Insights.Add("فيه " + ArabicWords.RunningRentals(s.RentalsRunning) + " الآن، أقدمهم ابتدى من "
                        + ArabicWords.Minutes(Math.Max(1, s.OldestRentalMinutes)) + ".");
                }
                else
                {
                    s.Insights.Add("فيه " + ArabicWords.RunningRentals(s.RentalsRunning) + " الآن بمتوسط "
                        + ArabicWords.Minutes((int)Math.Round((double)average)) + ".");
                }
            }

            if (!s.ShiftOpen)
            {
                s.Insights.Add("مفيش وردية مفتوحة، فلازم تفتح وردية قبل أي بيع.");
            }
            else if (s.Orders > 0 && s.Discounts > s.Sales * 0.1m)
            {
                s.Insights.Add("الخصومات النهاردة " + Money.Format(s.Discounts) + " جنيه، أكتر من ١٠٪ من المبيعات.");
            }
        }
    }
}
