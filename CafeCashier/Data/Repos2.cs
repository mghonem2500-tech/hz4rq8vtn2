using System;
using System.Collections.Generic;
using System.Data.SQLite;
using CafeCashier.Services;

namespace CafeCashier.Data
{
    public class ExpenseRow
    {
        public string Id { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public decimal Amount { get; set; }
        public string BusinessDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public string SupplierPaymentId { get; set; }
        public bool IsSupplierPayment { get { return !string.IsNullOrEmpty(SupplierPaymentId); } }
    }

    public class TreasuryRow
    {
        public string Id { get; set; }
        public string Kind { get; set; }   // in | out
        public decimal Amount { get; set; }
        public string Reason { get; set; }
        public string BusinessDate { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class NameTotal
    {
        public string Name { get; set; }
        public decimal Total { get; set; }
        public decimal Quantity { get; set; }
        public string Extra { get; set; }
    }

    public static class ExpenseCategories
    {
        public static readonly string[] All = new string[]
        {
            "كهرباء ومياه", "إيجار", "رواتب", "مشتريات", "صيانة", "مستلزمات", "دعاية", "أخرى"
        };
    }

    public static class ExpenseRepo
    {
        public static string Add(string category, string description, decimal amount, string shiftId)
        {
            var id = "exp_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            Db.Exec(@"INSERT INTO expenses(id, category, description, amount, business_date, shift_id, created_at)
                      VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                id, category ?? "أخرى", description ?? "", amount, BusinessDate.Key(), shiftId, DateTime.Now);
            return id;
        }

        private static ExpenseRow Map(SQLiteDataReader r)
        {
            return new ExpenseRow
            {
                Id = Db.S(r, "id"),
                Category = Db.S(r, "category"),
                Description = Db.S(r, "description"),
                Amount = Db.D(r, "amount"),
                BusinessDate = Db.S(r, "business_date"),
                CreatedAt = Db.Dt(r, "created_at"),
                SupplierPaymentId = Db.S(r, "supplier_payment_id")
            };
        }

        /// <summary>
        /// Deletes an expense. When the expense is the record of a supplier payment, the payment, the
        /// treasury movement it made and the expense all go in one transaction, so the supplier's
        /// debt and the treasury balance come back together or not at all. Returns a plain sentence
        /// of what was reversed, which is also written to the audit log.
        /// </summary>
        public static string Delete(string expenseId, string userName)
        {
            var row = Db.QuerySingle("SELECT * FROM expenses WHERE id = @p0", Map, expenseId);
            if (row == null) throw new InvalidOperationException("المصروف غير موجود، ربما حُذف من قبل.");

            var said = "حُذف مصروف " + row.Category + " بمبلغ " + Money.Format(row.Amount);
            Db.Tx(conn =>
            {
                if (row.IsSupplierPayment)
                {
                    string supplierId = null;
                    decimal paid = 0m;
                    using (var cmd = Db.Cmd(conn, "SELECT supplier_id, amount FROM supplier_payments WHERE id = @p0", row.SupplierPaymentId))
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read()) { supplierId = Db.S(reader, "supplier_id"); paid = Db.D(reader, "amount"); }
                        else throw new InvalidOperationException("دفعة المورد المرتبطة بهذا المصروف غير موجودة، لم يتم حذف شيء.");
                    }

                    // history stays append-only: the outflow line stays where it is and a reversing
                    // inflow line is added, so a closed shift's figures never change underneath him
                    string originalMove = null;
                    using (var cmd = Db.Cmd(conn, "SELECT id FROM treasury_moves WHERE payment_id = @p0 AND kind = 'out' ORDER BY created_at LIMIT 1", row.SupplierPaymentId))
                    using (var reader = cmd.ExecuteReader())
                        if (reader.Read()) originalMove = Db.S(reader, "id");
                    if (originalMove == null) throw new InvalidOperationException("حركة الخزنة المرتبطة بهذه الدفعة غير موجودة، لم يتم حذف شيء.");

                    var supplier = supplierId == null ? null : SupplierRepo.Get(supplierId);
                    var supplierName = supplier == null ? "" : supplier.Name;
                    using (var cmd = Db.Cmd(conn, @"INSERT INTO treasury_moves(id, kind, amount, reason, business_date, created_at, payment_id, reversal_of)
                                                    VALUES(@p0, 'in', @p1, @p2, @p3, @p4, @p5, @p6)",
                        "trs_" + Guid.NewGuid().ToString("N").Substring(0, 12), paid,
                        "عكس دفعة مورد " + supplierName + " — إرجاع المبلغ إلى الخزنة",
                        BusinessDate.Key(), DateTime.Now, row.SupplierPaymentId, originalMove))
                        cmd.ExecuteNonQuery();

                    using (var cmd = Db.Cmd(conn, "DELETE FROM supplier_payments WHERE id = @p0", row.SupplierPaymentId))
                        cmd.ExecuteNonQuery();

                    said += " وعُكست دفعة المورد " + supplierName + " بمبلغ " + Money.Format(paid)
                          + "، وأُضيفت حركة إرجاع للمبلغ في الخزنة الرئيسية وبقيت حركة الصرف الأصلية، وزادت مديونية المورد بنفس المبلغ";
                }

                using (var cmd = Db.Cmd(conn, "DELETE FROM expenses WHERE id = @p0", expenseId))
                    cmd.ExecuteNonQuery();
                AuditRepo.Write(conn, userName, "expenses", "delete_expense", said);
            });
            return said;
        }

