using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Data.SQLite;
using CafeCashier.Services;

namespace CafeCashier.Data
{
    public class Material
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Unit { get; set; }
        public decimal Stock { get; set; }
        public decimal LowStock { get; set; }
        public decimal Cost { get; set; }
        public bool IsActive { get; set; }

        public bool IsLow { get { return LowStock > 0 && Stock <= LowStock; } }
        public decimal Value { get { return Stock * Cost; } }
        public string Label { get { return Name + " (" + Unit + ")"; } }
    }

    public class RecipeLine
    {
        public string Id { get; set; }
        public string ItemId { get; set; }
        public string MaterialId { get; set; }
        public string MaterialName { get; set; }
        public string Unit { get; set; }
        public decimal Qty { get; set; }
        public decimal Cost { get; set; }
    }

    public class Need
    {
        public string MaterialId { get; set; }
        public string MaterialName { get; set; }
        public string Unit { get; set; }
        public decimal Qty { get; set; }
    }

    public class Supplier
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Phone { get; set; }
        public string Notes { get; set; }
    }

    public class PurchaseLine
    {
        public string MaterialId { get; set; }
        public string MaterialName { get; set; }
        public decimal Qty { get; set; }
        public decimal UnitCost { get; set; }
        public string Unit { get; set; }
        public decimal LineTotal { get { return Qty * UnitCost; } }
    }

    public class PurchaseRow
    {
        public string Id { get; set; }
        public string InvoiceNo { get; set; }
        public string SupplierId { get; set; }
        public string SupplierName { get; set; }
        public string BusinessDate { get; set; }
        public decimal Total { get; set; }
        public decimal Paid { get; set; }
        public string Notes { get; set; }
        public DateTime CreatedAt { get; set; }

        public decimal Remaining { get { return Total - Paid; } }
    }

    public static class Units
    {
        public static readonly string[] All = new string[] { "كجم", "جرام", "لتر", "مل", "قطعة", "علبة", "كيس", "شيكارة" };
    }

    public static class StockRules
    {
        public static bool AllowSellingBeyondStock
        {
            get { return SettingsRepo.Get("allow_negative_stock", "0") == "1"; }
            set { SettingsRepo.Set("allow_negative_stock", value ? "1" : "0"); }
        }
    }

    public static class MaterialRepo
    {
        private static Material Map(SQLiteDataReader r)
        {
            return new Material
            {
                Id = Db.S(r, "id"),
                Name = Db.S(r, "name"),
                Unit = Db.S(r, "unit"),
                Stock = Db.D(r, "stock"),
                LowStock = Db.D(r, "low_stock"),
                Cost = Db.D(r, "cost"),
                IsActive = Db.B(r, "is_active")
            };
        }

        public static List<Material> All(bool includeInactive)
        {
            var sql = "SELECT * FROM materials";
            if (!includeInactive) sql += " WHERE is_active = 1";
            sql += " ORDER BY name";
            return Db.Query(sql, Map);
        }

        public static Material Get(string id)
        {
            return Db.QuerySingle("SELECT * FROM materials WHERE id = @p0", Map, id);
        }

        public static string Add(string name, string unit, decimal stock, decimal lowStock, decimal cost)
        {
            var id = "mat_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            Db.Exec(@"INSERT INTO materials(id, name, unit, stock, low_stock, cost, is_active, created_at)
                      VALUES(@p0, @p1, @p2, @p3, @p4, @p5, 1, @p6)",
                id, name, unit, stock, lowStock, cost, DateTime.Now);
            return id;
        }

        public static void Update(string id, string name, string unit, decimal lowStock, decimal cost)
        {
            Db.Exec("UPDATE materials SET name = @p1, unit = @p2, low_stock = @p3, cost = @p4 WHERE id = @p0",
                id, name, unit, lowStock, cost);
        }

        public static void SetStock(string id, decimal stock)
        {
            var before = Db.ScalarDecimal("SELECT stock FROM materials WHERE id = @p0", id);
            Db.Exec("UPDATE materials SET stock = @p1 WHERE id = @p0", id, stock);
            StockMoveRepo.Record(id, NameOf(id), stock - before, "adjust", "تعديل الرصيد يدوياً");
        }

        public static void Adjust(string id, decimal delta)
        {
            Db.Exec("UPDATE materials SET stock = stock + @p1 WHERE id = @p0", id, delta);
            StockMoveRepo.Record(id, NameOf(id), delta, "adjust", "تعديل يدوي");
        }

        private static string NameOf(string id)
        {
            var name = Db.ScalarString("SELECT name FROM materials WHERE id = @p0", id);
            return name ?? "";
        }

        public static void Deactivate(string id)
        {
            Db.Exec("UPDATE materials SET is_active = 0 WHERE id = @p0", id);
        }

        public static List<Material> Low()
        {
            return Db.Query("SELECT * FROM materials WHERE is_active = 1 AND low_stock > 0 AND stock <= low_stock ORDER BY name", Map);
        }

        public static decimal TotalValue()
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(stock * cost), 0) FROM materials WHERE is_active = 1");
        }

        public static int Count()
        {
            return Db.ScalarInt("SELECT COUNT(*) FROM materials WHERE is_active = 1");
        }
    }

    public static class RecipeRepo
    {
        private static RecipeLine Map(SQLiteDataReader r)
        {
            return new RecipeLine
            {
                Id = Db.S(r, "id"),
                ItemId = Db.S(r, "item_id"),
                MaterialId = Db.S(r, "material_id"),
                Qty = Db.D(r, "qty")
            };
        }

        public static List<RecipeLine> ForItem(string itemId)
        {
            var rows = Db.Query("SELECT * FROM recipes WHERE item_id = @p0 ORDER BY id", Map, itemId);
            var materials = MaterialRepo.All(true).ToDictionary(m => m.Id, m => m);
            foreach (var row in rows)
            {
                Material material;
                if (materials.TryGetValue(row.MaterialId, out material))
                {
                    row.MaterialName = material.Name;
                    row.Unit = material.Unit;
                    row.Cost = material.Cost;
                }
                else
                {
                    row.MaterialName = "مادة محذوفة";
                    row.Unit = "";
                }
            }
            return rows;
        }

        public static void Set(string itemId, string materialId, decimal qty)
        {
            Db.Exec("DELETE FROM recipes WHERE item_id = @p0 AND material_id = @p1", itemId, materialId);
            if (qty <= 0) return;
            Db.Exec("INSERT INTO recipes(id, item_id, material_id, qty) VALUES(@p0, @p1, @p2, @p3)",
                "rec_" + Guid.NewGuid().ToString("N").Substring(0, 12), itemId, materialId, qty);
        }

        public static void Remove(string id)
        {
            Db.Exec("DELETE FROM recipes WHERE id = @p0", id);
        }

        public static decimal CostOf(string itemId)
        {
            var rows = ForItem(itemId);
            return rows.Sum(r => r.Qty * r.Cost);
        }

        public static List<Need> Requirements(string itemId, decimal portions)
        {
            var needs = new List<Need>();
            if (string.IsNullOrEmpty(itemId) || portions <= 0) return needs;
            foreach (var line in ForItem(itemId))
            {
                needs.Add(new Need
                {
                    MaterialId = line.MaterialId,
                    MaterialName = line.MaterialName,
                    Unit = line.Unit,
                    Qty = line.Qty * portions
                });
            }
            return needs;
        }
    }

    public static class SupplierRepo
    {
        private static Supplier Map(SQLiteDataReader r)
        {
            return new Supplier
            {
                Id = Db.S(r, "id"),
                Name = Db.S(r, "name"),
                Phone = Db.S(r, "phone"),
                Notes = Db.S(r, "notes")
            };
        }

        public static List<Supplier> All()
        {
            return Db.Query("SELECT * FROM suppliers ORDER BY name", Map);
        }

        public static Supplier Get(string id)
        {
            return Db.QuerySingle("SELECT * FROM suppliers WHERE id = @p0", Map, id);
        }

        public static string Add(string name, string phone, string notes)
        {
            var id = "sup_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            Db.Exec("INSERT INTO suppliers(id, name, phone, notes, created_at) VALUES(@p0, @p1, @p2, @p3, @p4)",
                id, name, phone, notes, DateTime.Now);
            return id;
        }

        public static void Update(string id, string name, string phone, string notes)
        {
            Db.Exec("UPDATE suppliers SET name = @p1, phone = @p2, notes = @p3 WHERE id = @p0", id, name, phone, notes);
        }
    }

    public class SupplierStatementLine
    {
        public DateTime At { get; set; }
        public string BusinessDate { get; set; }
        public string Kind { get; set; }
        public string Reference { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public decimal Balance { get; set; }

        public string KindLabel
        {
            get
            {
                if (Kind == "payment") return "دفعة";
                if (Kind == "return") return "مرتجع";
                return "فاتورة";
            }
        }
    }

    public class SuggestedLine
    {
        public string MaterialId { get; set; }
        public string MaterialName { get; set; }
        public string Unit { get; set; }
        public decimal Stock { get; set; }
        public decimal LowStock { get; set; }
        public decimal Qty { get; set; }
        public decimal LastCost { get; set; }
    }

    public static class SupplierAccountRepo
    {
        /// <summary>What the shop owes a supplier: purchases minus what came back and what was paid.</summary>
        public static decimal Balance(string supplierId)
        {
            var purchases = Db.ScalarDecimal("SELECT COALESCE(SUM(total), 0) FROM purchases WHERE supplier_id = @p0", supplierId);
            var returns = Db.ScalarDecimal("SELECT COALESCE(SUM(total), 0) FROM purchase_returns WHERE supplier_id = @p0", supplierId);
            var payments = Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM supplier_payments WHERE supplier_id = @p0", supplierId);
            return purchases - returns - payments;
        }

        public static decimal PaidTotal(string supplierId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM supplier_payments WHERE supplier_id = @p0", supplierId);
        }

        public static decimal ReturnedTotal(string supplierId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(total), 0) FROM purchase_returns WHERE supplier_id = @p0", supplierId);
        }

        /// <summary>
        /// The whole account in date order with a running balance: invoices add, returns and payments
        /// take away, so the last line is what is still owed.
        /// </summary>
        public static List<SupplierStatementLine> Statement(string supplierId)
        {
            var rows = new List<SupplierStatementLine>();
            foreach (var row in Db.Query("SELECT invoice_no, business_date, total, created_at FROM purchases WHERE supplier_id = @p0",
                r => new SupplierStatementLine
                {
                    At = Db.Dt(r, "created_at"),
                    BusinessDate = Db.S(r, "business_date"),
                    Kind = "purchase",
                    Reference = Db.S(r, "invoice_no"),
                    Debit = Db.D(r, "total")
                }, supplierId))
                rows.Add(row);

            foreach (var row in Db.Query("SELECT notes, business_date, total, created_at FROM purchase_returns WHERE supplier_id = @p0",
                r => new SupplierStatementLine
                {
                    At = Db.Dt(r, "created_at"),
                    BusinessDate = Db.S(r, "business_date"),
                    Kind = "return",
                    Reference = Db.S(r, "notes"),
                    Credit = Db.D(r, "total")
                }, supplierId))
                rows.Add(row);

            foreach (var row in Db.Query("SELECT notes, business_date, amount, created_at FROM supplier_payments WHERE supplier_id = @p0",
                r => new SupplierStatementLine
                {
                    At = Db.Dt(r, "created_at"),
                    BusinessDate = Db.S(r, "business_date"),
                    Kind = "payment",
                    Reference = Db.S(r, "notes"),
                    Credit = Db.D(r, "amount")
                }, supplierId))
                rows.Add(row);

            rows.Sort(delegate (SupplierStatementLine a, SupplierStatementLine b) { return a.At.CompareTo(b.At); });
            var balance = 0m;
            foreach (var row in rows)
            {
                balance += row.Debit - row.Credit;
                row.Balance = balance;
            }
            return rows;
        }

        /// <summary>
        /// A payment to a supplier: the payment, the money leaving the main treasury and the admin
        /// expense that records it are written in one transaction, so the supplier's debt, the
        /// treasury and the expense log can never disagree. Deleting that expense undoes all three.
        /// </summary>
        public static string Pay(string supplierId, decimal amount, string method, string notes)
        {
            if (string.IsNullOrEmpty(supplierId)) throw new InvalidOperationException("اختر مورداً أولاً");
            if (amount <= 0m) throw new InvalidOperationException("أدخل مبلغاً أكبر من صفر");
            string id = null;
            Db.Tx(conn => { id = WritePayment(conn, supplierId, amount, method, notes, null); });
            return id;
        }

        /// <summary>
        /// Writes one payment into an open transaction: the payment row, the money leaving the main
        /// treasury and the admin expense that records it. A purchase invoice that carries a paid
        /// amount goes through here too, so the invoice, the payment log, the treasury and the
        /// expense can never disagree.
        /// </summary>
        public static string WritePayment(SQLiteConnection conn, string supplierId, decimal amount, string method, string notes, string purchaseId)
        {
            var supplier = SupplierRepo.Get(supplierId);
            var name = supplier != null ? supplier.Name : "";
            var id = "sp_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var text = string.IsNullOrWhiteSpace(notes) ? "دفعة لمورد " + name : notes;
            var date = BusinessDate.Key();
            var now = DateTime.Now;
            using (var cmd = Db.Cmd(conn, @"INSERT INTO supplier_payments(id, supplier_id, amount, method, business_date, notes, created_at, purchase_id)
                                            VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)",
                id, supplierId, amount, string.IsNullOrEmpty(method) ? "cash" : method, date, text, now, purchaseId))
                cmd.ExecuteNonQuery();
            using (var cmd = Db.Cmd(conn, @"INSERT INTO treasury_moves(id, kind, amount, reason, business_date, created_at, payment_id)
                                            VALUES(@p0, 'out', @p1, @p2, @p3, @p4, @p5)",
                "trs_" + Guid.NewGuid().ToString("N").Substring(0, 12), amount, "دفعة لمورد " + name, date, now, id))
                cmd.ExecuteNonQuery();
            using (var cmd = Db.Cmd(conn, @"INSERT INTO expenses(id, category, description, amount, business_date, shift_id, created_at, supplier_payment_id)
                                            VALUES(@p0, 'مدفوعات الموردين', @p1, @p2, @p3, NULL, @p4, @p5)",
                "exp_" + Guid.NewGuid().ToString("N").Substring(0, 12), "دفعة لمورد " + name, amount, date, now, id))
                cmd.ExecuteNonQuery();
            AuditRepo.Write(conn, Session.Name, "suppliers", "supplier_payment",
                "دفعة لمورد " + name + " بمبلغ " + Money.Format(amount) + " من الخزنة الرئيسية");
            return id;
        }

        /// <summary>
        /// Sending goods back to a supplier: the shelf loses them, a stock movement records it, and
        /// the supplier's balance drops by what the return is worth.
        /// </summary>
        public static string ReturnPurchase(string purchaseId, List<PurchaseLine> lines, string notes)
        {
            if (string.IsNullOrEmpty(purchaseId)) throw new InvalidOperationException("اختر فاتورة شراء أولاً");
            if (lines == null || lines.Count == 0) throw new InvalidOperationException("أضف بنداً واحداً على الأقل للمرتجع");
            var purchase = Db.QuerySingle("SELECT supplier_id FROM purchases WHERE id = @p0",
                r => Db.S(r, "supplier_id"), purchaseId);
            var total = lines.Sum(l => l.LineTotal);
            var id = "pr_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var reason = string.IsNullOrWhiteSpace(notes) ? "مرتجع مشتريات" : notes;

            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO purchase_returns(id, purchase_id, supplier_id, business_date, total, notes, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                    id, purchaseId, purchase ?? "", BusinessDate.Key(), total, reason, DateTime.Now))
                    cmd.ExecuteNonQuery();

                foreach (var line in lines)
                {
                    using (var cmd = Db.Cmd(conn, @"INSERT INTO purchase_return_lines(id, return_id, material_id, material_name, qty, unit_cost, line_total)
                                                    VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                        "prl_" + Guid.NewGuid().ToString("N").Substring(0, 12), id, line.MaterialId, line.MaterialName,
                        line.Qty, line.UnitCost, line.LineTotal))
                        cmd.ExecuteNonQuery();

                    using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = stock - @p1 WHERE id = @p0", line.MaterialId, line.Qty))
                        cmd.ExecuteNonQuery();

                    StockMoveRepo.Record(conn, line.MaterialId, line.MaterialName, -line.Qty, "purchase_return", reason);
                }
            });

            return id;
        }

        /// <summary>What to order: everything at or under its threshold, topped up to twice the threshold.</summary>
        public static List<SuggestedLine> Suggested()
        {
            var rows = Db.Query(@"SELECT id, name, unit, stock, low_stock, cost FROM materials
                                  WHERE is_active = 1 AND low_stock > 0 AND stock <= low_stock
                                  ORDER BY (stock - low_stock), name", r => new SuggestedLine
            {
                MaterialId = Db.S(r, "id"),
                MaterialName = Db.S(r, "name"),
                Unit = Db.S(r, "unit"),
                Stock = Db.D(r, "stock"),
                LowStock = Db.D(r, "low_stock"),
                LastCost = Db.D(r, "cost"),
                Qty = 0m
            });
            foreach (var row in rows)
            {
                var target = row.LowStock * 2m;
                var qty = target - row.Stock;
                row.Qty = qty > 0m ? Math.Ceiling(qty) : row.LowStock;
            }
            return rows;
        }
    }

    public static class PurchaseRepo
    {
        private static PurchaseRow Map(SQLiteDataReader r)
        {
            return new PurchaseRow
            {
                Id = Db.S(r, "id"),
                InvoiceNo = Db.S(r, "invoice_no"),
                SupplierId = Db.S(r, "supplier_id"),
                BusinessDate = Db.S(r, "business_date"),
                Total = Db.D(r, "total"),
                Paid = Db.D(r, "paid"),
                Notes = Db.S(r, "notes"),
                CreatedAt = Db.Dt(r, "created_at")
            };
        }

        public static string Add(string supplierId, string invoiceNo, decimal paid, string notes, List<PurchaseLine> lines)
        {
            if (lines == null || lines.Count == 0) throw new InvalidOperationException("أضف بنداً واحداً على الأقل للفاتورة.");
            var total = lines.Sum(l => l.LineTotal);
            var id = "pur_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var businessDate = BusinessDate.Key();

            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO purchases(id, invoice_no, supplier_id, business_date, total, paid, notes, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)",
                    id, invoiceNo ?? "", supplierId, businessDate, total, paid, notes ?? "", DateTime.Now))
                    cmd.ExecuteNonQuery();

                foreach (var line in lines)
                {
                    string unit = line.Unit;
                    if (string.IsNullOrEmpty(unit))
                    {
                        using (var ucmd = Db.Cmd(conn, "SELECT unit FROM materials WHERE id = @p0", line.MaterialId))
                        {
                            var found = ucmd.ExecuteScalar();
                            unit = found == null || found == DBNull.Value ? "" : Convert.ToString(found);
                        }
                    }
                    using (var cmd = Db.Cmd(conn, @"INSERT INTO purchase_lines(id, purchase_id, material_id, material_name, qty, unit_cost, line_total, unit)
                                                    VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)",
                        "pl_" + Guid.NewGuid().ToString("N").Substring(0, 12), id, line.MaterialId, line.MaterialName,
                        line.Qty, line.UnitCost, line.LineTotal, unit ?? ""))
                        cmd.ExecuteNonQuery();

                    using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = stock + @p1, cost = @p2 WHERE id = @p0",
                        line.MaterialId, line.Qty, line.UnitCost))
                        cmd.ExecuteNonQuery();

                    StockMoveRepo.Record(conn, line.MaterialId, line.MaterialName, line.Qty, "purchase", "فاتورة " + (string.IsNullOrWhiteSpace(invoiceNo) ? "بدون رقم" : invoiceNo));
                }

                // a paid amount on the invoice is a real payment: the same chain as the payments tab,
                // so the invoice, the payment log, the treasury, the expense and the debt all agree
                if (paid > 0m)
                {
                    SupplierAccountRepo.WritePayment(conn, supplierId, paid, "cash",
                        "مدفوع مع فاتورة " + (string.IsNullOrWhiteSpace(invoiceNo) ? "بدون رقم" : invoiceNo), id);
                }
            });

            return id;
        }

        public static List<PurchaseRow> Between(string from, string to, int limit)
        {
            var rows = Db.Query(@"SELECT * FROM purchases WHERE business_date >= @p0 AND business_date <= @p1
                                  ORDER BY created_at DESC LIMIT @p2", Map, from, to, limit);
            var suppliers = SupplierRepo.All().ToDictionary(s => s.Id, s => s.Name);
            foreach (var row in rows)
            {
                string name;
                row.SupplierName = row.SupplierId != null && suppliers.TryGetValue(row.SupplierId, out name) ? name : "بدون مورد";
            }
            return rows;
        }

        public static List<PurchaseLine> Lines(string purchaseId)
        {
            return Db.Query(@"SELECT material_id, material_name, qty, unit_cost, unit FROM purchase_lines
                              WHERE purchase_id = @p0 ORDER BY id", r => new PurchaseLine
            {
                MaterialId = Db.S(r, "material_id"),
                MaterialName = Db.S(r, "material_name"),
                Qty = Db.D(r, "qty"),
                UnitCost = Db.D(r, "unit_cost"),
                Unit = Db.S(r, "unit")
            }, purchaseId);
        }

        public static List<PurchaseRow> ForSupplier(string supplierId, int limit)
        {
            var rows = Db.Query(@"SELECT * FROM purchases WHERE supplier_id = @p0
                                  ORDER BY created_at DESC LIMIT @p1", Map, supplierId, limit);
            foreach (var row in rows) row.SupplierName = "";
            return rows;
        }

        public static decimal TotalFor(string supplierId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(total), 0) FROM purchases WHERE supplier_id = @p0", supplierId);
        }

        public static decimal PaidFor(string supplierId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(paid), 0) FROM purchases WHERE supplier_id = @p0", supplierId);
        }

        public static decimal TotalBetween(string from, string to)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(total), 0) FROM purchases WHERE business_date >= @p0 AND business_date <= @p1", from, to);
        }
    }

    public static class StockService
    {
        /// <summary>Totals the raw materials a set of order lines needs.</summary>
        public static List<Need> Requirements(IEnumerable<Tuple<string, decimal>> itemAndQty)
        {
            var totals = new Dictionary<string, Need>();
            foreach (var pair in itemAndQty)
            {
                foreach (var need in RecipeRepo.Requirements(pair.Item1, pair.Item2))
                {
                    Need existing;
                    if (totals.TryGetValue(need.MaterialId, out existing)) existing.Qty += need.Qty;
                    else totals[need.MaterialId] = need;
                }
            }
            return totals.Values.ToList();
        }

        public static string ShortageText(List<Need> needs)
        {
            var names = new List<string>();
            foreach (var need in needs)
            {
                var material = MaterialRepo.Get(need.MaterialId);
                if (material == null) continue;
                if (material.Stock < need.Qty)
                    names.Add(material.Name + " (متاح " + Money.Format(material.Stock) + " " + material.Unit + ")");
            }
            if (names.Count == 0) return null;
            var text = new StringBuilder("الرصيد غير كافٍ من: ");
            text.Append(string.Join("، ", names.ToArray()));
            return text.ToString();
        }

        public static void Apply(SQLiteConnection conn, List<Need> needs)
        {
            foreach (var need in needs)
            {
                using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = stock - @p1 WHERE id = @p0", need.MaterialId, need.Qty))
                    cmd.ExecuteNonQuery();

                StockMoveRepo.Record(conn, need.MaterialId, need.MaterialName, -need.Qty, "sale", "بيع");
            }
        }

        /// <summary>The shelf takes materials back when an order is refunded.</summary>
        public static void Restore(SQLiteConnection conn, List<Need> needs, string reason)
        {
            foreach (var need in needs)
            {
                using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = stock + @p1 WHERE id = @p0", need.MaterialId, need.Qty))
                    cmd.ExecuteNonQuery();

                StockMoveRepo.Record(conn, need.MaterialId, need.MaterialName, need.Qty, "return", reason ?? "استرجاع");
            }
        }
    }

    public class StockMove
    {
        public string Id { get; set; }
        public string MaterialId { get; set; }
        public string MaterialName { get; set; }
        public decimal Delta { get; set; }
        public decimal Balance { get; set; }
        public string Unit { get; set; }
        public string Kind { get; set; }
        public string Reason { get; set; }
        public DateTime CreatedAt { get; set; }
        public string BusinessDate { get; set; }

        public string KindLabel
        {
            get
            {
                if (Kind == "sale") return "بيع";
                if (Kind == "return") return "استرجاع";
                if (Kind == "purchase") return "توريد";
                if (Kind == "purchase_return") return "مرتجع مشتريات";
                if (Kind == "consumption") return "استهلاك";
                if (Kind == "count") return "جرد";
                return "تعديل";
            }
        }
    }

    /// <summary>
    /// Every change to a material's stock is written here with what moved it and why, so a shelf
    /// that does not add up can be traced back to the sale, the delivery or the hand edit.
    /// </summary>
    public static class StockMoveRepo
    {
        private static StockMove Map(SQLiteDataReader r)
        {
            return new StockMove
            {
                Id = Db.S(r, "id"),
                MaterialId = Db.S(r, "material_id"),
                MaterialName = Db.S(r, "material_name"),
                Delta = Db.D(r, "delta"),
                Balance = Db.DNull(r, "balance") ?? 0m,
                Unit = Db.S(r, "unit"),
                Kind = Db.S(r, "kind"),
                Reason = Db.S(r, "reason"),
                CreatedAt = Db.Dt(r, "created_at"),
                BusinessDate = Db.S(r, "business_date")
            };
        }

        public static void Record(string materialId, string materialName, decimal delta, string kind, string reason)
        {
            using (var conn = Db.Open())
            {
                Record(conn, materialId, materialName, delta, kind, reason);
            }
        }

        public static void Record(SQLiteConnection conn, string materialId, string materialName, decimal delta, string kind, string reason)
        {
            if (Math.Abs(delta) < 0.0000001m) return;
            // The balance is read inside the same write, so the log can never disagree with the shelf.
            decimal balance = 0m;
            var unit = "";
            using (var read = Db.Cmd(conn, "SELECT COALESCE(stock, 0) AS stock, COALESCE(unit, '') AS unit FROM materials WHERE id = @p0", materialId))
            using (var r = read.ExecuteReader())
            {
                if (r.Read())
                {
                    balance = Convert.ToDecimal(r.GetDouble(0));
                    unit = r.IsDBNull(1) ? "" : r.GetString(1);
                }
            }
            using (var cmd = Db.Cmd(conn, @"INSERT INTO stock_moves(id, material_id, material_name, delta, balance, unit, kind, reason, business_date, created_at)
                                            VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9)",
                "sm_" + Guid.NewGuid().ToString("N").Substring(0, 12), materialId, materialName ?? "", delta, balance, unit,
                kind ?? "adjust", reason ?? "", BusinessDate.Key(), DateTime.Now))
                cmd.ExecuteNonQuery();
        }

        public static List<StockMove> Recent(int limit)
        {
            return Db.Query("SELECT * FROM stock_moves ORDER BY created_at DESC, rowid DESC LIMIT @p0", Map, limit <= 0 ? 200 : limit);
        }

        public static List<StockMove> ForDay(string businessDate)
        {
            return Db.Query("SELECT * FROM stock_moves WHERE business_date = @p0 ORDER BY created_at DESC, rowid DESC", Map, businessDate);
        }

        /// <summary>One row per movement, with a byte-order mark so Excel opens the Arabic properly.</summary>
        public static string ToCsv(IList<StockMove> rows)
        {
            var text = new StringBuilder();
            text.AppendLine("التاريخ,الوقت,المادة,الحركة,النوع,السبب");
            foreach (var row in rows)
            {
                text.AppendLine(string.Join(",", new[]
                {
                    row.CreatedAt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    row.CreatedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                    Csv(row.MaterialName),
                    row.Delta.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                    row.KindLabel,
                    Csv(row.Reason)
                }));
            }
            return text.ToString();
        }

        private static string Csv(string value)
        {
            value = value ?? "";
            if (value.IndexOf(',') >= 0 || value.IndexOf('"') >= 0 || value.IndexOf('\n') >= 0)
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
        }

        public static string Export(string businessDate)
        {
            var rows = ForDay(businessDate);
            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CafeCashier", "exports");
            System.IO.Directory.CreateDirectory(folder);
            var file = System.IO.Path.Combine(folder, "stock-moves-" + businessDate + "-" + DateTime.Now.ToString("HHmmss") + ".csv");
            System.IO.File.WriteAllText(file, ToCsv(rows), new UTF8Encoding(true));
            return file;
        }
    }

    public class PurchaseReturnRow
    {
        public string Id { get; set; }
        public string SupplierName { get; set; }
        public decimal Total { get; set; }
        public string BusinessDate { get; set; }
        public string Notes { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public static class PurchaseReturnRepo
    {
        public static List<PurchaseReturnRow> Recent(int limit)
        {
            return Db.Query(@"SELECT r.id, r.total, r.business_date, r.notes, r.created_at, COALESCE(s.name, '') AS supplier_name
                              FROM purchase_returns r LEFT JOIN suppliers s ON s.id = r.supplier_id
                              ORDER BY r.created_at DESC LIMIT @p0", r => new PurchaseReturnRow
            {
                Id = Db.S(r, "id"),
                SupplierName = Db.S(r, "supplier_name"),
                Total = Db.D(r, "total"),
                BusinessDate = Db.S(r, "business_date"),
                Notes = Db.S(r, "notes"),
                CreatedAt = Db.Dt(r, "created_at")
            }, limit);
        }
    }

    public class SupplierPaymentRow
    {
        public string Id { get; set; }
        public string SupplierName { get; set; }
        public decimal Amount { get; set; }
        public string Method { get; set; }
        public string BusinessDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Notes { get; set; }
        public string MethodLabel { get { return Method == "transfer" ? "تحويل" : "نقداً"; } }
    }

    public static class SupplierPaymentLog
    {
        public static List<SupplierPaymentRow> Recent(int limit)
        {
            return Db.Query(@"SELECT p.id, p.amount, p.method, p.business_date, p.notes, p.created_at, COALESCE(s.name, '') AS supplier_name
                              FROM supplier_payments p LEFT JOIN suppliers s ON s.id = p.supplier_id
                              ORDER BY p.created_at DESC LIMIT @p0", r => new SupplierPaymentRow
            {
                Id = Db.S(r, "id"),
                SupplierName = Db.S(r, "supplier_name"),
                Amount = Db.D(r, "amount"),
                Method = Db.S(r, "method"),
                BusinessDate = Db.S(r, "business_date"),
                Notes = Db.S(r, "notes"),
                CreatedAt = Db.Dt(r, "created_at")
            }, limit);
        }
    }

    public class AuditRow
    {
        public DateTime At { get; set; }
        public string UserName { get; set; }
        public string Section { get; set; }
        public string Action { get; set; }
        public string Details { get; set; }
    }

    /// <summary>
    /// One line for every money-moving change that is reversed or recorded on purpose, written in the
    /// same transaction as the change so the log can never claim something that did not happen.
    /// </summary>
    /// <summary>One part of a payment: how much came in, and by which way.</summary>
    public class SalePart
    {
        public string Method { get; set; }
        public decimal Amount { get; set; }

        public SalePart() { Method = "cash"; }
        public SalePart(string method, decimal amount) { Method = method; Amount = amount; }
    }

    /// <summary>
    /// The parts of a split payment, kept beside the sale rows so the invoice still reads as one
    /// sale while each way of paying is counted on its own in the shift and in the reports.
    /// </summary>
    public static class SalePaymentsRepo
    {
        public static void Validate(IList<SalePart> parts, decimal expected)
        {
            if (parts == null || parts.Count < 2)
                throw new InvalidOperationException("الدفع المقسّم يحتاج جزئين على الأقل");
            var sum = 0m;
            foreach (var part in parts)
            {
                if (part == null) continue;
                if (part.Amount <= 0m) throw new InvalidOperationException("كل جزء في الدفع المقسّم لازم يكون أكبر من صفر");
                if (part.Method != "cash" && part.Method != "transfer" && part.Method != "other")
                    throw new InvalidOperationException("طريقة دفع غير معروفة في التقسيم: " + part.Method);
                sum += part.Amount;
            }
            if (sum != expected)
                throw new InvalidOperationException("أجزاء الدفع " + sum.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + " لا تساوي المطلوب " + expected.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        public static void Write(SQLiteConnection conn, string groupId, string invoiceNo, IList<SalePart> parts,
            string businessDate, string shiftId)
        {
            if (parts == null || parts.Count == 0) return;
            foreach (var part in parts)
            {
                if (part == null || part.Amount == 0m) continue;
                using (var cmd = Db.Cmd(conn, @"INSERT INTO sale_payments(id, sale_group_id, invoice_no, method, amount, business_date, shift_id, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)",
                    "sp_" + Guid.NewGuid().ToString("N").Substring(0, 12), groupId, invoiceNo, part.Method, part.Amount,
                    businessDate, shiftId, DateTime.Now))
                    cmd.ExecuteNonQuery();
            }
        }

        /// <summary>What is still standing of a split sale: the parts it was taken in, minus what was refunded.</summary>
        public static List<SalePart> ForGroup(string groupId)
        {
            var parts = new List<SalePart>();
            if (string.IsNullOrEmpty(groupId)) return parts;
            foreach (var part in Db.Query("SELECT method, SUM(amount) AS amt FROM sale_payments WHERE sale_group_id = @p0 GROUP BY method",
                r => new SalePart { Method = Db.S(r, "method"), Amount = Db.D(r, "amt") }, groupId))
            {
                if (part.Amount != 0m) parts.Add(part);
            }
            return parts;
        }

        /// <summary>
        /// A refund split the way the invoice was taken: each part gets its share of the amount and
        /// the last one carries the rounding, so the refund adds back to the invoice exactly.
        /// </summary>
        public static List<SalePart> Refund(IList<SalePart> original, decimal amount)
        {
            var result = new List<SalePart>();
            if (original == null || original.Count == 0 || amount <= 0m) return result;
            var whole = 0m;
            foreach (var part in original) whole += part.Amount;
            if (whole <= 0m) return result;

            var left = amount;
            for (var i = 0; i < original.Count; i++)
            {
                decimal share;
                if (i == original.Count - 1) share = left;
                else
                {
                    share = Math.Round(amount * original[i].Amount / whole, 2);
                    if (share > left) share = left;
                }
                left -= share;
                if (share > 0m) result.Add(new SalePart(original[i].Method, -share));
            }
            return result;
        }
    }

    /// <summary>One invoice on the sales page: the whole sale grouped, not its separate lines.</summary>
    public class SaleInvoice
    {
        public string GroupId { get; set; }
        public string InvoiceNo { get; set; }
        public string TableName { get; set; }
        public string CustomerName { get; set; }
        public string PaymentMethod { get; set; }
        public string BusinessDate { get; set; }
        public DateTime ClosedAt { get; set; }
        public decimal Total { get; set; }
        public int Lines { get; set; }
        public bool HasReturn { get; set; }
    }

    /// <summary>Reads the closed sales as invoices, one row per sale, for the sales page.</summary>
    public static class SalesBook
    {
        public static string PaymentLabel(string method)
        {
            switch ((method ?? "").Trim().ToLowerInvariant())
            {
                case "cash": return "نقدي";
                case "transfer": return "تحويل";
                case "mixed": return "تقسيم";
                case "": return "";
                default: return method;
            }
        }

        public static List<SaleInvoice> Invoices(string from, string to)
        {
            return Db.Query(@"SELECT COALESCE(NULLIF(sale_group_id, ''), invoice_no) AS gid,
                                     MIN(invoice_no) AS inv,
                                     MIN(closed_at) AS closed,
                                     MIN(business_date) AS bd,
                                     MIN(COALESCE(table_name, '')) AS tname,
                                     MIN(COALESCE(customer_name, '')) AS cname,
                                     MIN(payment_method) AS pm,
                                     SUM(line_total - discount + tax_added) AS total,
                                     COUNT(*) AS ln,
                                     SUM(CASE WHEN kind = 'return' THEN 1 ELSE 0 END) AS rets
                              FROM sales
                              WHERE business_date >= @p0 AND business_date <= @p1
                              GROUP BY gid
                              ORDER BY closed DESC",
                r => new SaleInvoice
                {
                    GroupId = Db.S(r, "gid"),
                    InvoiceNo = Db.S(r, "inv"),
                    ClosedAt = Db.Dt(r, "closed"),
                    BusinessDate = Db.S(r, "bd"),
                    TableName = Db.S(r, "tname"),
                    CustomerName = Db.S(r, "cname"),
                    PaymentMethod = Db.S(r, "pm"),
                    Total = Db.D(r, "total"),
                    Lines = Db.I(r, "ln"),
                    HasReturn = Db.I(r, "rets") > 0
                }, from, to);
        }
    }

    public static class AuditRepo
    {
        public static void Write(SQLiteConnection conn, string userName, string section, string action, string details)
        {
            using (var cmd = Db.Cmd(conn, @"INSERT INTO audit_log(id, at, user_name, section, action, details)
                                            VALUES(@p0, @p1, @p2, @p3, @p4, @p5)",
                "aud_" + Guid.NewGuid().ToString("N").Substring(0, 12), DateTime.Now, userName ?? "", section ?? "", action ?? "", details ?? ""))
                cmd.ExecuteNonQuery();
        }

        /// <summary>The sections that actually have lines, so the log's filter offers real choices.</summary>
        public static List<string> Sections()
        {
            return Db.Query("SELECT DISTINCT section FROM audit_log WHERE section IS NOT NULL AND section <> '' ORDER BY section",
                r => Db.S(r, "section"));
        }

        public static string SectionLabel(string key)
        {
            switch ((key ?? "").Trim().ToLowerInvariant())
            {
                case "items": return "الأصناف";
                case "inventory": return "المخزون";
                case "staff": return "الموظفون والرواتب";
                case "treasury": return "الخزنة";
                case "expenses": return "المصروفات";
                case "purchases": return "المشتريات";
                case "suppliers": return "الموردون";
                case "customers": return "العملاء";
                case "sales": return "المبيعات";
                case "pos": return "نقطة البيع";
                case "reports": return "التقارير";
                case "settings": return "الإعدادات";
                default: return key ?? "";
            }
        }

        /// <summary>The log stores action codes; the page shows them in Arabic.</summary>
        public static string ActionLabel(string key)
        {
            switch ((key ?? "").Trim().ToLowerInvariant())
            {
                case "save": return "حفظ";
                case "deactivate": return "تعطيل";
                case "salary": return "راتب";
                case "advance": return "سلفة";
                case "consumption": return "استهلاك";
                case "supplier_pay": return "دفعة مورد";
                case "supplier_payment": return "دفعة مورد";
                case "expense": return "مصروف";
                case "expense_delete": return "حذف مصروف";
                case "treasury": return "حركة خزنة";
                case "manager_receipt": return "استلام المدير";
                case "count": return "جرد";
                case "purchase": return "فاتورة شراء";
                case "purchase_return": return "مرتجع مشتريات";
                case "sale": return "فاتورة بيع";
                case "return": return "مرتجع بيع";
                case "settings": return "إعدادات";
                case "restore": return "استرجاع نسخة";
                case "backup": return "نسخة احتياطية";
                default: return key ?? "";
            }
        }

        /// <summary>Reads the log by date range, user, section and text. Empty values mean no filter.</summary>
        public static List<AuditRow> Query(string from, string to, string user, string section, string search, int limit)
        {
            return Db.Query(@"SELECT at, user_name, section, action, details FROM audit_log
                              WHERE (@p0 = '' OR substr(at, 1, 10) >= @p0)
                                AND (@p1 = '' OR substr(at, 1, 10) <= @p1)
                                AND (@p2 = '' OR user_name LIKE '%' || @p2 || '%')
                                AND (@p3 = '' OR section = @p3)
                                AND (@p4 = '' OR details LIKE '%' || @p4 || '%' OR action LIKE '%' || @p4 || '%')
                              ORDER BY at DESC LIMIT @p5", r => new AuditRow
            {
                At = Db.Dt(r, "at"),
                UserName = Db.S(r, "user_name"),
                Section = Db.S(r, "section"),
                Action = Db.S(r, "action"),
                Details = Db.S(r, "details")
            }, from ?? "", to ?? "", user ?? "", section ?? "", search ?? "", limit);
        }

        public static List<AuditRow> Recent(string section, int limit)
        {
            return Db.Query(@"SELECT at, user_name, section, action, details FROM audit_log
                              WHERE (@p0 = '' OR section = @p0) ORDER BY at DESC LIMIT @p1", r => new AuditRow
            {
                At = Db.Dt(r, "at"),
                UserName = Db.S(r, "user_name"),
                Section = Db.S(r, "section"),
                Action = Db.S(r, "action"),
                Details = Db.S(r, "details")
            }, section ?? "", limit);
        }
    }
}
