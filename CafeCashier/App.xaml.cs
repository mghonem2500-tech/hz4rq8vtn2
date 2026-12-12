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

        /// <summary>
        /// Every step between the splash and the main window writes here, so a startup that dies
        /// leaves a file naming the step instead of vanishing. Fixed path, because the person who
        /// needs it is the shop owner, not a developer.
        /// </summary>
        public static string LogPath
        {
            get
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GhonemPos", "logs");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "startup.log");
            }
        }

        public static void Log(string line)
        {
            try
            {
                File.AppendAllText(LogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
            }
            catch { }
        }

        private static void LogStep(string step)
        {
            Log("step: " + step);
        }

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

            // nothing between here and the main window may die quietly: every unhandled exception
            // is written to the log and shown, even when the themed dialog itself is what broke
            DispatcherUnhandledException += (s2, a) =>
            {
                Report("واجهة البرنامج", a.Exception);
                a.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s2, a) =>
            {
                Report("خيط خلفي", a.ExceptionObject as Exception);
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s2, a) =>
            {
                Report("مهمة خلفية", a.Exception);
                a.SetObserved();
            };

            string mode = e.Args.Length > 0 ? e.Args[0].TrimStart('-').ToLowerInvariant() : "";
            Log("---- startup " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " version " + typeof(App).Assembly.GetName().Version + " mode=" + (mode.Length == 0 ? "normal" : mode));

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

                LogStep("install touch hook");
                TouchHook.Install();

                LogStep("open splash");
                var splash = new SplashWindow();
                splash.Show();
                var started = DateTime.UtcNow;

                // data first: a stable folder, a one-time copy of older data, a copy before the schema moves
                splash.SetStatus("تجهيز البيانات…");
                LogStep("prepare data");
                AppData.Prepare();
                LogStep("apply saved theme");
                ThemeManager.ApplySaved();
                LogStep("backup if due");
                Backup.RunIfDue();

                // first run: five short steps, then never again
                // A shop already using the program is never shown the first-time steps, even if the
                // flag is missing: the data is the proof that this is not a fresh install.
                LogStep("decide first run");
                var looksLikeFreshInstall = SettingsRepo.GetInt("setup_done", 0) != 1 && UserRepo.Count() == 0 && SettingsRepo.Get("cafe_name", "") == "";
                if (looksLikeFreshInstall)
                {
                    splash.SetStatus("إعداد أول مرة…");
                    LogStep("open setup window");
                    var setup = new SetupWindow();
                    if (setup.ShowDialog() != true)
                    {
                        splash.Close();
                        Shutdown(0);
                        return;
                    }
                }

                if (UserRepo.Count() > 0 && Session.Current == null)
                {
                    splash.SetStatus("تسجيل الدخول…");
                    LogStep("open login window");
                    var login = new LoginWindow();
                    if (login.ShowDialog() != true)
                    {
                        splash.Close();
                        Shutdown(0);
                        return;
                    }
                }

                // keep the splash visible long enough to read, not longer
                var elapsed = DateTime.UtcNow - started;
                if (elapsed.TotalMilliseconds < 1200) Thread.Sleep(1200 - (int)elapsed.TotalMilliseconds);
                splash.Close();

                LogStep("open main window");
                var window = new MainWindow();
                MainWindow = window;
                window.Show();
                LogStep("main window shown");

                UpdateChecker.CheckInBackground(window);
            }
            catch (Exception ex)
            {
                StartupError = ex.ToString();
                if (mode != "selftest" && mode != "render") Report("بدء التشغيل", ex);
                Shutdown(2);
            }
        }

        /// <summary>
        /// Logs the exception with its stack and tells the owner in a plain Windows box. Deliberately
        /// not the themed dialog: the themed dialog is one of the things that can be the failure.
        /// </summary>
        private static void Report(string where, Exception ex)
        {
            try
            {
                Log("FAILED at " + where + Environment.NewLine + (ex == null ? "(no exception object)" : ex.ToString()));
            }
            catch { }
            try
            {
                MessageBox.Show(
                    "تعذر إكمال التشغيل عند: " + where + "\n\n" + (ex == null ? "" : ex.Message) +
                    "\n\nالملف: " + LogPath,
                    "خطأ في التشغيل", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        }
    }
}
