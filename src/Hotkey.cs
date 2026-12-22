// The global shortcut: what it is, what happens while it is held, and recording a new one. No windows in here.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ClaudeSwitcher
{
    // The Windows key plus any of Ctrl, Alt and Shift, plus one key.
    public class Hotkey
    {
        public const int Alt = 1, Ctrl = 2, Shift = 4;
        const int Win = 8, NoRepeat = 0x4000;
        public readonly int Mods;
        public readonly Keys Key;

        public Hotkey(int mods, Keys key) { Mods = mods & 7; Key = key; }

        public static int ModOf(Keys k)
        {
            switch (k)
            {
                case Keys.LWin: case Keys.RWin: return Win;
                case Keys.ControlKey: case Keys.LControlKey: case Keys.RControlKey: return Ctrl;
                case Keys.Menu: case Keys.LMenu: case Keys.RMenu: return Alt;
                case Keys.ShiftKey: case Keys.LShiftKey: case Keys.RShiftKey: return Shift;
                default: return 0;
            }
        }

        // Why this cannot be the shortcut, or null if it can.
        public static string Problem(int mods, Keys key)
        {
            if ((mods & Win) == 0) return "Hold the Windows key as well.";
            if (HoldSwitcher.StepOf(key) != 0 || key == Keys.Enter || key == Keys.Escape)
                return "That key is used to move or choose in the switcher.";
            if ((mods & 7) == 0 && key == Keys.L) return "Windows uses that to lock your PC.";
            return null;
        }

        public bool Register(IntPtr window, int id)
        {
            return RegisterHotKey(window, id, Mods | Win | NoRepeat, (int)Key);
        }

        public static void Unregister(IntPtr window, int id) { UnregisterHotKey(window, id); }

        public bool ModifiersHeld()
        {
            return (Down(Keys.LWin) || Down(Keys.RWin)) &&
                ((Mods & Ctrl) == 0 || Down(Keys.ControlKey)) &&
                ((Mods & Alt) == 0 || Down(Keys.Menu)) &&
                ((Mods & Shift) == 0 || Down(Keys.ShiftKey));
        }

        public static bool Down(Keys k) { return (GetAsyncKeyState((int)k) & 0x8000) != 0; }

        public override string ToString()
        {
            // What the key types on this keyboard, such as ; or `, else its name, such as F9.
            int typed = Key >= Keys.NumPad0 && Key <= Keys.Divide ? 0 : MapVirtualKey((int)Key, 2) & 0x7FFF;
            string name = typed > 32 ? ((char)typed).ToString() : new KeysConverter().ConvertToInvariantString(Key);
            return "Win + " + ((Mods & Ctrl) != 0 ? "Ctrl + " : "") + ((Mods & Alt) != 0 ? "Alt + " : "") +
                ((Mods & Shift) != 0 ? "Shift + " : "") + name;
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MapVirtualKey(int code, int type);
    }

    // Sees keys before Windows and other apps do, and can keep them. Installed only while the switcher is
    // showing or a shortcut is being recorded, never in the background.
    public class KeyCatcher : IDisposable
    {
        // key, is it going down, returns true to keep the key from everyone else
        readonly Func<Keys, bool, bool> onKey;
        readonly HookProc proc; // kept in a field so it is not garbage collected
        readonly HashSet<Keys> kept = new HashSet<Keys>(), downBefore = new HashSet<Keys>();
        IntPtr hook;
        bool stopping;

        public KeyCatcher(Func<Keys, bool, bool> onKey) { this.onKey = onKey; proc = Handle; }

        public void Start()
        {
            stopping = false;
            if (hook != IntPtr.Zero) return;
            kept.Clear();
            downBefore.Clear();
            for (int k = 8; k < 255; k++) if (Hotkey.Down((Keys)k)) downBefore.Add((Keys)k);
            hook = SetWindowsHookEx(13 /* low-level keyboard */, proc, Native.GetModuleHandle(null), 0);
        }

        // Keys already kept stay kept until let go, so a held Enter does not spill into the app behind.
        public void Stop()
        {
            stopping = true;
            if (kept.Count == 0) Dispose();
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        // Public for tests.
        public bool Process(Keys key, bool down)
        {
            if ((int)key == Mask) return false;
            bool keep = stopping ? down && kept.Contains(key) : onKey(key, down);
            if (down)
            {
                if (keep && !downBefore.Contains(key)) kept.Add(key);
                return keep;
            }
            // Windows must see a key go up exactly when it saw it go down.
            downBefore.Remove(key);
            bool wasKept = kept.Remove(key);
            if (stopping && kept.Count == 0) Dispose();
            return wasKept;
        }

        IntPtr Handle(int code, IntPtr msg, IntPtr data)
        {
            if (code >= 0)
            {
                int m = (int)msg;
                if (Process((Keys)Marshal.ReadInt32(data), m == 0x100 || m == 0x104)) return (IntPtr)1;
            }
            return CallNextHookEx(hook, code, msg, data);
        }

        const int Mask = 0xE8; // a key code with no meaning

        // Without another key in between, letting go of Windows opens the Start menu.
        public static void HideWinKeyPress()
        {
            keybd_event(Mask, 0, 0, IntPtr.Zero);
            keybd_event(Mask, 0, 2, IntPtr.Zero);
        }

        delegate IntPtr HookProc(int code, IntPtr msg, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int id, HookProc f, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr msg, IntPtr data);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
    }

    // What the keys do while the shortcut is held. The window that shows it listens to Changed and Closed.
    public class HoldSwitcher : IDisposable
    {
        readonly KeyCatcher keys;
        readonly Timer watch = new Timer();
        Hotkey hotkey;
        bool hotkeyDown;
        public bool SwitchOnRelease; // letting go chooses, instead of only closing
        public bool IsOpen { get; private set; }
        public int Count { get; private set; }
        public int Selected { get; private set; }
        public event Action Changed, Closed;
        public event Action<int> Chosen;

        public HoldSwitcher()
        {
            keys = new KeyCatcher(OnKey);
            watch.Interval = 30;
            watch.Tick += (s, e) => { if (!hotkey.ModifiersHeld()) Release(); };
        }

        public static int StepOf(Keys k)
        {
            switch (k)
            {
                case Keys.Oemcomma: case Keys.Up: case Keys.Left: return -1;
                case Keys.OemPeriod: case Keys.Down: case Keys.Right: return 1;
                default: return 0;
            }
        }

        // Starts on the account after the current one, so with two accounts it is just shortcut, Enter.
        public void Open(Hotkey hotkey, int count, int current)
        {
            this.hotkey = hotkey;
            Count = count;
            Selected = (Math.Max(0, current) + 1) % count;
            hotkeyDown = true;
            IsOpen = true;
            KeyCatcher.HideWinKeyPress();
            keys.Start();
            watch.Start();
        }

        public void Dismiss()
        {
            if (!IsOpen) return;
            IsOpen = false;
            watch.Stop();
            keys.Stop();
            if (Closed != null) Closed();
        }

        // The shortcut was let go. Public for tests.
        public void Release()
        {
            if (SwitchOnRelease) Choose(Selected);
            else Dismiss();
        }

        public void Choose(int index)
        {
            if (!IsOpen) return;
            Dismiss();
            if (Chosen != null) Chosen(index);
        }

        void Step(int by)
        {
            Selected = (Selected + by + Count) % Count;
            if (Changed != null) Changed();
        }

        // Public for tests.
        public bool OnKey(Keys key, bool down)
        {
            if (Hotkey.ModOf(key) != 0) return false;
            if (key == hotkey.Key)
            {
                if (down && !hotkeyDown) Step(1); // tapping the key again moves on; holding it does not
                hotkeyDown = down;
            }
            else if (down)
            {
                if (key == Keys.Enter) Choose(Selected);
                else if (key == Keys.Escape) Dismiss();
                else if (StepOf(key) != 0) Step(StepOf(key));
            }
            return true;
        }

        public void Dispose() { watch.Dispose(); keys.Dispose(); }
    }

    // Listens for a new shortcut. Ends with Done: the shortcut, or null if cancelled.
    public class HotkeyRecorder : IDisposable
    {
        readonly KeyCatcher keys;
        int mods;
        public bool Active { get; private set; }
        public event Action<Hotkey> Done;
        public event Action<string> Problem;

        public HotkeyRecorder() { keys = new KeyCatcher(OnKey); }

        public void Start() { mods = 0; Active = true; keys.Start(); }

        public void Cancel() { End(null); }

        void End(Hotkey result)
        {
            if (!Active) return;
            Active = false;
            keys.Stop();
            if (Done != null) Done(result);
        }

        // Public for tests.
        public bool OnKey(Keys key, bool down)
        {
            int mod = Hotkey.ModOf(key);
            if (mod != 0) mods = down ? mods | mod : mods & ~mod;
            else if (down && key == Keys.Escape) End(null);
            else if (down)
            {
                string problem = Hotkey.Problem(mods, key);
                if (problem == null) End(new Hotkey(mods, key));
                else if (Problem != null) Problem(problem);
            }
            return true;
        }

        public void Dispose() { keys.Dispose(); }
    }
}
