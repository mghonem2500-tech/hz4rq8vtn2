using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Data.SQLite;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    public static class Backup
    {
        public static string BackupFolder
        {
            get
            {
                var dir = Path.Combine(Path.GetDirectoryName(Db.DbPath), "backups");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string BackupNow()
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var target = Path.Combine(BackupFolder, "cafe-" + stamp + ".db");

            try
            {
                Db.Exec("VACUUM INTO @p0", target);
            }
            catch
            {
                if (File.Exists(target)) File.Delete(target);
                File.Copy(Db.DbPath, target, true);
            }

            Prune();
            SettingsRepo.Set("last_backup_date", BusinessDate.Key());
            return target;
        }

        /// <summary>
        /// Takes a timestamped copy of the database before a new version touches the schema.
        /// Returns the backup path, or null when this is the same version as last run.
        /// </summary>
        public static string BackupBeforeUpgrade()
        {
            try
            {
                if (!File.Exists(Db.DbPath)) return null;
                var lastVersion = "";
                try { lastVersion = SettingsRepo.Get("app_version", ""); } catch { return null; }
                if (string.Equals(lastVersion, UpdateChecker.CurrentVersion, StringComparison.Ordinal)) return null;
                if (string.IsNullOrEmpty(lastVersion)) return null;   // brand new database, nothing to protect

                var path = BackupNow();
                SettingsRepo.Set("previous_app_version", lastVersion);
                SettingsRepo.Set("app_version", UpdateChecker.CurrentVersion);
                return path;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Reads a backup back: the file has to open, pass its own consistency check, and still
        /// answer a question about the shop's own table. A copy nobody can read is not a backup,
        /// and an update must not start on the strength of one.
        /// </summary>
        public static bool Verify(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                var cs = new SQLiteConnectionStringBuilder
                {
                    DataSource = path,
                    Version = 3,
                    ReadOnly = true,
                    DateTimeFormat = SQLiteDateFormats.ISO8601
                }.ToString();
                using (var conn = new SQLiteConnection(cs))
                {
                    conn.Open();
                    using (var check = conn.CreateCommand())
                    {
                        check.CommandText = "PRAGMA quick_check";
                        var result = Convert.ToString(check.ExecuteScalar(), CultureInfo.InvariantCulture);
                        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase)) return false;
                    }
                    using (var count = conn.CreateCommand())
                    {
                        count.CommandText = "SELECT COUNT(*) FROM cafe_tables";
                        Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture);
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void MarkVersion()
        {
            try { SettingsRepo.Set("app_version", UpdateChecker.CurrentVersion); } catch { }
        }

        public static void RunIfDue()
        {
            if (SettingsRepo.GetInt("auto_backup_enabled", 1) != 1) return;
            if (string.Equals(SettingsRepo.Get("last_backup_date", ""), BusinessDate.Key(), StringComparison.Ordinal)) return;
            try { BackupNow(); } catch { /* a failed backup must never stop the cashier */ }
        }

        private static void Prune()
        {
            try
            {
                var files = new DirectoryInfo(BackupFolder).GetFiles("cafe-*.db")
                    .OrderByDescending(f => f.LastWriteTimeUtc).Skip(30).ToList();
                foreach (var f in files) f.Delete();
            }
            catch { }
        }
    }
}