        public static List<ExpenseRow> Between(string from, string to)
        {
            return Db.Query(@"SELECT * FROM expenses WHERE business_date >= @p0 AND business_date <= @p1
                              ORDER BY created_at DESC", Map, from, to);
        }

        public const string SupplierPaymentCategory = "مدفوعات الموردين";

        /// <summary>
        /// The log under the filters: a date range, a type, and a word to search in the type or the
        /// description. An empty type means every type.
        /// </summary>
        public static List<ExpenseRow> Filter(string from, string to, string category, string search)
        {
            var sql = "SELECT * FROM expenses WHERE business_date >= @p0 AND business_date <= @p1";
            var args = new List<object> { from, to };
            if (!string.IsNullOrEmpty(category))
            {
                sql += " AND category = @p" + args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                args.Add(category);
            }
            if (!string.IsNullOrWhiteSpace(search))
            {
                var i = args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                sql += " AND (description LIKE @p" + i + " OR category LIKE @p" + i + ")";
                args.Add("%" + search.Trim() + "%");
            }
            sql += " ORDER BY created_at DESC LIMIT 300";
            return Db.Query(sql, Map, args.ToArray());
        }

        /// <summary>The types the shop actually records, so the filter offers those first.</summary>
        public static List<string> UsedCategories()
        {
            var rows = new List<string>();
            foreach (var name in Db.Query("SELECT DISTINCT category FROM expenses WHERE category IS NOT NULL AND category <> '' ORDER BY category",
                r => Db.S(r, "category")))
                rows.Add(name);
            foreach (var name in ExpenseCategories.All) if (!rows.Contains(name)) rows.Add(name);
            if (!rows.Contains(SupplierPaymentCategory)) rows.Add(SupplierPaymentCategory);
            return rows;
        }

        public static List<NameTotal> TotalsByCategory(string from, string to)
        {
            return Db.Query(@"SELECT category AS name, SUM(amount) AS total, COUNT(*) AS qty FROM expenses
                              WHERE business_date >= @p0 AND business_date <= @p1
                              GROUP BY category ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static decimal Total(string from, string to)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM expenses
                                      WHERE business_date >= @p0 AND business_date <= @p1", from, to);
        }
    }

    public static class TreasuryRepo
    {
        public static void Add(string kind, decimal amount, string reason)
        {
            Db.Exec(@"INSERT INTO treasury_moves(id, kind, amount, reason, business_date, created_at)
                      VALUES(@p0, @p1, @p2, @p3, @p4, @p5)",
                "trs_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                string.Equals(kind, "out", StringComparison.OrdinalIgnoreCase) ? "out" : "in",
                amount, reason ?? "", BusinessDate.Key(), DateTime.Now);
        }

        private static TreasuryRow Map(SQLiteDataReader r)
        {
            return new TreasuryRow
            {
                Id = Db.S(r, "id"),
                Kind = Db.S(r, "kind"),
                Amount = Db.D(r, "amount"),
                Reason = Db.S(r, "reason"),
                BusinessDate = Db.S(r, "business_date"),
                CreatedAt = Db.Dt(r, "created_at")
            };
        }

        public static List<TreasuryRow> Between(string from, string to)
        {
            return Db.Query(@"SELECT * FROM treasury_moves WHERE business_date >= @p0 AND business_date <= @p1
                              ORDER BY created_at DESC", Map, from, to);
        }

        public static List<TreasuryRow> Recent(int limit)
        {
            return Db.Query("SELECT * FROM treasury_moves ORDER BY created_at DESC LIMIT @p0", Map, limit);
        }

        public static decimal Balance()
        {
            var incoming = Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM treasury_moves WHERE kind = 'in'");
            var outgoing = Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM treasury_moves WHERE kind = 'out'");
            return incoming - outgoing;
        }

        public static decimal InTotal(string from, string to)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM treasury_moves
                                      WHERE kind = 'in' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static decimal OutTotal(string from, string to)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM treasury_moves
                                      WHERE kind = 'out' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }
    }

    public static class ReportRepo
    {
        public static List<NameTotal> SalesByCategory(string from, string to)
        {
            return Db.Query(@"SELECT COALESCE(NULLIF(category, ''), 'بدون قسم') AS name,
                                     SUM(line_total - discount + tax_added) AS total, SUM(quantity) AS qty
                              FROM sales WHERE business_date >= @p0 AND business_date <= @p1
                              GROUP BY name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static List<NameTotal> SalesByItem(string from, string to, int limit)
        {
            return Db.Query(@"SELECT item_name AS name, SUM(line_total - discount + tax_added) AS total, SUM(quantity) AS qty
                              FROM sales WHERE business_date >= @p0 AND business_date <= @p1
                              GROUP BY item_name ORDER BY total DESC LIMIT @p2", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to, limit);
        }

        public static List<NameTotal> SalesByTable(string from, string to)
        {
            return Db.Query(@"SELECT COALESCE(NULLIF(table_name, ''), '-') AS name,
                                     SUM(line_total - discount + tax_added) AS total, COUNT(DISTINCT sale_group_id) AS qty
                              FROM sales WHERE business_date >= @p0 AND business_date <= @p1
                              GROUP BY name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static List<NameTotal> SalesByShift(string from, string to)
        {
            return Db.Query(@"SELECT s.shift_id AS name, COALESCE(sh.cashier_name, '-') AS extra,
                                     SUM(s.line_total - s.discount) AS total, COUNT(DISTINCT s.sale_group_id) AS qty
                              FROM sales s LEFT JOIN shifts sh ON sh.shift_id = s.shift_id
                              WHERE s.business_date >= @p0 AND s.business_date <= @p1
                              GROUP BY s.shift_id, sh.cashier_name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Extra = Db.S(r, "extra"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static decimal SalesTotal(string from, string to)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales
                                      WHERE business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static decimal DiscountTotal(string from, string to)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(discount), 0) FROM sales
                                      WHERE business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static decimal CashTotal(string from, string to)
        {
            // a split invoice sits in sales as 'mixed', so its cash part is read from the parts table
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales
                                      WHERE payment_method = 'cash' AND business_date >= @p0 AND business_date <= @p1", from, to)
                 + Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM sale_payments
                                      WHERE method = 'cash' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static decimal TransferTotal(string from, string to)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(line_total - discount + tax_added), 0) FROM sales
                                      WHERE payment_method = 'transfer' AND business_date >= @p0 AND business_date <= @p1", from, to)
                 + Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM sale_payments
                                      WHERE method = 'transfer' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static int InvoiceCount(string from, string to)
        {
            return Db.ScalarInt(@"SELECT COUNT(DISTINCT sale_group_id) FROM sales
                                 WHERE business_date >= @p0 AND business_date <= @p1", from, to);
        }
    }
}

namespace CafeCashier.Data
{
    public class ShiftReportRow
    {
        public string ShiftId { get; set; }
        public string CashierName { get; set; }
        public string BusinessDate { get; set; }
        public string StartTime { get; set; }
        public string EndTime { get; set; }
        public decimal StartCash { get; set; }
        public decimal Sales { get; set; }
        public decimal Returns { get; set; }
        public decimal Cash { get; set; }
        public decimal Transfer { get; set; }
        public decimal Expenses { get; set; }
        public decimal CountedCash { get; set; }
        public decimal ExpectedCash { get; set; }
        public string Status { get; set; }

        public decimal Difference { get { return CountedCash - ExpectedCash; } }
        public bool Closed { get { return !string.Equals(Status, "open", StringComparison.OrdinalIgnoreCase); } }
    }

    public class FinanceSummary
    {
        public decimal TreasuryIn { get; set; }
        public decimal TreasuryOut { get; set; }
        public decimal Expenses { get; set; }
        public decimal Payroll { get; set; }
        public decimal SupplierPayments { get; set; }
        public decimal ManagerReceipts { get; set; }
        public decimal Sales { get; set; }
        public decimal Returns { get; set; }
        public decimal TreasuryBalance { get; set; }
    }

    /// <summary>
    /// The figures behind the reports page. Every number here is one query over the same tables the
    /// screens write, so anything the report shows can be opened and checked against its own page:
    /// returns are the sale rows with kind 'return', the payroll comes from the payroll rows, and the
    /// treasury figures from the treasury moves.
    /// </summary>
    public static class ReportRepo2
    {
        public static List<NameTotal> ReturnsByItem(string from, string to)
        {
            return Db.Query(@"SELECT item_name AS name, SUM(-line_total) AS total, SUM(-quantity) AS qty
                              FROM sales WHERE kind = 'return' AND business_date >= @p0 AND business_date <= @p1
                              GROUP BY item_name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static decimal ReturnsTotal(string from, string to)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(-line_total), 0) FROM sales
                                      WHERE kind = 'return' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static int ReturnsCount(string from, string to)
        {
            return Db.ScalarInt(@"SELECT COUNT(DISTINCT invoice_no) FROM sales
                                 WHERE kind = 'return' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static List<NameTotal> CustomersIn(string from, string to)
        {
            return Db.Query(@"SELECT customer_name AS name, SUM(line_total - discount + tax_added) AS total,
                                     COUNT(DISTINCT sale_group_id) AS qty
                              FROM sales WHERE kind <> 'return' AND customer_name IS NOT NULL AND customer_name <> ''
                                AND business_date >= @p0 AND business_date <= @p1
                              GROUP BY customer_name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static List<NameTotal> PayrollByUser(string from, string to)
        {
            return Db.Query(@"SELECT COALESCE(u.name, 'موظف محذوف') AS name,
                                     SUM(CASE WHEN p.kind = 'salary' THEN p.amount ELSE 0 END) AS total,
                                     SUM(CASE WHEN p.kind = 'advance' THEN p.amount ELSE 0 END) AS qty
                              FROM payroll p LEFT JOIN users u ON u.id = p.user_id
                              WHERE p.business_date >= @p0 AND p.business_date <= @p1
                              GROUP BY u.name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static List<NameTotal> ConsumptionByUser(string from, string to)
        {
            return Db.Query(@"SELECT COALESCE(u.name, 'موظف محذوف') AS name, SUM(c.total) AS total, SUM(c.qty) AS qty
                              FROM consumption c LEFT JOIN users u ON u.id = c.user_id
                              WHERE c.business_date >= @p0 AND c.business_date <= @p1
                              GROUP BY u.name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static List<NameTotal> ConsumptionByMaterial(string from, string to)
        {
            return Db.Query(@"SELECT material_name AS name, SUM(total) AS total, SUM(qty) AS qty
                              FROM consumption WHERE business_date >= @p0 AND business_date <= @p1
                              GROUP BY material_name ORDER BY total DESC", r => new NameTotal
            {
                Name = Db.S(r, "name"),
                Total = Db.D(r, "total"),
                Quantity = Db.D(r, "qty")
            }, from, to);
        }

        public static FinanceSummary Finance(string from, string to)
        {
            var summary = new FinanceSummary();
            summary.TreasuryIn = TreasuryRepo.InTotal(from, to);
            summary.TreasuryOut = TreasuryRepo.OutTotal(from, to);
            summary.Expenses = ExpenseRepo.Total(from, to);
            summary.Payroll = Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM payroll
                                                 WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            summary.SupplierPayments = Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM supplier_payments
                                                          WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            summary.ManagerReceipts = Db.ScalarDecimal(@"SELECT COALESCE(SUM(amount), 0) FROM manager_receipts
                                                         WHERE business_date >= @p0 AND business_date <= @p1", from, to);
            summary.Sales = ReportRepo.SalesTotal(from, to);
            summary.Returns = ReturnsTotal(from, to);
            summary.TreasuryBalance = TreasuryRepo.Balance();
            return summary;
        }

        public static List<ShiftReportRow> ShiftsIn(string from, string to, string cashier, string status)
        {
            var sql = @"SELECT sh.shift_id, sh.cashier_name, sh.business_date, sh.start_time, sh.end_time, sh.start_cash,
                               COALESCE(sh.counted_cash, 0) AS counted_cash, COALESCE(sh.expected_cash, 0) AS expected_cash, sh.status,
                               COALESCE((SELECT SUM(line_total - discount + tax_added) FROM sales s
                                          WHERE s.shift_id = sh.shift_id AND s.kind <> 'return'), 0) AS sales,
                               COALESCE((SELECT SUM(-line_total) FROM sales s
                                          WHERE s.shift_id = sh.shift_id AND s.kind = 'return'), 0) AS returns,
                               COALESCE((SELECT SUM(line_total - discount + tax_added) FROM sales s
                                          WHERE s.shift_id = sh.shift_id AND s.kind <> 'return' AND s.payment_method = 'cash'), 0)
                               + COALESCE((SELECT SUM(amount) FROM sale_payments sp
                                          WHERE sp.shift_id = sh.shift_id AND sp.method = 'cash'), 0) AS cash,
                               COALESCE((SELECT SUM(line_total - discount + tax_added) FROM sales s
                                          WHERE s.shift_id = sh.shift_id AND s.kind <> 'return' AND s.payment_method = 'transfer'), 0)
                               + COALESCE((SELECT SUM(amount) FROM sale_payments sp
                                          WHERE sp.shift_id = sh.shift_id AND sp.method = 'transfer'), 0) AS transfer,
                               COALESCE((SELECT SUM(amount) FROM expenses e
                                          WHERE e.shift_id = sh.shift_id), 0) AS expenses
                        FROM shifts sh
                        WHERE sh.business_date >= @p0 AND sh.business_date <= @p1";
            var args = new List<object> { from, to };
            if (!string.IsNullOrWhiteSpace(cashier))
            {
                sql += " AND sh.cashier_name LIKE @p" + args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                args.Add("%" + cashier.Trim() + "%");
            }
            if (!string.IsNullOrWhiteSpace(status))
            {
                sql += " AND sh.status = @p" + args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                args.Add(status);
            }
            sql += " ORDER BY sh.start_time DESC LIMIT 200";

            return Db.Query(sql, r => new ShiftReportRow
            {
                ShiftId = Db.S(r, "shift_id"),
                CashierName = Db.S(r, "cashier_name"),
                BusinessDate = Db.S(r, "business_date"),
                StartTime = Db.S(r, "start_time"),
                EndTime = Db.S(r, "end_time"),
                StartCash = Db.D(r, "start_cash"),
                CountedCash = Db.D(r, "counted_cash"),
                ExpectedCash = Db.D(r, "expected_cash"),
                Status = Db.S(r, "status"),
                Sales = Db.D(r, "sales"),
                Returns = Db.D(r, "returns"),
                Cash = Db.D(r, "cash"),
                Transfer = Db.D(r, "transfer"),
                Expenses = Db.D(r, "expenses")
            }, args.ToArray());
        }
    }
}
