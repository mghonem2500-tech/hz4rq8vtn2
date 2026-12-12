using System;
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
}
