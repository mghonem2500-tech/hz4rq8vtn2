using System;
using System.IO;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// The one place that opens the shop's data at startup, in the order that protects it:
    /// pick a stable folder, copy any older data in, take a copy before the schema moves,
    /// then migrate the schema in place.
    /// </summary>
    public static class AppData
    {
        public static string LastMigrationSource { get; private set; }
        public static string LastBackup { get; private set; }

        public static string Prepare()
        {
            var path = Db.ResolvePath();
            Db.Configure(path);

            LastMigrationSource = Db.MigrateLegacyIfNeeded(path);
            LastBackup = Backup.BackupBeforeUpgrade();

            Db.Initialize();
            Backup.MarkVersion();
            return path;
        }
    }
}
