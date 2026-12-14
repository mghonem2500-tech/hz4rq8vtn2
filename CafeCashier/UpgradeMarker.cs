using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier
{
    /// <summary>
    /// Command-line helpers used by the CI upgrade test: write a marker into the database,
    /// read it back after an upgrade, and seed a database in the old location so the
    /// one-time migration can be exercised for real.
    /// </summary>
    public static class UpgradeMarker
    {
        public static int Write(string marker, bool legacyLocation, string reportPath = null)
        {
            try
            {
                string path;
                if (legacyLocation)
                {
                    var legacy = Db.LegacyPaths()[0];
                    var dir = Path.GetDirectoryName(legacy);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    path = legacy;
                }
                else
                {
                    path = Db.ResolvePath();
                }

                Db.Configure(path);
                Db.Initialize();
                SettingsRepo.Set("upgrade_test_marker", marker ?? "marker");
                // an older build wrote this file, so record an older version: that is what
                // makes the upgrade take its pre-migration backup
                SettingsRepo.Set("app_version", legacyLocation ? "1.2.0" : UpdateChecker.CurrentVersion);

                if (legacyLocation)
                {
                    // pretend this file came from an older build: drop the tables a newer
                    // schema adds, so the upgrade has to recreate them without losing data
                    try { Db.Exec("DROP TABLE IF EXISTS net_ops"); } catch { }
                    try { Db.Exec("DROP TABLE IF EXISTS net_devices"); } catch { }
                }

                Report(reportPath, "wrote marker at " + path);
                return 0;
            }
            catch (Exception ex)
            {
                Report(reportPath, "marker write failed: " + ex.Message);
                return 1;
            }
        }

        public static int Read(string reportPath = null)
        {
            try
            {
                var path = AppData.Prepare();

                var marker = SettingsRepo.Get("upgrade_test_marker", "");
                Report(reportPath, "version=" + UpdateChecker.CurrentVersion);
                Report(reportPath, "db=" + path);
                Report(reportPath, "migratedFrom=" + (AppData.LastMigrationSource ?? "none"));
                Report(reportPath, "backupBeforeUpgrade=" + (AppData.LastBackup ?? "none"));
                Report(reportPath, "marker=" + marker);
                Report(reportPath, "backups=" + CountBackups(path));
                foreach (var legacy in Db.LegacyPaths())
                {
                    Report(reportPath, "legacy=" + legacy + " exists=" + File.Exists(legacy));
                }
                return string.IsNullOrEmpty(marker) ? 1 : 0;
            }
            catch (Exception ex)
            {
                Report(reportPath, "marker read failed: " + ex.Message);
                return 1;
            }
        }

        /// <summary>
        /// Fills the database with the things the shop actually owns: tables with orders on them and
        /// an open shift. The build then updates the program and asks the same questions again, so
        /// "the data survived" means real rows and not just an exit code.
        /// </summary>
        public static int SeedDemo(string reportPath)
        {
            try
            {
                Db.Configure(Db.ResolvePath());
                Db.Initialize();
                SettingsRepo.Set("upgrade_test_marker", "keep-me-12345");

                var shift = ShiftRepo.Active();
                if (shift == null) shift = ShiftRepo.Open("المدير", 500m);

                var tables = TableRepo.All();
                var items = ItemRepo.All(false);
                var added = 0;
                for (var i = 0; i < tables.Count && i < 3; i++)
                {
                    var table = tables[i];
                    OrderRepo.Clear(table.Id);
                    for (var j = 0; j < 2 && items.Count > 0; j++)
                    {
                        var item = items[(i + j) % items.Count];
                        OrderRepo.Add(table.Id, item.Id, item.Name, item.Price, 1m, "", shift.ShiftId);
                        added++;
                    }
                }
                Report(reportPath, "seeded: orders added " + added.ToString(CultureInfo.InvariantCulture));
                return Fingerprint(reportPath);
            }
            catch (Exception ex)
            {
                Report(reportPath, "seed failed: " + ex.Message);
                return 1;
            }
        }

        /// <summary>
        /// What the shop's data looks like right now, in a form two runs can be compared by: how many
        /// tables, how many open order lines and what they add up to, how many shifts, and the marker.
        /// </summary>
        public static int Fingerprint(string reportPath)
        {
            try
            {
                Db.Configure(Db.ResolvePath());
                Db.Initialize();

                var tables = Db.ScalarInt("SELECT COUNT(*) FROM cafe_tables");
                var lines = Db.ScalarInt("SELECT COUNT(*) FROM order_lines");
                var total = Db.ScalarDecimal("SELECT COALESCE(SUM(price * quantity), 0) FROM order_lines");
                var shifts = Db.ScalarInt("SELECT COUNT(*) FROM shifts");
                var sales = Db.ScalarInt("SELECT COUNT(*) FROM sales");
                var marker = SettingsRepo.Get("upgrade_test_marker", "");

                var text = tables.ToString(CultureInfo.InvariantCulture) + "|"
                           + lines.ToString(CultureInfo.InvariantCulture) + "|"
                           + total.ToString("0.00", CultureInfo.InvariantCulture) + "|"
                           + shifts.ToString(CultureInfo.InvariantCulture) + "|"
                           + sales.ToString(CultureInfo.InvariantCulture) + "|"
                           + marker;
                string hash;
                using (var sha = SHA256.Create())
                {
                    hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
                }

                Report(reportPath, "tables=" + tables.ToString(CultureInfo.InvariantCulture));
                Report(reportPath, "orders=" + lines.ToString(CultureInfo.InvariantCulture));
                Report(reportPath, "orderTotal=" + total.ToString("0.00", CultureInfo.InvariantCulture));
                Report(reportPath, "shifts=" + shifts.ToString(CultureInfo.InvariantCulture));
                Report(reportPath, "sales=" + sales.ToString(CultureInfo.InvariantCulture));
                Report(reportPath, "marker=" + marker);
                Report(reportPath, "fingerprint=" + hash);
                return 0;
            }
            catch (Exception ex)
            {
                Report(reportPath, "fingerprint failed: " + ex.Message);
                return 1;
            }
        }

        private static void Report(string path, string line)
        {
            Console.WriteLine(line);
            if (string.IsNullOrEmpty(path)) return;
            try { File.AppendAllText(path, line + Environment.NewLine); } catch { }
        }

        private static int CountBackups(string dbPath)
        {
            try
            {
                var dir = Path.Combine(Path.GetDirectoryName(dbPath), "backups");
                if (!Directory.Exists(dir)) return 0;
                return Directory.GetFiles(dir, "cafe-*.db").Length;
            }
            catch { return 0; }
        }
    }
}
