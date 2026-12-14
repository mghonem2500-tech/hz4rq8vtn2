using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// The operations an update must never cut in half: a bill being settled and a shift being
    /// closed. The updater waits for this to fall back to zero before it installs anything.
    /// </summary>
    public static class UpdateGate
    {
        private static int _busy;

        public static bool IsBusy { get { return Thread.VolatileRead(ref _busy) > 0; } }

        public static void Enter() { Interlocked.Increment(ref _busy); }

        public static void Exit() { Interlocked.Decrement(ref _busy); }
    }

    /// <summary>What a release says about itself: which file to fetch and what it must hash to.</summary>
    public class UpdateOffer
    {
        public string Version;
        public string SetupName;
        public long Size;
        public string Sha256;

        /// <summary>The release folder this offer was read from, so the setup comes from the same place.</summary>
        public string BaseUrl;

        public string PageUrl
        {
            get { return "https://github.com/" + AutoUpdate.Owner + "/" + AutoUpdate.Repo + "/releases/tag/v" + Version; }
        }

        public string DownloadUrl
        {
            get { return BaseUrl + SetupName; }
        }
    }

    /// <summary>
    /// Updates the program from its own GitHub release. The check is quiet and automatic; the
    /// install is the shop's click. Nothing is ever installed from a file that was not named by the
    /// release, sized as the release says, and hashed to the release's own digest, and nothing is
    /// installed until the database has been copied and that copy has been read back.
    /// </summary>
    public static class AutoUpdate
    {
        public const string Owner = "mghonem2500-tech";
        public const string Repo = "hz4rq8vtn2";

        private const string ManifestUrl = "https://github.com/" + Owner + "/" + Repo + "/releases/latest/download/update.json";
        private const long MinPlausibleSize = 1024 * 1024;
        private const long MaxPlausibleSize = 200L * 1024 * 1024;

        /// <summary>Set only by the build's own test switch, so an old version can be simulated.</summary>
        public static string PretendVersion { get; set; }

        /// <summary>Set only by the build's own test switch, so every step lands in a file.</summary>
        public static string ReportPath { get; set; }

        /// <summary>Set only by the build's own test switch: install without waiting for a quiet moment.</summary>
        public static bool Force { get; set; }

        /// <summary>Set only by the build's own test switch, to read a release that is not yet the latest.</summary>
        public static string ManifestOverride { get; set; }

        /// <summary>Set only by the build's own test switch: take the offer without a dialog.</summary>
        public static bool AutoAccept { get; set; }

        public static string CurrentVersion
        {
            get { return string.IsNullOrEmpty(PretendVersion) ? UpdateChecker.CurrentVersion : PretendVersion; }
        }

        public static string ProgramDataFolder
        {
            get
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GhonemPos");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string UpdatesFolder
        {
            get
            {
                var dir = Path.Combine(ProgramDataFolder, "updates");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static void Report(string line)
        {
            try
            {
                Console.WriteLine(line);
                var path = ReportPath;
                if (string.IsNullOrEmpty(path)) return;
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                                          + "  " + line + Environment.NewLine);
            }
            catch { }
        }

        // ---------------- the check ----------------

        /// <summary>
        /// Asks the release what it is, off the UI thread, and hands the window an offer when it is
        /// newer than this build. Silent on every failure: an unreachable GitHub is not the shop's
        /// problem and must never interrupt the till.
        /// </summary>
        public static void Check(MainWindow window)
        {
            Task.Run(() =>
            {
                try
                {
                    var offer = FetchOffer();
                    if (offer == null)
                    {
                        Report("check: no manifest");
                        return;
                    }
                    Report("check: latest=" + offer.Version + " current=" + CurrentVersion
                           + " size=" + offer.Size.ToString(CultureInfo.InvariantCulture));
                    if (!IsNewer(offer.Version, CurrentVersion))
                    {
                        Report("check: up to date");
                        return;
                    }
                    window.Dispatcher.BeginInvoke(new Action(() => window.ShowUpdateOffer(offer)));
                }
                catch (Exception ex)
                {
                    Report("check failed: " + ex.Message);
                }
            });
        }

        public static UpdateOffer FetchOffer()
        {
            var manifestUrl = string.IsNullOrEmpty(ManifestOverride) ? ManifestUrl : ManifestOverride;
            var trusted = "https://github.com/" + Owner + "/" + Repo + "/releases/";
            if (!manifestUrl.StartsWith(trusted, StringComparison.OrdinalIgnoreCase)) return null;
            var cut = manifestUrl.LastIndexOf('/');
            if (cut <= trusted.Length) return null;

            string json;
            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(12);
                client.DefaultRequestHeaders.Add("User-Agent", "CafeCashier/" + CurrentVersion);
                json = client.GetStringAsync(manifestUrl).GetAwaiter().GetResult();
            }
            if (string.IsNullOrWhiteSpace(json)) return null;

            var version = Field(json, "version");
            var setup = Field(json, "setup");
            var sha = Field(json, "sha256");
            var sizeText = Field(json, "size");
            if (version == null || setup == null || sha == null || sizeText == null) return null;

            long size;
            if (!long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out size)) return null;

            var offer = new UpdateOffer
            {
                Version = version.Trim().TrimStart('v', 'V'),
                SetupName = setup.Trim(),
                Size = size,
                Sha256 = sha.Trim().ToLowerInvariant(),
                BaseUrl = manifestUrl.Substring(0, cut + 1)
            };

            // The file has to be the one this version's release names, and nothing else: a manifest
            // that points anywhere else, or at a file too small or too large to be the program, is
            // treated as no update at all rather than guessed at.
            if (offer.SetupName != "CafeCashier-" + offer.Version + "-setup.exe") return null;
            if (offer.Size < MinPlausibleSize || offer.Size > MaxPlausibleSize) return null;
            if (!Regex.IsMatch(offer.Sha256, "^[0-9a-f]{64}$")) return null;
            if (!Version.TryParse(offer.Version, out _)) return null;
            return offer;
        }

        private static string Field(string json, string key)
        {
            var match = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"?([^\",}]+)\"?");
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }

        public static bool IsNewer(string candidate, string current)
        {
            Version a, b;
            if (!Version.TryParse(candidate, out a)) return false;
            if (!Version.TryParse(current, out b)) return false;
            return a > b;
        }

        // ---------------- the install he asked for ----------------

        public static void Install(MainWindow window, UpdateOffer offer)
        {
            Task.Run(() =>
            {
                try { InstallWorker(window, offer); }
                catch (Exception ex)
                {
                    Report("install failed: " + ex.Message);
                    Fail(window, "تعذر تحديث البرنامج: " + ex.Message, offer);
                }
            });
        }

        private static void InstallWorker(MainWindow window, UpdateOffer offer)
        {
            var target = Path.Combine(UpdatesFolder, offer.SetupName);

            // 1. the file, from the release's own asset address
            if (File.Exists(target) && VerifyFile(target, offer, out _))
            {
                Report("download: already here and verified " + target);
            }
            else
            {
                if (File.Exists(target)) { try { File.Delete(target); } catch { } }
                Status(window, "بينزّل التحديث…", 0);
                var part = target + ".part";
                Download(offer, part, fraction => Status(window, "بينزّل التحديث… " + (int)Math.Round(fraction * 100) + "%", fraction));
                string error;
                if (!VerifyFile(part, offer, out error))
                {
                    try { File.Delete(part); } catch { }
                    Report("download: rejected — " + error);
                    Fail(window, "ملف التحديث اللي نزل مش مطابق للإصدار المنشور، فمش هيتثبّت. " + error, offer);
                    return;
                }
                if (File.Exists(target)) { try { File.Delete(target); } catch { } }
                File.Move(part, target);
                Report("download: verified " + target + " (" + offer.Size + " bytes, sha256 " + offer.Sha256 + ")");
            }

            // 2. the database, copied and read back before anything is replaced
            Status(window, "بياخد نسخة احتياطية من البيانات…", -1);
            string backup;
            string backupError;
            if (!BackupAndVerify(out backup, out backupError))
            {
                Report("backup: refused — " + backupError);
                Fail(window, "التحديث مش هيكمل لأن نسخة البيانات الاحتياطية ما اتعملتش (" + backupError + "). بياناتك زي ما هي.", offer);
                return;
            }
            Report("backup: " + backup);

            // 3. a quiet moment: never in the middle of a bill or a shift close
            Status(window, "بيستنى لحظة آمنة عشان يثبّت…", -1);
            var waited = 0;
            while (!Force && (UpdateGate.IsBusy || OtherWindowsOpen(window)))
            {
                if (waited >= 600)
                {
                    Report("install: deferred, the counter stayed busy");
                    window.Dispatcher.BeginInvoke(new Action(() =>
                        window.ShowUpdateStatus("التحديث نزل وجاهز. هيتركّب لما تفتح البرنامج تاني.", -1)));
                    return;
                }
                Thread.Sleep(1000);
                waited++;
            }

            // 4. hand over to a helper that survives this process closing
            var place = "";
            window.Dispatcher.Invoke(new Action(() => place = window.CurrentPlace()));
            SaveReturnPlace(place);
            Report("install: place=" + place);

            var appExe = Process.GetCurrentProcess().MainModule.FileName;
            var log = string.IsNullOrEmpty(ReportPath) ? Path.Combine(UpdatesFolder, "after-update.log") : ReportPath;
            var cmd = Path.Combine(UpdatesFolder, "apply-update.cmd");
            var lines = new[]
            {
                "@echo off",
                "timeout /t 2 /nobreak >nul",
                "start /wait \"\" \"" + target + "\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS",
                "set \"APP=%ProgramFiles%\\GhonemPos\\CafeCashier.exe\"",
                "if not exist \"%APP%\" set \"APP=" + appExe + "\"",
                "start \"\" \"%APP%\" --after-update \"" + log + "\"",
                "del \"%~f0\""
            };
            File.WriteAllText(cmd, string.Join("\r\n", lines) + "\r\n", Encoding.Default);
            Report("install: running " + cmd);
            Status(window, "بيثبّت التحديث ويقفل ويفتح تاني…", -1);

            var start = new ProcessStartInfo("cmd.exe", "/c \"\"" + cmd + "\"\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(start);
            Report("install: helper started");
            Status(window, "بيثبّت التحديث ويقفل ويفتح تاني…", -1);
            window.Dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown()));

            // If the window will not close itself for any reason, the process still has to go: the
            // installer cannot replace files that are open. Everything that mattered was written
            // before this point, and SQLite finishes an interrupted write on the next open.
            Thread.Sleep(5000);
            Report("install: still running, leaving the process so the installer can replace it");
            Environment.Exit(0);
        }

        private static void Download(UpdateOffer offer, string partPath, Action<double> progress)
        {
            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromMinutes(10);
                client.DefaultRequestHeaders.Add("User-Agent", "CafeCashier/" + CurrentVersion);
                using (var response = client.GetAsync(offer.DownloadUrl, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                {
                    response.EnsureSuccessStatusCode();
                    var total = response.Content.Headers.ContentLength.HasValue ? response.Content.Headers.ContentLength.Value : offer.Size;
                    using (var source = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (var file = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[81920];
                        long written = 0;
                        var lastReport = 0.0;
                        while (true)
                        {
                            var read = source.Read(buffer, 0, buffer.Length);
                            if (read <= 0) break;
                            file.Write(buffer, 0, read);
                            written += read;
                            var fraction = total > 0 ? Math.Min(1.0, written / (double)total) : 0;
                            if (progress != null && (fraction - lastReport >= 0.02 || fraction >= 1.0))
                            {
                                lastReport = fraction;
                                progress(fraction);
                            }
                        }
                    }
                }
            }
            Report("download: bytes=" + new FileInfo(partPath).Length.ToString(CultureInfo.InvariantCulture));
        }

        private static bool VerifyFile(string path, UpdateOffer offer, out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(path)) { error = "الملف مش موجود"; return false; }
                var info = new FileInfo(path);
                if (info.Length != offer.Size) { error = "حجم الملف " + info.Length + " مش " + offer.Size; return false; }
                string hash;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(path))
                {
                    hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                }
                if (!string.Equals(hash, offer.Sha256, StringComparison.Ordinal))
                {
                    error = "البصمة مختلفة";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// A copy of the database, then that copy opened and read back. If either half fails the
        /// update stops here: a shop's tables and shifts are worth more than a new version.
        /// </summary>
        private static bool BackupAndVerify(out string path, out string error)
        {
            path = null;
            error = null;
            try
            {
                path = Backup.BackupNow();
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) { error = "النسخة مش مكتوبة"; return false; }
                if (new FileInfo(path).Length < 4096) { error = "النسخة فاضية"; return false; }
                if (!Backup.Verify(path)) { error = "النسخة مش مقروءة"; return false; }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool OtherWindowsOpen(Window main)
        {
            try
            {
                foreach (Window window in Application.Current.Windows)
                {
                    if (window == main || !window.IsVisible) continue;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void Status(MainWindow window, string text, double fraction)
        {
            try { window.Dispatcher.BeginInvoke(new Action(() => window.ShowUpdateStatus(text, fraction))); } catch { }
        }

        private static void Fail(MainWindow window, string reason, UpdateOffer offer)
        {
            try { window.Dispatcher.BeginInvoke(new Action(() => window.ShowUpdateFallback(reason, offer))); } catch { }
        }

        // ---------------- coming back to the same screen ----------------

        private static string ReturnPlacePath { get { return Path.Combine(UpdatesFolder, "return.txt"); } }

        public static void SaveReturnPlace(string place)
        {
            try
            {
                if (string.IsNullOrEmpty(place)) { if (File.Exists(ReturnPlacePath)) File.Delete(ReturnPlacePath); return; }
                File.WriteAllText(ReturnPlacePath, place, Encoding.UTF8);
            }
            catch { }
        }

        public static void RestorePlace(MainWindow window)
        {
            try
            {
                if (!File.Exists(ReturnPlacePath)) return;
                var place = File.ReadAllText(ReturnPlacePath, Encoding.UTF8).Trim();
                File.Delete(ReturnPlacePath);
                if (string.IsNullOrEmpty(place)) return;
                Report("restore: " + place);
                window.GoToPlace(place);
            }
            catch { }
        }
    }
}
