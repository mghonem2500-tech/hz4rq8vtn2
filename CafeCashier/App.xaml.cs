using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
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

        internal static string LastStep = "(nothing yet)";

        internal static void LogStep(string step)
        {
            LastStep = step;
            Log("step: " + step);
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // WPF's default is OnLastWindowClose, and the splash is the only window at the moment it
            // is closed. That let the application shut itself down one line before the main window
            // was shown, with no exception and nothing left in the task bar. Startup owns the lifetime
            // explicitly now, and hands it back to the main window once that window is really up.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Log("shutdown mode: explicit during startup");
            Exit += (s2, a) => Log("application exit, exit code " + a.ApplicationExitCode + ", last step: " + LastStep);
            Dispatcher.ShutdownStarted += (s2, a) => Log("dispatcher shutdown started, last step: " + LastStep);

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

                if (mode == "startup-check")
                {
                    // the real path, the one no other check walks: splash shown and closed, the login
                    // window filled in through its own handler, then the main window. It fails the
                    // build if the main window is not visible afterwards or the process has gone.
                    RunStartupCheck(e.Args.Length > 1 ? e.Args[1] : Path.Combine(Path.GetTempPath(), "cafecashier-startup-check.log"));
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

                if (mode == "after-update")
                {
                    // the relaunch that follows an update records itself, then the program carries
                    // on into a completely normal start
                    AutoUpdate.ReportPath = e.Args.Length > 1 ? e.Args[1] : null;
                    AutoUpdate.Report("after-update: started version " + UpdateChecker.CurrentVersion);
                }

                if (mode == "update-test")
                {
                    AutoUpdate.ManifestOverride = e.Args.Length > 2 ? e.Args[2] : null;
                    RunUpdateTest(e.Args.Length > 1 ? e.Args[1] : Path.Combine(Path.GetTempPath(), "cafecashier-update-test.txt"));
                    return;
                }

                if (mode == "seed-demo")
                {
                    Shutdown(UpgradeMarker.SeedDemo(e.Args.Length > 1 ? e.Args[1] : null));
                    return;
                }

                if (mode == "data-fingerprint")
                {
                    Shutdown(UpgradeMarker.Fingerprint(e.Args.Length > 1 ? e.Args[1] : null));
                    return;
                }

                // one program per machine: a second start brings the window that is already open to
                // the front instead of opening a second one that nobody can find
                if (!TakeSingleInstanceLock())
                {
                    SurfaceRunningWindow();
                    Shutdown(0);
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
                try
                {
                    AppData.Prepare();
                }
                catch (Exception dataError)
                {
                    if (!RecoverFromDataFailure(dataError)) return;
                }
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

                // a shop with no manager has no way in and no way to grant one: ask for the one
                // account that matters before anything else opens
                if (UserRepo.ActiveManagers() == 0)
                {
                    splash.SetStatus("حساب المدير…");
                    LogStep("open setup for the missing manager");
                    var manager = new SetupWindow();
                    manager.StartManagerOnly();
                    if (manager.ShowDialog() != true || UserRepo.ActiveManagers() == 0)
                    {
                        splash.Close();
                        Shutdown(0);
                        return;
                    }
                }

                if (Session.Current == null)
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
                FitToVisibleScreen(window);
                MainWindow = window;
                window.Show();
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                LogStep("main window shown, shutdown mode handed to the main window");
                LogWindowPlacement("main window shown", window);
                KeepOnScreen(window);
                LogAgainInAMoment(window);

                // the update check runs off the UI thread and only ever puts a question on screen
                AutoUpdate.Check(window);
                Dispatcher.BeginInvoke(new Action(() => AutoUpdate.RestorePlace(window)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                StartupError = ex.ToString();
                if (mode != "selftest" && mode != "render") Report("بدء التشغيل", ex);
                Shutdown(2);
            }
        }

        /// <summary>
        /// The build's own proof that the update works end to end: the program is told it is an old
        /// version, finds the real published release, and takes the offer without a dialog. The
        /// updater downloads it, verifies it, backs the database up, installs it silently and
        /// relaunches, and this process goes away at the moment it hands over.
        /// </summary>
        private void RunUpdateTest(string reportPath)
        {
            try
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                AutoUpdate.ReportPath = reportPath;
                AutoUpdate.PretendVersion = "0.0.1";
                AutoUpdate.Force = true;
                AutoUpdate.AutoAccept = true;
                AutoUpdate.Report("update-test: starting, pretending to be 0.0.1");

                AppData.Prepare();
                ThemeManager.ApplySaved();
                if (SettingsRepo.GetInt("setup_done", 0) != 1) SettingsRepo.Set("setup_done", "1");
                if (UserRepo.ActiveManagers() == 0) UserRepo.Add("المدير", "manager", "1234", UserRepo.Manager);
                var account = UserRepo.All(true).FirstOrDefault();
                if (account != null) Session.SignIn(account);

                var window = new MainWindow();
                FitToVisibleScreen(window);
                MainWindow = window;
                window.Show();
                AutoUpdate.Check(window);

                var deadline = DateTime.UtcNow.AddMinutes(6);
                while (DateTime.UtcNow < deadline)
                {
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                    timer.Tick += (s2, a2) => { timer.Stop(); frame.Continue = false; };
                    timer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                }
                AutoUpdate.Report("update-test: nothing was installed before the deadline");
            }
            catch (Exception ex)
            {
                AutoUpdate.Report("update-test threw: " + ex.GetType().Name + ": " + ex.Message);
            }
            Shutdown(1);
        }

        /// <summary>
        /// Walks the startup the way the shop walks it: a splash that is shown and then closed, the
        /// login window with its credentials submitted through its own click handler, then the main
        /// window. The build fails if the main window is not visible or the application has ended,
        /// which is the failure that no render could ever show.
        /// </summary>
        private void RunStartupCheck(string logPath)
        {
            var lines = new List<string>();
            try
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                LogStep("check: splash");
                var splash = new SplashWindow();
                splash.Show();

                LogStep("check: prepare data");
                splash.SetStatus("تجهيز البيانات…");
                AppData.Prepare();
                ThemeManager.ApplySaved();
                Backup.RunIfDue();

                if (SettingsRepo.GetInt("setup_done", 0) != 1) SettingsRepo.Set("setup_done", "1");
                if (UserRepo.Count() == 0) UserRepo.Add("المدير", "manager", "1234", UserRepo.Manager);

                var account = UserRepo.All(true).FirstOrDefault();
                if (account == null)
                {
                    lines.Add("FAIL no user to sign in with");
                }
                else
                {
                    LogStep("check: login window");
                    var login = new LoginWindow();
                    login.Loaded += (s2, a2) => login.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        login.UsernameBox.Text = account.Username;
                        login.PinBox.Password = "1234";
                        login.SignIn_Click(null, null);
                    }));
                    var accepted = login.ShowDialog() == true;
                    lines.Add((accepted ? "PASS " : "FAIL ") + "login accepted through the login window");
                }

                LogStep("check: close the splash, as the real startup does");
                splash.Close();

                LogStep("check: open the main window");
                var window = new MainWindow();
                FitToVisibleScreen(window);
                MainWindow = window;
                window.Show();
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                LogStep("check: main window shown");

                // give the dispatcher two seconds of real life: this is the window in which the old
                // build closed the last window, decided it was finished, and ended the process
                var frame = new System.Windows.Threading.DispatcherFrame();
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (s2, a2) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);

                lines.Add((window.IsVisible ? "PASS " : "FAIL ") + "main window is visible");
                lines.Add((Windows.Count > 0 ? "PASS " : "FAIL ") + "the application is still running with a window open");
                lines.Add((window.ContentHost != null && window.ContentHost.Content != null ? "PASS " : "FAIL ") +
                          "a screen is loaded in the main window" +
                          (window.ContentHost == null || window.ContentHost.Content == null ? "" : " (" + window.ContentHost.Content.GetType().Name + ")"));
            }
            catch (Exception ex)
            {
                lines.Add("FAIL startup check threw: " + ex.GetType().Name + ": " + ex.Message);
                Log("startup check threw:" + Environment.NewLine + ex);
            }

            foreach (var line in lines) Log("startup check: " + line);
            try { File.WriteAllLines(logPath, lines.ToArray()); } catch { }
            var failed = lines.Count(l => l.StartsWith("FAIL")) ;
            Log("startup check: " + (failed == 0 ? "all checks passed" : failed + " check(s) failed"));
            Current.Shutdown(failed == 0 ? 0 : 1);
        }

        private static Mutex _instanceLock;

        /// <summary>
        /// Only one copy runs. A second start must show the window that is already open, because a
        /// second invisible window is indistinguishable from a program that did not start.
        /// </summary>
        private static bool TakeSingleInstanceLock()
        {
            try
            {
                _instanceLock = new Mutex(true, "GhonemPos.CafeCashier", out var createdNew);
                Log("single instance: " + (createdNew ? "this is the first copy" : "another copy is already running"));
                return createdNew;
            }
            catch (Exception ex)
            {
                Log("single instance check failed:" + Environment.NewLine + ex);
                return true;
            }
        }

        private static void SurfaceRunningWindow()
        {
            try
            {
                var self = Process.GetCurrentProcess().Id;
                foreach (var process in Process.GetProcessesByName("CafeCashier"))
                {
                    if (process.Id == self) continue;
                    var handle = process.MainWindowHandle;
                    if (handle == IntPtr.Zero) continue;
                    ShowWindow(handle, 9); // SW_RESTORE, in case it is minimized
                    SetForegroundWindow(handle);
                    Log("brought the running window forward, process " + process.Id);
                    return;
                }
                Log("another copy is running but no window could be found for it");
            }
            catch (Exception ex)
            {
                Log("could not surface the running window:" + Environment.NewLine + ex);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr handle);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr handle, int command);

        /// <summary>
        /// A window that opens where nobody can see it is the same as a program that does not open.
        /// The rectangle is clamped into the screen that is connected right now, on every start, and
        /// the numbers go to the log so the next report names them instead of describing symptoms.
        /// </summary>
        private static void FitToVisibleScreen(Window window)
        {
            try
            {
                var wa = SystemParameters.WorkArea;
                if (window.MinWidth > wa.Width) window.MinWidth = wa.Width;
                if (window.MinHeight > wa.Height) window.MinHeight = wa.Height;

                var width = window.Width;
                var height = window.Height;
                if (double.IsNaN(width) || width <= 0) width = window.MinWidth > 0 ? window.MinWidth : 1024;
                if (double.IsNaN(height) || height <= 0) height = window.MinHeight > 0 ? window.MinHeight : 720;
                if (width > wa.Width) width = wa.Width;
                if (height > wa.Height) height = wa.Height;

                window.Width = width;
                window.Height = height;
                // CenterScreen centres on the primary monitor whatever the saved position says; the
                // manual position below is the only one that is checked against a real screen first
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = wa.Left + Math.Max(0, (wa.Width - width) / 2);
                window.Top = wa.Top + Math.Max(0, (wa.Height - height) / 2);
                Log("placement before show: " + Describe(window) +
                    " workarea " + wa.Left.ToString("0") + "," + wa.Top.ToString("0") + " " + wa.Width.ToString("0") + "x" + wa.Height.ToString("0") +
                    " virtual " + SystemParameters.VirtualScreenLeft.ToString("0") + "," + SystemParameters.VirtualScreenTop.ToString("0") + " " +
                    SystemParameters.VirtualScreenWidth.ToString("0") + "x" + SystemParameters.VirtualScreenHeight.ToString("0") +
                    " dpi " + Dpi(window));
            }
            catch (Exception ex)
            {
                Log("placement failed:" + Environment.NewLine + ex);
            }
        }

        /// <summary>After it is up: if no part of it is on a connected screen, put it on the primary one.</summary>
        private static void KeepOnScreen(Window window)
        {
            try
            {
                var left = window.Left;
                var top = window.Top;
                var width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
                var height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
                var vLeft = SystemParameters.VirtualScreenLeft;
                var vTop = SystemParameters.VirtualScreenTop;
                var vRight = vLeft + SystemParameters.VirtualScreenWidth;
                var vBottom = vTop + SystemParameters.VirtualScreenHeight;

                var onScreen = left < vRight && left + width > vLeft && top < vBottom && top + height > vTop;
                if (onScreen && window.WindowState != WindowState.Minimized) return;

                var wa = SystemParameters.WorkArea;
                window.WindowState = WindowState.Normal;
                window.Left = wa.Left;
                window.Top = wa.Top;
                Log("placement corrected to the primary screen: " + Describe(window));
            }
            catch (Exception ex)
            {
                Log("placement check failed:" + Environment.NewLine + ex);
            }
        }

        /// <summary>
        /// The other way a shown window is invisible is opacity: a fade whose completion never fires
        /// leaves a window at zero with nothing wrong in its rectangle. One second later the log says
        /// what the opacity and visibility actually are, and a stuck fade is undone rather than left.
        /// </summary>
        private static void LogAgainInAMoment(Window window)
        {
            try
            {
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                timer.Tick += (s2, e2) =>
                {
                    timer.Stop();
                    try
                    {
                        Log("main window one second later: " + Describe(window) + " state " + window.WindowState +
                            " visible " + window.IsVisible + " opacity " + window.Opacity.ToString("0.00"));
                        if (window.Opacity < 0.99)
                        {
                            window.Opacity = 1;
                            Log("opacity was left below full and has been set to 1");
                        }
                    }
                    catch { }
                };
                timer.Start();
            }
            catch (Exception ex)
            {
                Log("could not schedule the one second check:" + Environment.NewLine + ex);
            }
        }

        private static void LogWindowPlacement(string where, Window window)
        {
            try
            {
                Log(where + ": " + Describe(window) + " state " + window.WindowState +
                    " visible " + window.IsVisible + " opacity " + window.Opacity.ToString("0.00") +
                    " dpi " + Dpi(window));
            }
            catch { }
        }

        private static string Describe(Window window)
        {
            try
            {
                return "left=" + window.Left.ToString("0") + " top=" + window.Top.ToString("0") +
                       " width=" + window.ActualWidth.ToString("0") + " height=" + window.ActualHeight.ToString("0");
            }
            catch { return "(unreadable)"; }
        }

        private static string Dpi(Window window)
        {
            try
            {
                var source = System.Windows.PresentationSource.FromVisual(window);
                if (source == null) return "unknown";
                var matrix = source.CompositionTarget.TransformToDevice;
                return (96 * matrix.M11).ToString("0");
            }
            catch { return "unknown"; }
        }

        /// <summary>
        /// A data file that cannot be opened must not end the process. The old file is moved aside
        /// and a fresh one is created, so the program still opens and the shop's old data is still
        /// on disk under a name it can be told about. Every step here is written to the log first.
        /// </summary>
        private static bool RecoverFromDataFailure(Exception first)
        {
            Log("data failure:" + Environment.NewLine + first);
            string path = null;
            try { path = Db.ResolvePath(); } catch { }
            Log("data path: " + (path ?? "(unknown)"));

            string movedTo = null;
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    movedTo = path + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    File.Move(path, movedTo);
                    foreach (var suffix in new[] { "-wal", "-shm" })
                    {
                        try
                        {
                            if (File.Exists(path + suffix)) File.Move(path + suffix, movedTo + suffix);
                        }
                        catch { }
                    }
                    Log("moved the unusable data file to " + movedTo);
                }
            }
            catch (Exception moveError)
            {
                movedTo = null;
                Log("could not move the data file aside:" + Environment.NewLine + moveError);
            }

            try
            {
                LogStep("prepare data (fresh file)");
                AppData.Prepare();
                LogStep("prepare data (fresh file) ok");
                try
                {
                    MessageBox.Show(
                        "تعذر فتح ملف البيانات القديم، فتم نقله جانباً وبدأ البرنامج بملف جديد.\n\n" +
                        "الملف القديم محفوظ في:\n" + (movedTo ?? path ?? "(غير معروف)") + "\n\n" +
                        first.Message,
                        "ملف البيانات", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch { }
                return true;
            }
            catch (Exception second)
            {
                Report("ملف البيانات: " + (path ?? "(غير معروف)"), second);
                Current.Shutdown(2);
                return false;
            }
        }

        /// <summary>
        /// Logs the exception with its stack and tells the owner in a plain Windows box. Deliberately
        /// not the themed dialog: the themed dialog is one of the things that can be the failure.
        /// </summary>
        internal static void Report(string where, Exception ex)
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
