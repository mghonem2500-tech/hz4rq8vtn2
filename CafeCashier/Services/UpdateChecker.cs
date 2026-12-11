using System;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;

namespace CafeCashier.Services
{
    public class UpdateInfo
    {
        public string Version { get; set; }
        public string Url { get; set; }
        public string Notes { get; set; }
    }

    public static class UpdateChecker
    {
        public const string Owner = "mghonem2500-tech";
        public const string Repo = "hz4rq8vtn2";
        private static readonly Uri LatestRelease = new Uri("https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest");

        public static string CurrentVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static UpdateInfo Check()
        {
            try
            {
                using (var client = new HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(12);
                    client.DefaultRequestHeaders.Add("User-Agent", "CafeCashier/" + CurrentVersion);
                    client.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
                    var json = client.GetStringAsync(LatestRelease).GetAwaiter().GetResult();

                    var tag = Extract(json, "tag_name");
                    var url = Extract(json, "html_url");
                    if (string.IsNullOrWhiteSpace(tag)) return null;

                    var latest = tag.TrimStart('v', 'V');
                    if (!IsNewer(latest, CurrentVersion)) return null;

                    return new UpdateInfo { Version = latest, Url = url, Notes = Extract(json, "name") };
                }
            }
            catch
            {
                return null; // offline or GitHub unreachable: the cashier keeps working
            }
        }

        public static void CheckInBackground(Window window)
        {
            Task.Run(() =>
            {
                var info = Check();
                if (info == null) return;
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    var main = window as MainWindow;
                    if (main != null) main.ShowUpdateBanner(info);
                }));
            });
        }

        private static bool IsNewer(string candidate, string current)
        {
            Version a, b;
            if (!Version.TryParse(candidate, out a)) return false;
            if (!Version.TryParse(current, out b)) return false;
            return a > b;
        }

        private static string Extract(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var match = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!match.Success) return null;
            return Regex.Unescape(match.Groups[1].Value);
        }
    }
}
