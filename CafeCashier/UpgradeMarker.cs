using System;
using System.IO;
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
