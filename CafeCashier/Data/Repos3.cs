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
                    using (var cmd = Db.Cmd(conn, @"INSERT INTO purchase_lines(id, purchase_id, material_id, material_name, qty, unit_cost, line_total)
                                                    VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                        "pl_" + Guid.NewGuid().ToString("N").Substring(0, 12), id, line.MaterialId, line.MaterialName,
                        line.Qty, line.UnitCost, line.LineTotal))
                        cmd.ExecuteNonQuery();

                    using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = stock + @p1, cost = @p2 WHERE id = @p0",
                        line.MaterialId, line.Qty, line.UnitCost))
                        cmd.ExecuteNonQuery();

                    StockMoveRepo.Record(conn, line.MaterialId, line.MaterialName, line.Qty, "purchase", "فاتورة " + (string.IsNullOrWhiteSpace(invoiceNo) ? "بدون رقم" : invoiceNo));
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
            return Db.Query(@"SELECT material_id, material_name, qty, unit_cost FROM purchase_lines
                              WHERE purchase_id = @p0 ORDER BY id", r => new PurchaseLine
            {
                MaterialId = Db.S(r, "material_id"),
                MaterialName = Db.S(r, "material_name"),
                Qty = Db.D(r, "qty"),
                UnitCost = Db.D(r, "unit_cost")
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
}
