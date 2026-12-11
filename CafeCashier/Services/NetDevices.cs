using System;
using System.Collections.Generic;
using System.Data.SQLite;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// Phones and second tills are paired to a real user. The shop code only starts pairing;
    /// every request after that carries a device token that resolves to that user, and the
    /// server checks that user's permissions for each action.
    /// </summary>
    public static class NetDevices
    {
        public class Device
        {
            public string Id { get; set; }
            public string UserId { get; set; }
            public string UserName { get; set; }
            public string Name { get; set; }
            public DateTime CreatedAt { get; set; }
            public DateTime LastSeen { get; set; }
        }

        public static string Pair(string shopCode, string username, string pin, string deviceName, out User user, out string error)
        {
            user = null;
            error = null;

            if (!string.Equals((shopCode ?? "").Trim(), NetServer.Token(), StringComparison.Ordinal))
            {
                error = "رمز الربط غير صحيح. خذه من شاشة الإعدادات على الكمبيوتر الرئيسي.";
                return null;
            }

            user = UserRepo.Authenticate(username, pin);
            if (user == null)
            {
                error = "اسم المستخدم أو الرقم السري غير صحيح.";
                return null;
            }

            var token = Guid.NewGuid().ToString("N");
            var name = string.IsNullOrWhiteSpace(deviceName) ? "هاتف" : deviceName.Trim();
            if (name.Length > 40) name = name.Substring(0, 40);

            Db.Exec("INSERT INTO net_devices(id, user_id, name, created_at, last_seen) VALUES(@p0, @p1, @p2, @p3, @p4)",
                token, user.Id, name, DateTime.Now, DateTime.Now);
            return token;
        }

        public static User Resolve(string deviceToken)
        {
            if (string.IsNullOrWhiteSpace(deviceToken)) return null;
            var userId = Db.ScalarString("SELECT user_id FROM net_devices WHERE id = @p0", deviceToken);
            if (string.IsNullOrWhiteSpace(userId)) return null;
            var user = UserRepo.Get(userId);
            if (user == null || !user.IsActive) return null;
            Db.Exec("UPDATE net_devices SET last_seen = @p1 WHERE id = @p0", deviceToken, DateTime.Now);
            return user;
        }

        public static List<Device> All()
        {
            return Db.Query(@"SELECT d.id, d.user_id, d.name, d.created_at, d.last_seen, u.name AS user_name
                              FROM net_devices d LEFT JOIN users u ON u.id = d.user_id
                              ORDER BY d.last_seen DESC", Map);
        }

        private static Device Map(SQLiteDataReader r)
        {
            return new Device
            {
                Id = Db.S(r, "id"),
                UserId = Db.S(r, "user_id"),
                UserName = Db.S(r, "user_name"),
                Name = Db.S(r, "name"),
                CreatedAt = Db.Dt(r, "created_at"),
                LastSeen = Db.Dt(r, "last_seen")
            };
        }

        public static void Revoke(string deviceToken)
        {
            Db.Exec("DELETE FROM net_devices WHERE id = @p0", deviceToken);
        }

        public static int RevokeAll()
        {
            return Db.Exec("DELETE FROM net_devices");
        }

        public static int Count()
        {
            return Db.ScalarInt("SELECT COUNT(*) FROM net_devices");
        }
    }
}
