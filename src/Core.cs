// Core of Claude Switcher: finding, closing and starting Claude, and passing links on.
// No UI in here, so the tests can drive it against throwaway folders.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ClaudeSwitcher
{
    public class Profile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public int? Tint { get; set; } // which colour, kept so it does not change when another account is removed
    }

    public class Settings
    {
        public string CurrentId { get; set; }
        public string MainDir { get; set; }
        public List<Profile> Profiles { get; set; }
        // Missing from older settings files, so each has a default.
        public bool? KeepInTray { get; set; }
        public int? SeeThrough { get; set; } // percent
        public bool? SwitchOnRelease { get; set; }
        public bool? ShowToast { get; set; }
        public double? ToastSeconds { get; set; }
        public int? ToastSpot { get; set; } // 0 to 8, left to right then down: 0 is top left, 4 the middle, 8 bottom right
        public int? HotkeyMods { get; set; }
        public int? HotkeyKey { get; set; } // 0 is off
    }

    // The profile list. Each added account gets its own data folder under <home>\profiles\<id>.
    // "main" is Claude's normal data folder, which the switcher never moves or changes.
    public class Store
    {
        public const string MainId = "main";
        public readonly string Home;
        public Settings Data;

        public string ProfilesRoot { get { return Path.Combine(Home, "profiles"); } }
        string FilePath { get { return Path.Combine(Home, "settings.json"); } }

        public static string DefaultHome
        {
            // Not in AppData: Windows can redirect AppData for programs started from inside Claude.
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ClaudeProfiles"); }
        }

        public Store(string home)
        {
            Home = home;
            Directory.CreateDirectory(ProfilesRoot);
            if (File.Exists(FilePath))
            {
                try { Data = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)); }
                catch (ArgumentException) { SetAside(); }
                catch (InvalidOperationException) { SetAside(); }
            }
            if (Data == null) Data = new Settings();
            if (Data.Profiles == null) Data.Profiles = new List<Profile>();
            if (string.IsNullOrEmpty(Data.MainDir))
                Data.MainDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude");
            Data.Profiles.RemoveAll(p => p == null || !ValidId(p.Id));
            if (Find(MainId) == null) Data.Profiles.Insert(0, new Profile { Id = MainId, Name = "Main account" });
            // A folder that is not in the list still holds a sign-in, so show it.
            foreach (string dir in Directory.GetDirectories(ProfilesRoot))
            {
                string id = Path.GetFileName(dir);
                if (ValidId(id) && Find(id) == null) Data.Profiles.Add(new Profile { Id = id, Name = id });
            }
            if (Find(Data.CurrentId) == null) Data.CurrentId = MainId;
            foreach (var p in Data.Profiles) if (p.Tint == null) p.Tint = FreeTint();
        }

        int FreeTint()
        {
            for (int t = 0; ; t++) if (!Data.Profiles.Any(p => p.Tint == t)) return t;
        }

        void SetAside()
        {
            File.Copy(FilePath, FilePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
        }

        static bool ValidId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.Length <= 40 &&
                id.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-');
        }

        public Profile Find(string id) { return Data.Profiles.FirstOrDefault(p => p.Id == id); }

        public string DirOf(string id)
        {
            return id == MainId ? Data.MainDir : Path.Combine(ProfilesRoot, id);
        }

        public void Save()
        {
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(Data));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
        }

        public Profile Add(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name.ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            string stem = sb.ToString().Trim('-');
            if (stem.Length > 30) stem = stem.Substring(0, 30).Trim('-');
            if (stem == "" || stem == MainId) stem = "account";
            string id = stem;
            for (int n = 2; Find(id) != null || Directory.Exists(DirOf(id)); n++) id = stem + "-" + n;
            Directory.CreateDirectory(DirOf(id));
            var p = new Profile { Id = id, Name = name.Trim(), Tint = FreeTint() };
            Data.Profiles.Add(p);
            Save();
            return p;
        }
    }

    public class RunningClaude
    {
        public int Pid;
        public string Dir;
    }

    public static class Claude
    {
        public const string AppId = "Claude_pzs8sxrjxfjjc!Claude";

        public static bool SameDir(string a, string b)
        {
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        // Every running copy of the app has a hidden window titled with its data folder.
        // That is how a second launch finds the first, and how the switcher tells profiles apart.
        public static List<RunningClaude> Running()
        {
            var found = new List<RunningClaude>();
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(Native.HWND_MESSAGE, h, Native.SingletonClass, null)) != IntPtr.Zero)
            {
                var title = new StringBuilder(1024);
                Native.GetWindowText(h, title, title.Capacity);
                if (title.Length == 0) continue;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (IsDesktopApp((int)pid)) found.Add(new RunningClaude { Pid = (int)pid, Dir = title.ToString() });
            }
            return found;
        }

        static bool IsDesktopApp(int pid)
        {
            IntPtr p = Native.OpenProcess(0x1000 /* query limited information */, false, pid);
            if (p == IntPtr.Zero) return false;
            try
            {
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                if (!Native.QueryFullProcessImageName(p, 0, path, ref size)) return false;
                string s = path.ToString();
                return s.IndexOf(@"\WindowsApps\Claude_", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    s.EndsWith(@"\Claude.exe", StringComparison.OrdinalIgnoreCase);
            }
            finally { Native.CloseHandle(p); }
        }

        // dir == null starts Claude the normal way, on its own data folder.
        public static void Launch(string dir, string link, bool hidden = false)
        {
            var args = new StringBuilder();
            if (dir != null) args.Append("--user-data-dir=\"").Append(dir).Append('"');
            if (hidden) args.Append(" --startup"); // what Claude itself uses when it starts with Windows
            if (link != null)
            {
                if (!IsLink(link)) throw new ArgumentException("Not a claude:// link");
                args.Append(" -- \"").Append(link).Append('"');
            }
            uint pid;
            var manager = (Native.IApplicationActivationManager)new Native.ApplicationActivationManager();
            int hr = manager.ActivateApplication(AppId, args.ToString(), 0, out pid);
            if (hr != 0) throw new InvalidOperationException(
                "Windows could not start Claude (error 0x" + hr.ToString("X8") + "). Is the Claude desktop app installed?");
        }

        public static bool IsLink(string s)
        {
            return s != null && s.StartsWith("claude://", StringComparison.OrdinalIgnoreCase) &&
                s.All(c => c > ' ' && c != '"' && c != '\\' && c < 127);
        }

        // Puts the window of a running Claude in front. False if it has none yet, or it is hidden in the tray.
        public static bool BringToFront(int pid)
        {
            IntPtr h = Native.MainWindowOf((uint)pid);
            return h != IntPtr.Zero && Native.Focus(h);
        }

        // Asks Claude to quit with the messages Windows sends when an installer needs an app closed, so it
        // saves its state first. Never forces it. Asks again because Claude has no window while it is starting.
        public static bool Close(int pid, int timeoutMs)
        {
            Process proc;
            try { proc = Process.GetProcessById(pid); }
            catch (ArgumentException) { return true; }
            using (proc)
            {
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < timeoutMs)
                {
                    Native.AskToQuit((uint)pid);
                    if (proc.WaitForExit(2000)) return true;
                }
                return false;
            }
        }
    }

    // While an added account is in use, this stands in for Claude's main profile. Windows sends every
    // claude:// link (such as the end of a Google sign-in) to the main profile. Claude's second-launch check
    // finds this window, hands over its command line and exits, and the link goes to the account in use.
    public class LinkGuard : IDisposable
    {
        readonly Action<string[]> onLaunch;
        readonly Native.WndProc proc; // kept in a field so it is not garbage collected
        IntPtr hwnd;
        static bool registered;
        static Native.WndProc classProc;
        static readonly Dictionary<IntPtr, LinkGuard> guards = new Dictionary<IntPtr, LinkGuard>();

        // Create and dispose on a thread that pumps messages.
        public LinkGuard(string mainDir, Action<string[]> onLaunch)
        {
            this.onLaunch = onLaunch;
            if (!registered)
            {
                classProc = Dispatch;
                var wc = new Native.WNDCLASSEX();
                wc.cbSize = Marshal.SizeOf(typeof(Native.WNDCLASSEX));
                wc.lpfnWndProc = classProc;
                wc.hInstance = Native.GetModuleHandle(null);
                wc.lpszClassName = Native.SingletonClass;
                if (Native.RegisterClassEx(ref wc) == 0) throw new System.ComponentModel.Win32Exception();
                registered = true;
            }
            proc = classProc;
            hwnd = Native.CreateWindowEx(0, Native.SingletonClass, mainDir, 0, 0, 0, 0, 0,
                Native.HWND_MESSAGE, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            guards[hwnd] = this;
        }

        static IntPtr Dispatch(IntPtr h, uint msg, IntPtr w, IntPtr l)
        {
            LinkGuard g;
            if (msg == Native.WM_COPYDATA && guards.TryGetValue(h, out g))
            {
                try
                {
                    string[] args = Parse(l);
                    if (args != null) g.onLaunch(args);
                }
                catch (Exception e) { Trace.WriteLine(e); }
                return (IntPtr)1; // handled: the second launch now exits quietly
            }
            return Native.DefWindowProc(h, msg, w, l);
        }

        // "START\0<folder>\0<command line>\0..." in UTF-16
        static string[] Parse(IntPtr l)
        {
            var data = (Native.COPYDATASTRUCT)Marshal.PtrToStructure(l, typeof(Native.COPYDATASTRUCT));
            if (data.lpData == IntPtr.Zero || data.cbData < 12 || data.cbData > 1024 * 1024) return null;
            string[] parts = Marshal.PtrToStringUni(data.lpData, data.cbData / 2).Split('\0');
            if (parts.Length < 3 || parts[0] != "START" || parts[2].Length == 0) return null;
            int n;
            IntPtr argv = Native.CommandLineToArgvW(parts[2], out n);
            if (argv == IntPtr.Zero) return null;
            try
            {
                var args = new string[n];
                for (int i = 0; i < n; i++) args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                return args;
            }
            finally { Native.LocalFree(argv); }
        }

        public void Dispose()
        {
            if (hwnd == IntPtr.Zero) return;
            guards.Remove(hwnd);
            Native.DestroyWindow(hwnd);
            hwnd = IntPtr.Zero;
        }
    }

    public static class Native
    {
        public const string SingletonClass = "Chrome_MessageWindow";
        public static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);
        public const uint WM_COPYDATA = 0x004A;

        public delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WNDCLASSEX
        {
            public int cbSize; public uint style; public WndProc lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
            public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
            public string lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowEx(int ex, string cls, string title, int style, int x, int y, int w, int h,
            IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder path, ref int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr CommandLineToArgvW(string cmd, out int n);
        [DllImport("kernel32.dll")] public static extern IntPtr LocalFree(IntPtr p);

        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
        public class ApplicationActivationManager { }

        [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IApplicationActivationManager
        {
            [PreserveSig]
            int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
                [MarshalAs(UnmanagedType.LPWStr)] string args, int options, out uint pid);
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);

        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint which);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        // The visible top-level window with a title. EnumWindows goes front to back, so the frontmost if there are several.
        public static IntPtr MainWindowOf(uint pid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                uint owner;
                GetWindowThreadProcessId(h, out owner);
                if (owner != pid || !IsWindowVisible(h) || GetWindow(h, 4 /* owner */) != IntPtr.Zero) return true;
                var text = new StringBuilder(64);
                if (GetClassName(h, text, 64) == 0 || !text.ToString().StartsWith("Chrome_WidgetWin") || GetWindowText(h, text, 64) == 0) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        public static bool Focus(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9 /* restore */);
            SetForegroundWindow(h);
            if (GetForegroundWindow() == h) return true;
            // Windows only lets the program that had the last key press do this, so press a key that means nothing.
            KeyCatcher.HideWinKeyPress();
            SetForegroundWindow(h);
            return GetForegroundWindow() == h;
        }

        public static void AskToQuit(uint pid)
        {
            const uint QUERYENDSESSION = 0x11, ENDSESSION = 0x16, ABORT_IF_HUNG = 2;
            IntPtr closeApp = (IntPtr)1; // ENDSESSION_CLOSEAPP: this app only, Windows itself is not shutting down
            var windows = new List<IntPtr>();
            EnumWindows((h, l) =>
            {
                uint owner;
                GetWindowThreadProcessId(h, out owner);
                var cls = new StringBuilder(64);
                if (owner == pid && GetClassName(h, cls, 64) > 0 && cls.ToString().StartsWith("Chrome_WidgetWin")) windows.Add(h);
                return true;
            }, IntPtr.Zero);
            foreach (IntPtr h in windows)
            {
                IntPtr ok;
                if (SendMessageTimeout(h, QUERYENDSESSION, IntPtr.Zero, closeApp, ABORT_IF_HUNG, 3000, out ok) == IntPtr.Zero) continue;
                SendMessageTimeout(h, ENDSESSION, ok == IntPtr.Zero ? IntPtr.Zero : (IntPtr)1, closeApp, ABORT_IF_HUNG, 3000, out ok);
            }
        }
    }
}
