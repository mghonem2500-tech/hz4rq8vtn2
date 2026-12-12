using System;
using System.Collections.Generic;
using System.Data.SQLite;
using CafeCashier.Services;

namespace CafeCashier.Data
{
    public class Customer
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Phone { get; set; }
        public decimal Points { get; set; }
        public string Notes { get; set; }
        public DateTime CreatedAt { get; set; }

        public string Label
        {
            get
            {
                var phone = string.IsNullOrWhiteSpace(Phone) ? "" : " · " + Phone;
                return Name + phone;
            }
        }
    }

    public class PointMove
    {
        public DateTime At { get; set; }
        public decimal Delta { get; set; }
        public decimal Balance { get; set; }
        public string Reason { get; set; }
        public string BusinessDate { get; set; }
    }

    /// <summary>
    /// Customers kept for points, not for credit. Every point that moves is a row, and the balance on
    /// the customer is the sum of those rows, so a balance can always be explained line by line.
    /// </summary>
    public static class CustomerRepo
    {
        /// <summary>One point for every this much spent, in whole currency units.</summary>
        public const decimal PointsPerUnit = 10m;

        private static Customer Map(SQLiteDataReader r)
        {
            return new Customer
            {
                Id = Db.S(r, "id"),
                Name = Db.S(r, "name"),
                Phone = Db.S(r, "phone"),
                Points = Db.D(r, "points"),
                Notes = Db.S(r, "notes"),
                CreatedAt = Db.Dt(r, "created_at")
            };
        }

        public static List<Customer> All()
        {
            return Db.Query("SELECT * FROM customers ORDER BY name", Map);
        }

        public static Customer Get(string id)
        {
            return Db.QuerySingle("SELECT * FROM customers WHERE id = @p0", Map, id);
        }

        public static Customer ByPhone(string phone)
        {
            var clean = (phone ?? "").Trim();
            if (clean.Length == 0) return null;
            return Db.QuerySingle("SELECT * FROM customers WHERE phone = @p0", Map, clean);
        }

        public static string Add(string name, string phone, string notes)
        {
            var clean = (name ?? "").Trim();
            if (clean.Length == 0) throw new InvalidOperationException("اكتب اسم العميل.");
            var number = (phone ?? "").Trim();
            if (number.Length > 0 && ByPhone(number) != null)
                throw new InvalidOperationException("فيه عميل تاني بنفس الرقم: " + number);

            var id = "cus_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            Db.Exec("INSERT INTO customers(id, name, phone, points, notes, created_at) VALUES(@p0, @p1, @p2, 0, @p3, @p4)",
                id, clean, number, notes ?? "", DateTime.Now);
            return id;
        }

        public static void Update(string id, string name, string phone, string notes)
        {
            var clean = (name ?? "").Trim();
            if (clean.Length == 0) throw new InvalidOperationException("اكتب اسم العميل.");
            var number = (phone ?? "").Trim();
            var existing = number.Length > 0 ? ByPhone(number) : null;
            if (existing != null && existing.Id != id)
                throw new InvalidOperationException("فيه عميل تاني بنفس الرقم: " + number);

            Db.Exec("UPDATE customers SET name = @p1, phone = @p2, notes = @p3 WHERE id = @p0", id, clean, number, notes ?? "");
        }

        public static void Delete(string id)
        {
            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, "DELETE FROM customer_points WHERE customer_id = @p0", id)) cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "DELETE FROM customers WHERE id = @p0", id)) cmd.ExecuteNonQuery();
            });
        }

        /// <summary>Points a settled sale earns: one for every whole ten of the amount paid.</summary>
        /// <summary>The one place Arabic counts its nouns is ArabicWords; this keeps the old name.</summary>
        public static string PointsWord(decimal points)
        {
            return ArabicWords.Points(points);
        }

        /// <summary>How many customers there are, in the shop's words.</summary>
        public static string CustomersWord(int count)
        {
            return ArabicWords.Customers(count);
        }

        /// <summary>The shop can turn points off entirely; when it is off nothing is earned or spent.</summary>
        public static bool Enabled
        {
            get { return SettingsRepo.GetInt("loyalty_enabled", 1) == 1; }
        }

        public static decimal PointsFor(decimal amount)
        {
            if (amount <= 0m) return 0m;
            return Math.Floor(amount / PointsPerUnit);
        }

        public static decimal Earn(string customerId, decimal amount, string saleGroupId, string reason)
        {
            if (!Enabled) return 0m;
            var points = PointsFor(amount);
            if (points <= 0m) return 0m;
            Move(customerId, points, string.IsNullOrWhiteSpace(reason)
                ? "نقاط عن فاتورة " + amount.ToString("0.##")
                : reason, saleGroupId);
            return points;
        }

        /// <summary>Spending points. Refused when the customer does not hold that many.</summary>
        public static void Burn(string customerId, decimal points, string reason, string saleGroupId)
        {
            if (points <= 0m) throw new InvalidOperationException("اكتب عدد النقاط.");
            var customer = Get(customerId);
            if (customer == null) throw new InvalidOperationException("العميل مش موجود.");
            if (points > customer.Points)
                throw new InvalidOperationException("رصيده " + ArabicWords.Points(customer.Points) + " فقط.");

            Move(customerId, -points, string.IsNullOrWhiteSpace(reason) ? "استخدام نقاط" : reason, saleGroupId);
        }

        private static void Move(string customerId, decimal delta, string reason, string saleGroupId)
        {
            if (string.IsNullOrEmpty(customerId)) throw new InvalidOperationException("اختار عميل أولاً.");
            Db.Tx(conn =>
            {
                var balance = Db.ScalarDecimal("SELECT COALESCE(points, 0) FROM customers WHERE id = @p0", customerId) + delta;
                if (balance < 0m) throw new InvalidOperationException("النقاط مش كفاية.");

                using (var cmd = Db.Cmd(conn, @"INSERT INTO customer_points(id, customer_id, delta, balance, reason, sale_group_id, business_date, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)",
                    "cp_" + Guid.NewGuid().ToString("N").Substring(0, 12), customerId, delta, balance,
                    reason ?? "", saleGroupId ?? "", BusinessDate.Key(), DateTime.Now))
                    cmd.ExecuteNonQuery();

                using (var cmd = Db.Cmd(conn, "UPDATE customers SET points = @p1 WHERE id = @p0", customerId, balance))
                    cmd.ExecuteNonQuery();
            });
        }

        public static List<PointMove> History(string customerId, int limit)
        {
            return Db.Query(@"SELECT delta, balance, reason, business_date, created_at FROM customer_points
                              WHERE customer_id = @p0 ORDER BY rowid DESC LIMIT @p1", r => new PointMove
            {
                At = Db.Dt(r, "created_at"),
                Delta = Db.D(r, "delta"),
                Balance = Db.D(r, "balance"),
                Reason = Db.S(r, "reason"),
                BusinessDate = Db.S(r, "business_date")
            }, customerId, limit);
        }

        public static int Count()
        {
            return Db.ScalarInt("SELECT COUNT(*) FROM customers");
        }
    }

    public class ConsumptionRow
    {
        public string Id { get; set; }
        public string UserId { get; set; }
        public string UserName { get; set; }
        public string MaterialName { get; set; }
        public decimal Qty { get; set; }
        public string Unit { get; set; }
        public decimal UnitCost { get; set; }
        public decimal Total { get; set; }
        public string BusinessDate { get; set; }
        public string Notes { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// What the staff take from the shelf for themselves. A consumption record takes the quantity out
    /// of the material's stock, writes the stock movement that explains it, and counts against the
    /// employee's daily limit; it never touches the treasury, because nothing was bought or sold, the
    /// shop only lost stock it had already paid for.
    /// </summary>
    public static class ConsumptionRepo
    {
        public static decimal LimitFor(string userId)
        {
            return Db.ScalarDecimal("SELECT COALESCE(daily_limit, 0) FROM consumption_limits WHERE user_id = @p0", userId);
        }

        public static void SetLimit(string userId, decimal limit, string userName)
        {
            if (string.IsNullOrEmpty(userId)) throw new InvalidOperationException("اختر موظفاً أولاً.");
            if (limit < 0m) throw new InvalidOperationException("الحد اليومي لا يكون بالسالب.");
            Db.Exec(@"INSERT INTO consumption_limits(user_id, daily_limit, updated_at) VALUES(@p0, @p1, @p2)
                      ON CONFLICT(user_id) DO UPDATE SET daily_limit = @p1, updated_at = @p2",
                userId, limit, DateTime.Now);
            Db.Exec(@"INSERT INTO audit_log(id, at, user_name, section, action, details)
                      VALUES(@p0, @p1, @p2, 'staff', 'consumption_limit', @p3)",
                "aud_" + Guid.NewGuid().ToString("N").Substring(0, 12), DateTime.Now, userName ?? "",
                "حد الاستهلاك اليومي أصبح " + Money.Format(limit));
        }

        public static decimal SpentToday(string userId, string businessDate)
        {
            return Db.ScalarDecimal(@"SELECT COALESCE(SUM(total), 0) FROM consumption
                                      WHERE user_id = @p0 AND business_date = @p1", userId, businessDate);
        }

        public static decimal RemainingToday(string userId, string businessDate)
        {
            var limit = LimitFor(userId);
            if (limit <= 0m) return 0m;
            var left = limit - SpentToday(userId, businessDate);
            return left > 0m ? left : 0m;
        }

        /// <summary>
        /// Records what an employee took: the stock leaves the shelf, the movement is written, and the
        /// consumption row is kept, all in one transaction. Refuses more than the daily limit allows.
        /// </summary>
        public static string Record(string userId, string materialId, decimal qty, string notes)
        {
            if (string.IsNullOrEmpty(userId)) throw new InvalidOperationException("اختر موظفاً أولاً.");
            if (string.IsNullOrEmpty(materialId)) throw new InvalidOperationException("اختر صنفاً أولاً.");
            if (qty <= 0m) throw new InvalidOperationException("أدخل كمية أكبر من صفر.");

            var material = MaterialRepo.Get(materialId);
            if (material == null) throw new InvalidOperationException("الصنف غير موجود.");
            if (material.Stock < qty) throw new InvalidOperationException("المتاح من " + material.Name + " هو " + Money.Qty(material.Stock) + " " + material.Unit + " فقط.");

            var today = BusinessDate.Key();
            var total = qty * material.Cost;
            var limit = LimitFor(userId);
            if (limit > 0m)
            {
                var left = RemainingToday(userId, today);
                if (total > left)
                    throw new InvalidOperationException("المتبقي من حد اليوم " + Money.FormatWithCurrency(left) + " فقط، وهذه الكمية بـ " + Money.FormatWithCurrency(total) + ".");
            }

            var name = Db.ScalarString("SELECT name FROM users WHERE id = @p0", userId);
            var id = "con_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var text = string.IsNullOrWhiteSpace(notes) ? "استهلاك " + (name ?? "") : notes.Trim();
            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO consumption(id, user_id, material_id, material_name, qty, unit, unit_cost, total, business_date, notes, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10)",
                    id, userId, materialId, material.Name, qty, material.Unit, material.Cost, total, today, text, DateTime.Now))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = stock - @p1 WHERE id = @p0", materialId, qty))
                    cmd.ExecuteNonQuery();
                StockMoveRepo.Record(conn, materialId, material.Name, -qty, "consumption", "استهلاك " + (name ?? "") + " · " + text);
                AuditRepo.Write(conn, Session.Name, "staff", "consumption",
                    "استهلاك " + (name ?? "") + " · " + material.Name + " " + Money.Qty(qty) + " " + material.Unit
                    + " بقيمة " + Money.Format(total));
            });
            return id;
        }

        public static List<ConsumptionRow> Recent(int limit)
        {
            return Db.Query(@"SELECT c.*, COALESCE(u.name, '') AS user_name
                              FROM consumption c LEFT JOIN users u ON u.id = c.user_id
                              ORDER BY c.created_at DESC LIMIT @p0", Map, limit);
        }

        public static List<ConsumptionRow> Between(string from, string to)
        {
            return Db.Query(@"SELECT c.*, COALESCE(u.name, '') AS user_name
                              FROM consumption c LEFT JOIN users u ON u.id = c.user_id
                              WHERE c.business_date >= @p0 AND c.business_date <= @p1
                              ORDER BY c.created_at DESC", Map, from, to);
        }

        private static ConsumptionRow Map(SQLiteDataReader r)
        {
            return new ConsumptionRow
            {
                Id = Db.S(r, "id"),
                UserId = Db.S(r, "user_id"),
                UserName = Db.S(r, "user_name"),
                MaterialName = Db.S(r, "material_name"),
                Qty = Db.D(r, "qty"),
                Unit = Db.S(r, "unit"),
                UnitCost = Db.D(r, "unit_cost"),
                Total = Db.D(r, "total"),
                BusinessDate = Db.S(r, "business_date"),
                Notes = Db.S(r, "notes"),
                CreatedAt = Db.Dt(r, "created_at")
            };
        }
    }
}
