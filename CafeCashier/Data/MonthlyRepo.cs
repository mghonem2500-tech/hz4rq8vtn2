using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CafeCashier.Services;

namespace CafeCashier.Data
{
    public class MonthRow
    {
        public string Key { get; set; }        // yyyy-MM
        public string Label { get; set; }      // كانون الأول 2026 style short label
        public decimal Sales { get; set; }
        public decimal Discounts { get; set; }
        public decimal Tax { get; set; }
        public decimal Purchases { get; set; }
        public decimal Expenses { get; set; }
        public int Invoices { get; set; }
        public decimal TreasuryIn { get; set; }
        public decimal TreasuryOut { get; set; }
        public decimal DrawerVariance { get; set; }
        public int ClosedShifts { get; set; }

        public decimal Gross { get { return Sales - Purchases - Expenses; } }
    }

    /// <summary>
    /// The month as a row of numbers, the same numbers turned into a few sentences, and the file he
    /// can open in Excel. The analysis only ever states what the figures support.
    /// </summary>
    public static class MonthlyRepo
    {
        private static readonly string[] MonthNames = new string[]
        {
            "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
            "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
        };

        private static string MonthStart(int year, int month)
        {
            return new DateTime(year, month, 1).ToString("yyyy-MM-dd");
        }

        private static string MonthEnd(int year, int month)
        {
            return new DateTime(year, month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
        }

        public static MonthRow Month(int year, int month)
        {
            var from = MonthStart(year, month);
            var to = MonthEnd(year, month);
            var row = new MonthRow
            {
                Key = year.ToString("0000") + "-" + month.ToString("00"),
                Label = MonthNames[month - 1] + " " + year.ToString()
            };

            row.Sales = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            row.Discounts = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(discount), 0) FROM sales WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            row.Tax = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(tax), 0) FROM sales WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            row.Invoices = Db.ScalarInt(
                "SELECT COUNT(DISTINCT sale_group_id) FROM sales WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            row.Purchases = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(total), 0) FROM purchases WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            row.Expenses = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(amount), 0) FROM expenses WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            row.TreasuryIn = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(amount), 0) FROM treasury_moves WHERE kind = 'in' AND business_date >= @p0 AND business_date <= @p1", from, to);
            row.TreasuryOut = Db.ScalarDecimal(
                "SELECT COALESCE(SUM(amount), 0) FROM treasury_moves WHERE kind = 'out' AND business_date >= @p0 AND business_date <= @p1", from, to);
            row.DrawerVariance = Db.ScalarDecimal(
                @"SELECT COALESCE(SUM(counted_cash - expected_cash), 0) FROM shifts
                  WHERE counted_cash IS NOT NULL AND expected_cash IS NOT NULL
                    AND business_date >= @p0 AND business_date <= @p1", from, to);
            row.ClosedShifts = Db.ScalarInt(
                "SELECT COUNT(*) FROM shifts WHERE status = 'closed' AND business_date >= @p0 AND business_date <= @p1", from, to);
            return row;
        }

        /// <summary>The last N months, newest first, ending with the month of the given date.</summary>
        public static List<MonthRow> Months(DateTime endingIn, int count)
        {
            var rows = new List<MonthRow>();
            var cursor = new DateTime(endingIn.Year, endingIn.Month, 1);
            for (var i = 0; i < count; i++)
            {
                rows.Add(Month(cursor.Year, cursor.Month));
                cursor = cursor.AddMonths(-1);
            }
            return rows;
        }

