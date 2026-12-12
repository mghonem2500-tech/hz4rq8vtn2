using System;
using System.Collections.Generic;
using System.Linq;
using CafeCashier.Services;

namespace CafeCashier.Data
{
    /// <summary>
    /// Cash walked between the drawer and the main treasury. Both sides are written inside one
    /// transaction, so the drawer and the safe can never disagree about the same banknotes, and the
    /// shift-close slip already counts the drawer side because it is an ordinary drawer move.
    /// </summary>
    public static class CashTransferRepo
    {
        public const string ToTreasury = "to_treasury";
        public const string ToDrawer = "to_drawer";

        public static string Transfer(string direction, decimal amount, string reason)
        {
            if (amount <= 0m) throw new InvalidOperationException("اكتب مبلغ التحويل.");

            var toTreasury = !string.Equals(direction, ToDrawer, StringComparison.OrdinalIgnoreCase);
            var shift = ShiftRepo.Active();
            if (shift == null) throw new InvalidOperationException("افتح وردية أولاً، التحويل يكون بين الدرج والخزنة.");

            if (toTreasury)
            {
                var inDrawer = ShiftRepo.Totals(shift).ExpectedDrawer;
                if (amount > inDrawer)
                    throw new InvalidOperationException("في الدرج " + Money.FormatWithCurrency(inDrawer) + " فقط.");
            }
            else
            {
                var inTreasury = TreasuryRepo.Balance();
                if (amount > inTreasury)
                    throw new InvalidOperationException("في الخزنة " + Money.FormatWithCurrency(inTreasury) + " فقط.");
            }

            var label = toTreasury ? "تحويل من الدرج للخزنة" : "تحويل من الخزنة للدرج";
            if (!string.IsNullOrWhiteSpace(reason)) label += " · " + reason.Trim();

            var id = "trf_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var now = DateTime.Now;
            var businessDate = BusinessDate.Key();

            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO drawer_moves(id, shift_id, kind, amount, reason, created_at, business_date)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                    id, shift.ShiftId, toTreasury ? "out" : "in", amount, label, now, businessDate))
                    cmd.ExecuteNonQuery();

