// Switching, starting with Windows and installing for Claude Switcher. The windows are in Ui.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

[assembly: AssemblyTitle("Claude Switcher")]
[assembly: AssemblyProduct("Claude Switcher")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace ClaudeSwitcher
{
    // Which account is in use, and moving between them. Use from the UI thread.
    public class Switcher : IDisposable
    {
        public readonly Store Store;
        readonly string testMain; // tests only: a stand-in for Claude's real data folder
        LinkGuard guard;
        bool switching;

        public Switcher(Store store, string testMain)
        {
            Store = store;
            this.testMain = testMain;
            if (testMain != null) store.Data.MainDir = testMain;
            Reconcile();
        }

        public Profile Current { get { return Store.Find(Store.Data.CurrentId); } }

        List<RunningClaude> Running()
        {
            var all = Claude.Running();
            if (testMain != null)
                all.RemoveAll(r => !Claude.SameDir(r.Dir, testMain) && !Store.Data.Profiles.Any(p => Claude.SameDir(r.Dir, Store.DirOf(p.Id))));
            return all;
        }

        public bool IsRunning(string id)
        {
            return Running().Any(r => Claude.SameDir(r.Dir, Store.DirOf(id)));
        }

        // Keeps up with Claude being opened or moved by something other than the switcher.
        public void Reconcile()
        {
            if (switching) return;
            var running = Running();
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Claude-Data") + "\\";
            string usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude");
            var main = running.FirstOrDefault(r => testMain != null ? Claude.SameDir(r.Dir, testMain)
                : Claude.SameDir(r.Dir, usual) || r.Dir.StartsWith(local, StringComparison.OrdinalIgnoreCase));
            bool changed = false;
            if (main != null)
            {
                if (!Claude.SameDir(main.Dir, Store.Data.MainDir)) { Store.Data.MainDir = main.Dir; changed = true; }
                if (Store.Data.CurrentId != Store.MainId) { Store.Data.CurrentId = Store.MainId; changed = true; }
            }
            else
            {
                var added = Store.Data.Profiles.FirstOrDefault(p => p.Id != Store.MainId &&
                    running.Any(r => Claude.SameDir(r.Dir, Store.DirOf(p.Id))));
                if (added != null && added.Id != Store.Data.CurrentId) { Store.Data.CurrentId = added.Id; changed = true; }
            }
            if (changed) Store.Save();
            SetGuard(main == null && Store.Data.CurrentId != Store.MainId);
        }

        void SetGuard(bool on)
        {
            if (on && guard == null) guard = new LinkGuard(Store.Data.MainDir, OnMainLaunch);
            if (!on && guard != null) { guard.Dispose(); guard = null; }
        }

        // Something tried to start the main profile: a claude:// link, the Start menu, or Claude after an update.
        void OnMainLaunch(string[] args)
        {
            bool hidden = args.Contains("--startup"); // Claude starting with Windows
            string dir = Store.DirOf(Store.Data.CurrentId);
            string link = args.FirstOrDefault(Claude.IsLink);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Claude.Launch(dir, link, hidden); } catch (Exception e) { Trace.WriteLine(e); }
            });
        }

        void Launch(string id)
        {
            Claude.Launch(id == Store.MainId ? testMain : Store.DirOf(id), null);
        }

        bool OthersRunning(string id)
        {
            return Running().Any(r => !Claude.SameDir(r.Dir, Store.DirOf(id)));
        }

        bool Focus(string id)
        {
            var r = Running().FirstOrDefault(x => Claude.SameDir(x.Dir, Store.DirOf(id)));
            return r != null && Claude.BringToFront(r.Pid);
        }

        // Closes any other account, opens this one if needed and puts it in front.
        // Returns null when done, or a message to show.
        public async Task<string> SwitchTo(string id)
        {
            if (switching) return "A switch is already under way.";
            switching = true;
            try
            {
                if (id == Store.Data.CurrentId && !OthersRunning(id) && Focus(id)) return null;
                foreach (var r in Running().Where(r => !Claude.SameDir(r.Dir, Store.DirOf(id))))
                {
                    int pid = r.Pid;
                    if (!await Task.Run(() => Claude.Close(pid, 30000)))
                        return "Claude did not close, so nothing was switched. It may be waiting for an answer from you. " +
                            "Quit it from its tray icon, then try again.";
                }
                Store.Data.CurrentId = id;
                Store.Save();
                SetGuard(id != Store.MainId);
                Launch(id);
                for (int i = 0; i < 100 && !IsRunning(id); i++) await Task.Delay(200);
                if (!IsRunning(id)) return "Claude was asked to start but has not opened yet.";
                for (int i = 0; i < 75 && !Focus(id); i++) await Task.Delay(200); // its window comes a little later
                return null;
            }
            catch (Exception e) { return e.Message; }
            finally { switching = false; }
        }

        public void Dispose() { SetGuard(false); }
    }

    // "Start with Windows", for this user only.
    public static class Startup
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; // Task Manager's on/off list

        static string Command { get { return "\"" + Program.ExePath + "\" --tray"; } }

        public static bool IsOn(string name)
        {
            using (var run = Registry.CurrentUser.OpenSubKey(Run))
            using (var approved = Registry.CurrentUser.OpenSubKey(Approved))
            {
                if (run == null || !string.Equals(run.GetValue(name) as string, Command, StringComparison.OrdinalIgnoreCase)) return false;
                var flag = approved == null ? null : approved.GetValue(name) as byte[];
                return flag == null || flag.Length == 0 || (flag[0] & 1) == 0;
            }
        }

        public static void Set(string name, bool on)
        {
            using (var run = Registry.CurrentUser.CreateSubKey(Run))
            using (var approved = Registry.CurrentUser.OpenSubKey(Approved, true))
            {
                if (on) run.SetValue(name, Command); else run.DeleteValue(name, false);
                if (approved != null) approved.DeleteValue(name, false);
            }
        }
    }

    static class Program
    {
        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }

        [STAThread]
        static int Main(string[] args)
        {
            string testHome = Environment.GetEnvironmentVariable("CLAUDE_SWITCHER_TEST_HOME");
            string home = testHome ?? Store.DefaultHome;
            var app = Ui.CreateApp();
            if (testHome == null && OfferInstall(home)) return 0;

            bool first;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset,
                "Local\\ClaudeSwitcher-" + (uint)home.ToLowerInvariant().GetHashCode(), out first))
            {
                if (!first) { show.Set(); return 0; }
                Directory.CreateDirectory(home);
                var switcher = new Switcher(new Store(home), testHome == null ? null : Path.Combine(testHome, "test-main"));
                var main = new MainWindow(switcher, testHome == null ? "ClaudeSwitcher" : "ClaudeSwitcherTest");
                main.HasQuit += () => app.Shutdown();
                app.SessionEnding += (s, e) => main.Quit();
                var wait = ThreadPool.RegisterWaitForSingleObject(show, (s, t) => app.Dispatcher.BeginInvoke((Action)main.ShowMe), null, -1, false);
                if (!args.Contains("--tray")) main.ShowMe();
                app.Run();
                wait.Unregister(null);
            }
            return 0;
        }

        // Run from anywhere else, it offers to copy itself next to the profiles and add shortcuts.
        static bool OfferInstall(string home)
        {
            string me = ExePath, target = Path.Combine(home, "ClaudeSwitcher.exe");
            if (string.Equals(me, target, StringComparison.OrdinalIgnoreCase)) return false;
            if (Dialog.Ask(null, "Install Claude Switcher?", "It will be copied to " + home +
                ", with shortcuts on your desktop and in the Start menu. No administrator rights are needed.", "Install", "Cancel") == null) return true;
            try
            {
                Directory.CreateDirectory(home);
                File.Copy(me, target, true);
                foreach (var folder in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    dynamic link = shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(folder), "Claude Switcher.lnk"));
                    link.TargetPath = target;
                    link.WorkingDirectory = home;
                    link.Description = "Switch between Claude accounts";
                    link.Save();
                }
                // Through Explorer, so it does not belong to whatever started this copy and close along with it.
                Process.Start("explorer.exe", "\"" + target + "\"");
            }
            catch (Exception e)
            {
                Dialog.Ask(null, "Could not install", e.Message +
                    "\n\nIf Claude Switcher is already running, quit it from its tray icon and try again.", "OK", null);
            }
            return true;
        }
    }
}
