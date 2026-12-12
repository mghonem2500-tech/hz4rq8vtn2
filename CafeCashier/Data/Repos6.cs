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
        /// <summary>Arabic counts its nouns: one, two, three to ten, then the singular again.</summary>
        public static string PointsWord(decimal points)
        {
            var whole = Math.Abs(points);
            if (whole == 1m) return "نقطة واحدة";
            if (whole == 2m) return "نقطتين";
            if (whole >= 3m && whole <= 10m) return whole.ToString("0.##") + " نقاط";
            return whole.ToString("0.##") + " نقطة";
        }

        /// <summary>How many customers there are, in the shop's words.</summary>
        public static string CustomersWord(int count)
        {
            if (count == 1) return "عميل واحد";
            if (count == 2) return "عميلين";
            if (count >= 3 && count <= 10) return count + " عملاء";
            return count + " عميل";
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
                throw new InvalidOperationException("عنده " + customer.Points.ToString("0.##") + " نقطة بس.");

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
}
