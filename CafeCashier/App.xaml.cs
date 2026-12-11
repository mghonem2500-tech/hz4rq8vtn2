using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier
{
    public partial class App : Application
    {
        public static string StartupError { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            var ar = new CultureInfo("ar-EG");
            var numbers = (NumberFormatInfo)ar.NumberFormat.Clone();
            numbers.NativeDigits = new[] { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
            numbers.DigitSubstitution = DigitShapes.None;
            ar.NumberFormat = numbers;
            Thread.CurrentThread.CurrentCulture = ar;
            Thread.CurrentThread.CurrentUICulture = ar;
            CultureInfo.DefaultThreadCurrentCulture = ar;
            CultureInfo.DefaultThreadCurrentUICulture = ar;

            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("en-US")));

            string mode = e.Args.Length > 0 ? e.Args[0].TrimStart('-').ToLowerInvariant() : "";

            try
            {
                if (mode == "selftest")
                {
                    string logPath = e.Args.Length > 1 ? e.Args[1] : Path.Combine(Path.GetTempPath(), "cafecashier-selftest.log");
                    int code = SelfTest.Run(logPath);
                    Shutdown(code);
                    return;
                }

                if (mode == "render")
                {
                    string dir = e.Args.Length > 1 ? e.Args[1] : Path.Combine(Path.GetTempPath(), "cafecashier-render");
                    int code = SelfTest.RenderAll(dir);
                    Shutdown(code);
                    return;
                }

                if (mode == "upgrade-marker-write" || mode == "seed-legacy")
                {
                    Shutdown(UpgradeMarker.Write(e.Args.Length > 1 ? e.Args[1] : "marker", mode == "seed-legacy", e.Args.Length > 2 ? e.Args[2] : null));
                    return;
                }

                if (mode == "upgrade-marker-read")
                {
                    Shutdown(UpgradeMarker.Read(e.Args.Length > 1 ? e.Args[1] : null));
                    return;
                }

                // data first: a stable folder, a one-time copy of older data, a copy before the schema moves
                var path = Db.ResolvePath();
                Db.Configure(path);
                Db.MigrateLegacyIfNeeded(path);
                Backup.BackupBeforeUpgrade();
                Db.Initialize();
                Backup.MarkVersion();
                ThemeManager.ApplySaved();
                Backup.RunIfDue();

                var window = new MainWindow();
                MainWindow = window;
                window.Show();

                UpdateChecker.CheckInBackground(window);
            }
            catch (Exception ex)
            {
                StartupError = ex.ToString();
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "cafecashier-startup-error.txt"), StartupError);
                }
                catch { }
                if (mode != "selftest" && mode != "render")
                {
                    MessageBox.Show("تعذر تشغيل البرنامج:\n" + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                Shutdown(2);
            }
        }
    }
}
