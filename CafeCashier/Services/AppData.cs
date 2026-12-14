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

        /// <summary>How many plain-text passwords were turned into hashes on this start.</summary>
        public static int LastMigratedPins { get; private set; }

        public static string Prepare()
        {
            var path = Db.ResolvePath();
            Db.Configure(path);

            LastMigrationSource = Db.MigrateLegacyIfNeeded(path);
            LastBackup = Backup.BackupBeforeUpgrade();

            Db.Initialize();
            Backup.MarkVersion();
            // passwords that were still kept as text become hashes here, with the same password,
            // before any window opens. Running it again on a hashed shop changes nothing.
            LastMigratedPins = UserRepo.MigratePins();
            return path;
        }
    }
}
