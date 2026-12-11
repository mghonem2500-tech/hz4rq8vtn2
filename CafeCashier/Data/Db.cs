using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;

namespace CafeCashier.Data
{
    public static class Db
    {
        private static string _path;

        public static string DbPath { get { return _path; } }

        public static void Configure(string path)
        {
            _path = path;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }

        public static string DefaultPath()
        {
            return Path.Combine(ProgramDataFolder(), "cafe.db");
        }

        /// <summary>
        /// The shop's data lives in a per-machine folder that no install, upgrade or uninstall touches.
        /// </summary>
        public static string ProgramDataFolder()
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(root, "GhonemPos", "data");
        }

        public static string FallbackFolder()
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(root, "GhonemPos");
        }

        /// <summary>
        /// Where earlier builds kept the file. Used once, to copy the data to its new home.
        /// </summary>
        public static List<string> LegacyPaths()
        {
            var list = new List<string>();
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            list.Add(Path.Combine(local, "CafeCashier", "cafe.db"));
            list.Add(Path.Combine(local, "GhonemPos", "cafe.db"));
            return list;
        }

        public static string ResolvePath()
        {
            var preferred = ProgramDataFolder();
            if (CanWrite(preferred)) return Path.Combine(preferred, "cafe.db");

            var fallback = FallbackFolder();
            try { Directory.CreateDirectory(fallback); } catch { }
            return Path.Combine(fallback, "cafe.db");
        }

        private static bool CanWrite(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                var probe = Path.Combine(folder, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Copies an older data file into the new location once. The old file is never moved or deleted.
        /// Returns the path it copied from, or null when there was nothing to copy.
        /// </summary>
        public static string MigrateLegacyIfNeeded(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath)) return null;
            if (File.Exists(targetPath)) return null;

            foreach (var legacy in LegacyPaths())
            {
                try
                {
                    if (!File.Exists(legacy)) continue;
                    var dir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                    // copy the database first, then its write-ahead log best effort, so a
                    // side-file problem can never leave the main copy half done
                    File.Copy(legacy, targetPath, false);
                    foreach (var suffix in new[] { "-wal", "-shm" })
                    {
                        try
                        {
                            var side = legacy + suffix;
                            if (File.Exists(side)) File.Copy(side, targetPath + suffix, true);
                        }
                        catch { }
                    }

                    try
                    {
                        var note = Path.Combine(Path.GetDirectoryName(targetPath), "migrated-from.txt");
                        File.WriteAllText(note,
                            "Copied the cafe data from: " + legacy + Environment.NewLine +
                            "Copied at: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine +
                            "The original file was left untouched." + Environment.NewLine);
                    }
                    catch { }
                    return legacy;
                }
                catch { }
            }
            return null;
        }

        public static SQLiteConnection Open()
        {
            if (string.IsNullOrEmpty(_path)) Configure(DefaultPath());
            var cs = new SQLiteConnectionStringBuilder
            {
                DataSource = _path,
                Version = 3,
                DateTimeFormat = SQLiteDateFormats.ISO8601,
                SyncMode = SynchronizationModes.Normal
            }.ToString();
            var conn = new SQLiteConnection(cs);
            conn.Open();
            using (var pragma = conn.CreateCommand())
            {
                pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=5000;";
                pragma.ExecuteNonQuery();
            }
            return conn;
        }

        public static void Initialize()
        {
            using (var conn = Open())
            {
                Schema.Ensure(conn);
            }
        }

        private static SQLiteParameter[] Build(object[] args)
        {
            if (args == null || args.Length == 0) return new SQLiteParameter[0];
            var list = new List<SQLiteParameter>(args.Length);
            for (int i = 0; i < args.Length; i++)
            {
                list.Add(new SQLiteParameter("@p" + i.ToString(CultureInfo.InvariantCulture),
                    args[i] == null ? (object)DBNull.Value : Normalize(args[i])));
            }
            return list.ToArray();
        }

        private static object Normalize(object value)
        {
            if (value is DateTime) return ((DateTime)value).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            if (value is decimal) return (double)(decimal)value;
            if (value is bool) return ((bool)value) ? 1 : 0;
            if (value is Enum) return value.ToString();
            return value;
        }

        public static int Exec(string sql, params object[] args)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.Parameters.AddRange(Build(args));
                return cmd.ExecuteNonQuery();
            }
        }

        public static object Scalar(string sql, params object[] args)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.Parameters.AddRange(Build(args));
                return cmd.ExecuteScalar();
            }
        }

        public static decimal ScalarDecimal(string sql, params object[] args)
        {
            var v = Scalar(sql, args);
            if (v == null || v == DBNull.Value) return 0m;
            return Convert.ToDecimal(v, CultureInfo.InvariantCulture);
        }

        public static int ScalarInt(string sql, params object[] args)
        {
            var v = Scalar(sql, args);
            if (v == null || v == DBNull.Value) return 0;
            return Convert.ToInt32(v, CultureInfo.InvariantCulture);
        }

        public static string ScalarString(string sql, params object[] args)
        {
            var v = Scalar(sql, args);
            if (v == null || v == DBNull.Value) return null;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static List<T> Query<T>(string sql, Func<SQLiteDataReader, T> map, params object[] args)
        {
            var result = new List<T>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.Parameters.AddRange(Build(args));
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read()) result.Add(map(reader));
                }
            }
            return result;
        }

        public static T QuerySingle<T>(string sql, Func<SQLiteDataReader, T> map, params object[] args)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.Parameters.AddRange(Build(args));
                using (var reader = cmd.ExecuteReader())
                {
                    if (reader.Read()) return map(reader);
                }
            }
            return default(T);
        }

        public static void Tx(Action<SQLiteConnection> work)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                work(conn);
                tx.Commit();
            }
        }

        public static SQLiteCommand Cmd(SQLiteConnection conn, string sql, params object[] args)
        {
            var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddRange(Build(args));
            return cmd;
        }

        // ---- typed helpers ----
        public static string S(SQLiteDataReader r, string name)
        {
            int i = r.GetOrdinal(name);
            return r.IsDBNull(i) ? null : r.GetString(i);
        }

        public static decimal D(SQLiteDataReader r, string name)
        {
            int i = r.GetOrdinal(name);
            return r.IsDBNull(i) ? 0m : Convert.ToDecimal(r.GetValue(i), CultureInfo.InvariantCulture);
        }

        public static int I(SQLiteDataReader r, string name)
        {
            int i = r.GetOrdinal(name);
            return r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i), CultureInfo.InvariantCulture);
        }

        public static bool B(SQLiteDataReader r, string name)
        {
            return I(r, name) != 0;
        }

        public static DateTime Dt(SQLiteDataReader r, string name)
        {
            int i = r.GetOrdinal(name);
            if (r.IsDBNull(i)) return DateTime.MinValue;
            var s = Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture);
            DateTime parsed;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return parsed;
            return DateTime.MinValue;
        }

        public static DateTime? DtNull(SQLiteDataReader r, string name)
        {
            int i = r.GetOrdinal(name);
            if (r.IsDBNull(i)) return null;
            var s = Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture);
            DateTime parsed;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return parsed;
            return null;
        }

        public static decimal? DNull(SQLiteDataReader r, string name)
        {
            int i = r.GetOrdinal(name);
            return r.IsDBNull(i) ? (decimal?)null : Convert.ToDecimal(r.GetValue(i), CultureInfo.InvariantCulture);
        }
    }
}
