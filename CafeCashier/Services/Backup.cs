using System;
using System.Globalization;
using System.IO;
using System.Linq;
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