        /// <summary>
        /// A few sentences about the month, each one tied to a figure the shop can see above it.
        /// </summary>
        public static List<string> Analysis(MonthRow month, MonthRow previous)
        {
            var lines = new List<string>();
            if (month == null) return lines;

            if (month.Invoices == 0 && month.Sales == 0m)
            {
                lines.Add("لا توجد مبيعات مسجلة لهذا الشهر، فلا شيء يُقال عنه.");
                return lines;
            }

            lines.Add("بعت " + Money.FormatWithCurrency(month.Sales) + " على " + InvoiceWord(month.Invoices)
                      + (month.Invoices > 0
                          ? "، والفاتورة الواحدة طلعت " + Money.FormatWithCurrency(month.Sales / month.Invoices) + " في المتوسط."
                          : "."));

            if (previous != null && previous.Sales > 0m)
            {
                var change = month.Sales - previous.Sales;
                var percent = Math.Abs(change) * 100m / previous.Sales;
                lines.Add(change >= 0m
                    ? "المبيعات زادت عن " + previous.Label + " بـ " + Money.FormatWithCurrency(change)
                      + "، يعني " + percent.ToString("0.#", CultureInfo.InvariantCulture) + "% أكثر."
                    : "المبيعات قلت عن " + previous.Label + " بـ " + Money.FormatWithCurrency(-change)
                      + "، يعني " + percent.ToString("0.#", CultureInfo.InvariantCulture) + "% أقل.");
            }
            else if (previous != null && previous.Sales == 0m && month.Sales > 0m)
            {
                lines.Add("الشهر اللي فات (" + previous.Label + ") لم تكن هناك مبيعات، فلا توجد مقارنة.");
            }

            var spent = month.Purchases + month.Expenses;
            lines.Add(month.Sales > 0m
                ? "خرج " + Money.FormatWithCurrency(spent) + " مشتريات ومصروفات، يعني "
                  + (spent * 100m / month.Sales).ToString("0.#", CultureInfo.InvariantCulture) + "% من المبيعات."
                : "خرج " + Money.FormatWithCurrency(spent) + " مشتريات ومصروفات.");

            lines.Add(month.Gross >= 0m
                ? "فضل بعد المشتريات والمصروفات " + Money.FormatWithCurrency(month.Gross) + "."
                : "الصافي بالسالب " + Money.FormatWithCurrency(-month.Gross) + "، أي أن مصروف الشهر أكثر مما دخل.");

            if (month.Discounts > 0m && month.Sales > 0m)
            {
                var discountShare = month.Discounts * 100m / (month.Sales + month.Discounts);
                lines.Add("الخصومات كانت " + Money.FormatWithCurrency(month.Discounts) + "، يعني "
                          + discountShare.ToString("0.#", CultureInfo.InvariantCulture) + "% من قيمة البيع قبل الخصم.");
            }

            if (month.Tax > 0m && month.Sales > 0m)
            {
                var taxShare = month.Tax * 100m / month.Sales;
                lines.Add("الضريبة المحصلة كانت " + Money.FormatWithCurrency(month.Tax) + "، يعني "
                          + taxShare.ToString("0.#", CultureInfo.InvariantCulture) + "% من المبيعات.");
            }

            if (month.ClosedShifts > 0)
            {
                if (Math.Abs(month.DrawerVariance) < 0.01m)
                    lines.Add("الدرج اتقفل مطابق في " + ShiftWord(month.ClosedShifts) + ".");
                else if (month.DrawerVariance > 0m)
                    lines.Add("الدرج كان فيه زيادة " + Money.FormatWithCurrency(month.DrawerVariance) + " في " + ShiftWord(month.ClosedShifts) + ".");
                else
                    lines.Add("الدرج كان فيه عجز " + Money.FormatWithCurrency(-month.DrawerVariance) + " في " + ShiftWord(month.ClosedShifts) + ".");
            }
            else
            {
                lines.Add("لا توجد وردية مقفولة هذا الشهر، ولم تتم تسوية الدرج بعد.");
            }

            return lines;
        }

        /// <summary>Arabic counts its nouns: one, two, three to ten, then the singular again.</summary>
        private static string InvoiceWord(int count)
        {
            return ArabicWords.Invoices(count);
        }

        /// <summary>Arabic counts its nouns: one, two, three to ten, then the singular again.</summary>
        private static string ShiftWord(int count)
        {
            return ArabicWords.Shifts(count);
        }

        /// <summary>The month names in order, so a test can hold them to their spelling.</summary>
        public static string[] MonthNameList()
        {
            return (string[])MonthNames.Clone();
        }

        public static string ToCsv(IList<MonthRow> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("الشهر,المبيعات,الخصومات,الضريبة,عدد الفواتير,المشتريات,المصروفات,الصافي,داخل الخزنة,خارج الخزنة,فرق الدرج,ورديات مقفولة");
            foreach (var row in rows)
            {
                sb.AppendLine(string.Join(",", new string[]
                {
                    Csv(row.Label),
                    Num(row.Sales),
                    Num(row.Discounts),
                    Num(row.Tax),
                    row.Invoices.ToString(CultureInfo.InvariantCulture),
                    Num(row.Purchases),
                    Num(row.Expenses),
                    Num(row.Gross),
                    Num(row.TreasuryIn),
                    Num(row.TreasuryOut),
                    Num(row.DrawerVariance),
                    row.ClosedShifts.ToString(CultureInfo.InvariantCulture)
                }));
            }
            return sb.ToString();
        }

        private static string Num(decimal value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string Csv(string value)
        {
            var text = value ?? "";
            if (text.IndexOf(',') < 0 && text.IndexOf('"') < 0) return text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>Writes the file where he can find it and hands the path back for the message.</summary>
        public static string Export(IList<MonthRow> rows)
        {
            var folder = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CafeCashier");
            System.IO.Directory.CreateDirectory(folder);
            var file = System.IO.Path.Combine(folder, "monthly-report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
            System.IO.File.WriteAllText(file, ToCsv(rows), new UTF8Encoding(true));
            return file;
        }
    }
}
