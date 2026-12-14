using System;
using System.Collections.Generic;
using System.Linq;
using System.Data.SQLite;
using CafeCashier.Services;

namespace CafeCashier.Data
{
    public class User
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Username { get; set; }
        public string Pin { get; set; }             // empty on every row read from the database
        public string PinHash { get; set; }
        public string PinSalt { get; set; }
        public int PinIterations { get; set; }
        public bool MustChangePin { get; set; }
        public string Role { get; set; }
        public string PermissionsRaw { get; set; }
        public bool IsActive { get; set; }

        public string RoleLabel { get { return Role == UserRepo.Manager ? "مدير" : "كاشير"; } }
        public bool HasPin { get { return !string.IsNullOrEmpty(PinHash) || !string.IsNullOrWhiteSpace(Pin); } }
    }

    public class PayrollRow
    {
        public string Id { get; set; }
        public string UserId { get; set; }
        public string Kind { get; set; }   // salary | advance
        public decimal Amount { get; set; }
        public string BusinessDate { get; set; }
        public string Notes { get; set; }
        public DateTime CreatedAt { get; set; }

        public bool IsAdvance { get { return Kind == "advance"; } }
        public string KindLabel { get { return IsAdvance ? "سلفة" : "راتب"; } }
    }

    public static class Permissions
    {
        public const string Tables = "tables";
        public const string Shift = "shift";
        public const string Items = "items";
        public const string Inventory = "inventory";
        public const string Purchases = "purchases";
        public const string Reports = "reports";
        public const string Treasury = "treasury";
        public const string Expenses = "expenses";
        public const string Staff = "staff";
        public const string Settings = "settings";
        public const string Discount = "discount";
        public const string Customers = "customers";
        public const string ExpensesDelete = "expenses_delete";

        public static readonly string[] All = new string[]
        {
            Tables, Shift, Items, Inventory, Purchases, Reports, Treasury, Expenses, Staff, Settings, Discount, Customers, ExpensesDelete
        };

        public static string Label(string key)
        {
            switch (key)
            {
                case Tables: return "الترابيزات والطلبات";
                case Shift: return "الوردية";
                case Items: return "الأصناف";
                case Inventory: return "المخزون";
                case Purchases: return "المشتريات";
                case Reports: return "التقارير";
                case Treasury: return "الخزنة";
                case Expenses: return "المصروفات";
                case Staff: return "الموظفون";
                case Settings: return "الإعدادات";
                case Discount: return "الخصم على الفاتورة";
                case ExpensesDelete: return "حذف المصروفات";
                default: return key;
            }
        }
    }

    public static class UserRepo
    {
        private static int Int(string text)
        {
            int value;
            return int.TryParse(text, out value) ? value : 0;
        }

        public const string Manager = "manager";
        public const string Cashier = "cashier";

        private static User Map(SQLiteDataReader r)
        {
            return new User
            {
                Id = Db.S(r, "id"),
                Name = Db.S(r, "name"),
                Username = Db.S(r, "username"),
                // only an un-migrated row still has text here; nothing displays it, and the
                // migration empties it. It exists so the old password can be hashed in place.
                Pin = Db.S(r, "pin"),
                PinHash = Db.S(r, "pin_hash"),
                PinSalt = Db.S(r, "pin_salt"),
                PinIterations = Int(Db.S(r, "pin_iterations")),
                MustChangePin = Db.S(r, "must_change_pin") == "1",
                Role = Db.S(r, "role"),
                PermissionsRaw = Db.S(r, "permissions"),
                IsActive = Db.B(r, "is_active")
            };
        }

        public static List<User> All(bool includeInactive)
        {
            var sql = "SELECT * FROM users";
            if (!includeInactive) sql += " WHERE is_active = 1";
            sql += " ORDER BY role, name";
            return Db.Query(sql, Map);
        }

        public static User Get(string id)
        {
            return Db.QuerySingle("SELECT * FROM users WHERE id = @p0", Map, id);
        }

        public static User ByUsername(string username)
        {
            return Db.QuerySingle("SELECT * FROM users WHERE username = @p0 AND is_active = 1", Map, username);
        }

        /// <summary>
        /// A username and a password, checked against the stored hash. A row that has no password at
        /// all lets nobody in, and a row that still carries an old plain value is compared once and
        /// hashed on the spot, so nobody has to re-enter anything.
        /// </summary>
        public static User Authenticate(string username, string pin)
        {
            var name = (username ?? "").Trim();
            if (name.Length == 0) return null;
            var user = All(false).FirstOrDefault(u =>
                string.Equals((u.Username ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (user == null) return null;

            if (!string.IsNullOrEmpty(user.PinHash))
                return PasswordHash.Verify(pin, user.PinHash, user.PinSalt, user.PinIterations) ? user : null;

            var legacy = (user.Pin ?? "").Trim();
            if (legacy.Length == 0) return null;
            if (!string.Equals(legacy, (pin ?? "").Trim(), StringComparison.Ordinal)) return null;
            Store(user.Id, pin, user.MustChangePin);
            return Get(user.Id);
        }

        public static string Add(string name, string username, string pin, string role)
        {
            return Add(name, username, pin, role, false);
        }

        /// <summary>
        /// A new user, with a password that is checked and hashed before it touches the database.
        /// mustChange marks a password somebody else chose, which the user replaces at first login.
        /// </summary>
        public static string Add(string name, string username, string pin, string role, bool mustChange)
        {
            var problem = PasswordHash.Problem(pin);
            if (problem != null) throw new InvalidOperationException(problem);
            var id = "usr_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            string hash, salt;
            int iterations;
            PasswordHash.Create(pin, out hash, out salt, out iterations);
            Db.Exec(@"INSERT INTO users(id, name, username, pin, pin_hash, pin_salt, pin_iterations, must_change_pin, role, permissions, is_active, created_at)
                      VALUES(@p0, @p1, @p2, '', @p3, @p4, @p5, @p6, @p7, @p8, 1, @p9)",
                id, name, username, hash, salt, iterations, mustChange ? 1 : 0, role, Join(Defaults(role)), DateTime.Now);
            return id;
        }

        public static void Update(string id, string name, string username, string pin, string role, IEnumerable<string> permissions)
        {
            var current = Get(id);
            if (current != null && current.Role == Manager && role != Manager && ActiveManagers() <= 1)
                throw new InvalidOperationException("لا يمكن تحويل آخر مدير إلى كاشير. عيّن مديراً آخر أولاً.");

            Db.Exec("UPDATE users SET name = @p1, username = @p2, role = @p3, permissions = @p4 WHERE id = @p0",
                id, name, username, role, Join(permissions));

            // an empty box means "leave the password as it is", never "make it empty"
            if (!string.IsNullOrWhiteSpace(pin)) SetPassword(id, pin, false);
        }

        /// <summary>Sets a password somebody typed, after checking it, and stores only its hash.</summary>
        public static void SetPassword(string id, string pin, bool mustChange)
        {
            var problem = PasswordHash.Problem(pin);
            if (problem != null) throw new InvalidOperationException(problem);
            Store(id, pin, mustChange);
        }

        /// <summary>Hashes and writes a password without re-checking it: for migration and upgrades.</summary>
        private static void Store(string id, string pin, bool mustChange)
        {
            string hash, salt;
            int iterations;
            PasswordHash.Create(pin, out hash, out salt, out iterations);
            Db.Exec("UPDATE users SET pin = '', pin_hash = @p1, pin_salt = @p2, pin_iterations = @p3, must_change_pin = @p4 WHERE id = @p0",
                id, hash, salt, iterations, mustChange ? 1 : 0);
        }

        /// <summary>
        /// Turns any password still kept in plain text into a hash, with the same password. Runs on
        /// every start and does nothing once a row is hashed, so it is safe to run again. A row whose
        /// old password is too short to pass today's rule is left exactly as it is, so that account
        /// keeps working.
        /// </summary>
        public static int MigratePins()
        {
            var migrated = 0;
            foreach (var user in All(true))
            {
                if (!string.IsNullOrEmpty(user.PinHash)) continue;
                var plain = (user.Pin ?? "").Trim();
                if (plain.Length == 0) continue;
                if (PasswordHash.Problem(plain) != null) continue;
                Store(user.Id, plain, user.MustChangePin);
                migrated++;
            }
            return migrated;
        }

        /// <summary>How many active managers exist: the program refuses to run with none.</summary>
        public static int ActiveManagers()
        {
            return All(false).Count(u => u.Role == Manager);
        }

        public static void Deactivate(string id)
        {
            var user = Get(id);
            if (user != null && user.Role == Manager && user.IsActive && ActiveManagers() <= 1)
                throw new InvalidOperationException("لا يمكن تعطيل آخر مدير في البرنامج. عيّن مديراً آخر أولاً.");
            Db.Exec("UPDATE users SET is_active = 0 WHERE id = @p0", id);
        }

        public static int Count()
        {
            return Db.ScalarInt("SELECT COUNT(*) FROM users WHERE is_active = 1");
        }

        public static List<string> Defaults(string role)
        {
            if (role == Manager) return Permissions.All.ToList();
            return new List<string> { Permissions.Tables, Permissions.Shift, Permissions.Items };
        }

        public static List<string> PermissionsOf(User user)
        {
            if (user == null) return Permissions.All.ToList();
            if (string.IsNullOrWhiteSpace(user.PermissionsRaw)) return Defaults(user.Role);
            return user.PermissionsRaw
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .ToList();
        }

        public static bool Can(User user, string permission)
        {
            if (user == null) return true;
            return PermissionsOf(user).Contains(permission);
        }

        private static string Join(IEnumerable<string> permissions)
        {
            if (permissions == null) return "";
            return string.Join(",", permissions.ToArray());
        }
    }

    public static class Session
    {
        private static User _current;

        public static User Current
        {
            get
            {
                if (_current == null)
                {
                    var id = SettingsRepo.Get("current_user_id", "");
                    if (!string.IsNullOrWhiteSpace(id)) _current = UserRepo.Get(id);
                }
                return _current;
            }
        }

        public static void SignIn(User user)
        {
            _current = user;
            SettingsRepo.Set("current_user_id", user == null ? "" : user.Id);
        }

        public static bool Can(string permission)
        {
            var current = Current;
            if (current == null) return true;
            return UserRepo.Can(current, permission);
        }

        public static string Name
        {
            get { return Current == null ? "" : Current.Name; }
        }
    }

    public static class PayrollRepo
    {
        private static PayrollRow Map(SQLiteDataReader r)
        {
            return new PayrollRow
            {
                Id = Db.S(r, "id"),
                UserId = Db.S(r, "user_id"),
                Kind = Db.S(r, "kind"),
                Amount = Db.D(r, "amount"),
                BusinessDate = Db.S(r, "business_date"),
                Notes = Db.S(r, "notes"),
                CreatedAt = Db.Dt(r, "created_at")
            };
        }

        /// <summary>
        /// A salary or an advance is money handed over, so the payroll row and the money leaving the
        /// main treasury are written together: the treasury figure and the payroll log can never
        /// disagree about the same banknotes.
        /// </summary>
        public static string Add(string userId, string kind, decimal amount, string notes)
        {
            if (string.IsNullOrEmpty(userId)) throw new InvalidOperationException("اختر موظفاً أولاً.");
            if (amount <= 0m) throw new InvalidOperationException("أدخل مبلغاً أكبر من صفر.");
            var isAdvance = string.Equals(kind, "advance", StringComparison.OrdinalIgnoreCase);
            var name = Db.ScalarString("SELECT name FROM users WHERE id = @p0", userId);
            var label = (isAdvance ? "سلفة" : "راتب") + (string.IsNullOrWhiteSpace(name) ? "" : " — " + name);
            var id = "pay_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var date = BusinessDate.Key();
            var now = DateTime.Now;
            Db.Tx(conn =>
            {
                using (var cmd = Db.Cmd(conn, @"INSERT INTO payroll(id, user_id, kind, amount, business_date, notes, created_at)
                                                VALUES(@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                    id, userId, isAdvance ? "advance" : "salary", amount, date, notes ?? "", now))
                    cmd.ExecuteNonQuery();
                using (var cmd = Db.Cmd(conn, @"INSERT INTO treasury_moves(id, kind, amount, reason, business_date, created_at)
                                                VALUES(@p0, 'out', @p1, @p2, @p3, @p4)",
                    "trs_" + Guid.NewGuid().ToString("N").Substring(0, 12), amount, label, date, now))
                    cmd.ExecuteNonQuery();
                AuditRepo.Write(conn, Session.Name, "staff", isAdvance ? "advance" : "salary",
                    label + " بمبلغ " + Money.Format(amount) + " من الخزنة الرئيسية");
            });
            return id;
        }

        public static List<PayrollRow> Recent(int limit)
        {
            return Db.Query("SELECT * FROM payroll ORDER BY created_at DESC LIMIT @p0", Map, limit);
        }

        public static List<PayrollRow> ForUser(string userId, int limit)
        {
            return Db.Query("SELECT * FROM payroll WHERE user_id = @p0 ORDER BY created_at DESC LIMIT @p1", Map, userId, limit);
        }

        public static List<PayrollRow> Between(string from, string to)
        {
            return Db.Query(@"SELECT * FROM payroll WHERE business_date >= @p0 AND business_date <= @p1
                              ORDER BY created_at DESC", Map, from, to);
        }

        public static decimal TotalFor(string userId, string kind)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM payroll WHERE user_id = @p0 AND kind = @p1", userId, kind);
        }

        public static decimal SalariesBetween(string from, string to)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM payroll WHERE kind = 'salary' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }

        public static decimal AdvancesBetween(string from, string to)
        {
            return Db.ScalarDecimal("SELECT COALESCE(SUM(amount), 0) FROM payroll WHERE kind = 'advance' AND business_date >= @p0 AND business_date <= @p1", from, to);
        }
    }
}