                using (var cmd = Db.Cmd(conn, @"INSERT INTO treasury_moves(id, kind, amount, reason, business_date, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5)",
                    "trs_" + Guid.NewGuid().ToString("N").Substring(0, 12), toTreasury ? "in" : "out",
                    amount, label, businessDate, now))
                    cmd.ExecuteNonQuery();
            });

            return id;
        }

        /// <summary>What the drawer holds right now, and what the treasury holds, for the transfer card.</summary>
        public static decimal DrawerNow()
        {
            var shift = ShiftRepo.Active();
            return shift == null ? 0m : ShiftRepo.Totals(shift).ExpectedDrawer;
        }
    }

    public class LiquidityDay
    {
        public string BusinessDate { get; set; }
        public decimal Cash { get; set; }
        public decimal Transfer { get; set; }
        public decimal Expenses { get; set; }
        public decimal Receipt { get; set; }

        /// <summary>What the day actually left: cash and transfers taken, less what was paid out.</summary>
        public decimal Net { get { return Cash + Transfer - Expenses; } }

        /// <summary>What the manager has not taken yet from that day.</summary>
        public decimal Remaining { get { return Net - Receipt; } }

        public bool Due { get { return Remaining > 0.004m; } }
    }

    public class ManagerReceiptRow
    {
        public string Id { get; set; }
        public string BusinessDate { get; set; }
        public decimal Amount { get; set; }
        public string Note { get; set; }
        public string UserName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// The liquidity book, one line per business day: the cash and the transfers the shop actually
    /// took, the admin expenses it paid out, what the manager has taken and what is still due. A
    /// manager receipt is a real outflow from the main treasury, written with the receipt itself in
    /// one transaction, so the book and the treasury can never disagree.
    /// </summary>
    public static class TreasuryBookRepo
    {
        private static Dictionary<string, decimal> Sums(string sql, string from, string to)
        {
            var map = new Dictionary<string, decimal>();
            foreach (var pair in Db.Query(sql, r => new KeyValuePair<string, decimal>(Db.S(r, "d"), Db.D(r, "v")), from, to))
                map[pair.Key] = pair.Value;
            return map;
        }

        public static List<LiquidityDay> Days(string from, string to)
        {
            var cash = Sums(@"SELECT business_date AS d, SUM(line_total - discount + tax_added) AS v FROM sales
                              WHERE payment_method = 'cash' AND business_date >= @p0 AND business_date <= @p1
                              GROUP BY business_date", from, to);
            var transfer = Sums(@"SELECT business_date AS d, SUM(line_total - discount + tax_added) AS v FROM sales
                                  WHERE payment_method = 'transfer' AND business_date >= @p0 AND business_date <= @p1
                                  GROUP BY business_date", from, to);
            var expenses = Sums(@"SELECT business_date AS d, SUM(amount) AS v FROM expenses
                                  WHERE business_date >= @p0 AND business_date <= @p1 GROUP BY business_date", from, to);
            var receipts = Sums(@"SELECT business_date AS d, SUM(amount) AS v FROM manager_receipts
                                  WHERE business_date >= @p0 AND business_date <= @p1 GROUP BY business_date", from, to);

            var dates = new List<string>();
            foreach (var key in cash.Keys) if (!dates.Contains(key)) dates.Add(key);
            foreach (var key in transfer.Keys) if (!dates.Contains(key)) dates.Add(key);
            foreach (var key in expenses.Keys) if (!dates.Contains(key)) dates.Add(key);
            foreach (var key in receipts.Keys) if (!dates.Contains(key)) dates.Add(key);
            dates.Sort();
            dates.Reverse();

            var rows = new List<LiquidityDay>();
            foreach (var date in dates)
            {
                decimal value;
                rows.Add(new LiquidityDay
                {
                    BusinessDate = date,
                    Cash = cash.TryGetValue(date, out value) ? value : 0m,
                    Transfer = transfer.TryGetValue(date, out value) ? value : 0m,
                    Expenses = expenses.TryGetValue(date, out value) ? value : 0m,
                    Receipt = receipts.TryGetValue(date, out value) ? value : 0m
                });
            }
            return rows;
        }

        public static LiquidityDay Day(string businessDate)
        {
            var rows = Days(businessDate, businessDate);
            return rows.Count == 0 ? null : rows[0];
        }

        public static List<ManagerReceiptRow> RecentReceipts(int limit)
        {
            return Db.Query(@"SELECT * FROM manager_receipts ORDER BY created_at DESC LIMIT @p0", r => new ManagerReceiptRow
            {
                Id = Db.S(r, "id"),
                BusinessDate = Db.S(r, "business_date"),
                Amount = Db.D(r, "amount"),
                Note = Db.S(r, "note"),
                UserName = Db.S(r, "user_name"),
                CreatedAt = Db.Dt(r, "created_at")
            }, limit);
        }

        /// <summary>
        /// The manager takes what is still due from one business day. The receipt and the money
        /// leaving the main treasury are written together, and it refuses more than the day still owes.
        /// </summary>
        public static string Receive(string businessDate, decimal amount, string note)
        {
            if (amount <= 0m) throw new InvalidOperationException("اكتب مبلغ الاستلام.");
            var day = Day(businessDate);
            if (day == null || !day.Due) throw new InvalidOperationException("لا يوجد مبلغ مستحق في يوم " + businessDate + ".");
            if (amount > day.Remaining)
                throw new InvalidOperationException("المتبقي في يوم " + businessDate + " هو " + Money.FormatWithCurrency(day.Remaining) + " فقط.");
            if (amount > TreasuryRepo.Balance())
                throw new InvalidOperationException("في الخزنة " + Money.FormatWithCurrency(TreasuryRepo.Balance()) + " فقط.");

            var id = "mrc_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var text = string.IsNullOrWhiteSpace(note) ? "استلام المدير ليوم " + businessDate : note.Trim();
            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO manager_receipts(id, business_date, amount, note, user_name, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5)",
                    id, businessDate, amount, text, Session.Name, DateTime.Now))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, @"INSERT INTO treasury_moves(id, kind, amount, reason, business_date, created_at, receipt_id)
                                                VALUES(@p0, 'out', @p1, @p2, @p3, @p4, @p5)",
                    "trs_" + Guid.NewGuid().ToString("N").Substring(0, 12), amount,
                    "استلام المدير ليوم " + businessDate, businessDate, DateTime.Now, id))
                    cmd.ExecuteNonQuery();
                AuditRepo.Write(conn, Session.Name, "treasury", "manager_receipt",
                    "استلام المدير ليوم " + businessDate + " بمبلغ " + Money.Format(amount) + " من الخزنة الرئيسية");
            });
            return id;
        }
    }
}
