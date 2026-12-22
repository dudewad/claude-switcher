// The windows and tray icon. Layouts are in ui\*.xaml, embedded in the exe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ClaudeSwitcher
{
    public static class Ui
    {
        public const int DefaultSeeThrough = 50;
        public static int SeeThrough = DefaultSeeThrough;

        public static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        public static T Load<T>(string name)
        {
            using (var s = Resource(name)) return (T)XamlReader.Load(s);
        }

        public static Application CreateApp()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = Load<ResourceDictionary>("Theme.xaml");
            return app;
        }

        // Dark, see-through and blurred. 0 is solid.
        public static void Glass(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            w.Background = SeeThrough == 0 ? new SolidColorBrush(Color.FromRgb(0x18, 0x17, 0x16)) : Brushes.Transparent;
            HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
            var all = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(h, ref all);
            int round = 2, dark = 1;
            DwmSetWindowAttribute(h, 33, ref round, 4);
            DwmSetWindowAttribute(h, 20, ref dark, 4);

            uint alpha = (uint)(255 * (100 - Math.Max(0, Math.Min(90, SeeThrough))) / 100);
            var policy = new AccentPolicy { State = 4 /* blur behind with a tint */, Color = alpha << 24 | 0x161718 };
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(policy));
            try
            {
                Marshal.StructureToPtr(policy, p, false);
                var data = new CompositionData { Attribute = 19, Data = p, Size = Marshal.SizeOf(policy) };
                SetWindowCompositionAttribute(h, ref data);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // For windows that show over other apps without taking focus from them.
        public static void NeverActivate(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80); // no activate, tool window
            HwndSource.FromHwnd(h).AddHook((IntPtr x, int msg, IntPtr a, IntPtr b, ref bool handled) =>
            {
                if (msg != 0x21) return IntPtr.Zero;
                handled = true; // clicked: do not activate
                return (IntPtr)3;
            });
        }

        // Shows it on the screen with the mouse. across and down: 0 is left or top, 0.5 the middle, 1 right or bottom.
        public static void ShowAt(Window w, double across, double down, double margin)
        {
            var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            var toUnits = HwndSource.FromHwnd(new WindowInteropHelper(w).Handle).CompositionTarget.TransformFromDevice;
            var corner = toUnits.Transform(new Point(area.Left, area.Top));
            var size = toUnits.Transform(new Point(area.Width, area.Height));
            // Its size is only known once shown, so show it out of sight and then move it into place.
            w.MaxHeight = size.Y - 2 * margin;
            w.Left = w.Top = -32000;
            w.Show();
            w.UpdateLayout();
            w.Left = corner.X + margin + across * (size.X - 2 * margin - w.ActualWidth);
            w.Top = corner.Y + margin + down * (size.Y - 2 * margin - w.ActualHeight);
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

        public static bool WindowsAllowsGlass()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k == null || !0.Equals(k.GetValue("EnableTransparency"));
        }

        static readonly string[] Tints = { "#B95A38", "#4676AE", "#5F8240", "#8A63B0", "#A8557A", "#2F8580", "#94702A", "#6B7280" };

        public static Brush Tint(int? i)
        {
            return (Brush)new BrushConverter().ConvertFromString(Tints[(i ?? 0) % Tints.Length]);
        }

        [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left, Right, Top, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int State, Flags; public uint Color; public int Animation; }
        [StructLayout(LayoutKind.Sequential)] struct CompositionData { public int Attribute; public IntPtr Data; public int Size; }
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref CompositionData data);
    }

    // One account as shown in a list.
    public class Row
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Note { get; set; }
        public Brush Tint { get; set; }
        public bool Current { get; set; }
        public string Tick { get { return Current ? "\uE73E" : ""; } }
        public string Initial
        {
            get { return string.IsNullOrEmpty(Name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(Name).ToUpper(); }
        }
        public override string ToString() { return Name; } // for screen readers
    }

    public static class Dialog
    {
        // Returns null if cancelled, else what was typed ("" when there is nothing to type).
        public static string Ask(Window owner, string heading, string body, string yes, string no, string input = null)
        {
            var w = Ui.Load<Window>("Dialog.xaml");
            var box = (TextBox)w.FindName("Input");
            var ok = (Button)w.FindName("Yes");
            var cancel = (Button)w.FindName("No");
            w.Title = heading;
            ((TextBlock)w.FindName("Heading")).Text = heading;
            ((TextBlock)w.FindName("Body")).Text = body;
            ok.Content = yes;
            if (no == null) { cancel.Visibility = Visibility.Collapsed; ok.IsCancel = true; }
            else cancel.Content = no;
            if (input != null)
            {
                box.Visibility = Visibility.Visible;
                box.Text = input;
                box.SelectAll();
                box.TextChanged += (s, e) => ok.IsEnabled = box.Text.Trim() != "";
                ok.IsEnabled = input.Trim() != "";
                w.Loaded += (s, e) => box.Focus();
            }
            ok.Click += (s, e) => w.DialogResult = true;
            ((UIElement)w.FindName("Root")).MouseLeftButtonDown += (s, e) => w.DragMove();
            if (owner != null && owner.IsVisible) w.Owner = owner;
            else { w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.Topmost = true; w.ShowInTaskbar = true; }
            Ui.Glass(w);
            return w.ShowDialog() == true ? box.Text.Trim() : null;
        }
    }

    // Shows while the shortcut is held. Never takes focus, so letting go leaves you where you were.
    public class OverlayWindow
    {
        public readonly Window Window;
        public readonly HoldSwitcher Keys = new HoldSwitcher();
        readonly ListBox list;
        List<Row> rows;

        public OverlayWindow(Action<string> choose)
        {
            Window = Ui.Load<Window>("Overlay.xaml");
            list = (ListBox)Window.FindName("List");
            Ui.NeverActivate(Window);
            Keys.Changed += Show;
            Keys.Closed += () => Window.Hide();
            // Later, because this can be inside the keyboard hook, which has to be quick.
            Keys.Chosen += i => { string id = rows[i].Id; Window.Dispatcher.BeginInvoke((Action)(() => choose(id))); };
            list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) as ListBoxItem;
                if (item != null) Keys.Choose(list.ItemContainerGenerator.IndexFromContainer(item));
            };
        }

        void Show()
        {
            list.SelectedIndex = Keys.Selected;
            list.ScrollIntoView(list.SelectedItem);
        }

        public void Open(Hotkey hotkey, List<Row> rows)
        {
            if (Keys.IsOpen || rows.Count == 0) return;
            this.rows = rows;
            list.ItemsSource = rows;
            ((TextBlock)Window.FindName("ActKey")).Text = Keys.SwitchOnRelease ? "Let go" : "Enter";
            ((UIElement)Window.FindName("Cancel")).Visibility = Keys.SwitchOnRelease ? Visibility.Visible : Visibility.Collapsed;
            Ui.Glass(Window);
            Keys.Open(hotkey, rows.Count, rows.FindIndex(r => r.Current));
            Ui.ShowAt(Window, 0.5, 0.5, 40);
            Show();
        }

        public void Close() { Keys.Dispose(); Window.Close(); }
    }

    // "Switched to Claude profile Work", for a few seconds. Click it to dismiss it.
    public class Toast
    {
        public const int DefaultSpot = 8; // bottom right
        public const double DefaultSeconds = 3, MinSeconds = 1, MaxSeconds = 60;
        public readonly Window Window;
        readonly DispatcherTimer timer = new DispatcherTimer();

        public Toast()
        {
            Window = Ui.Load<Window>("Toast.xaml");
            Ui.NeverActivate(Window);
            timer.Tick += (s, e) => Hide();
            Window.MouseLeftButtonUp += (s, e) => Hide();
        }

        public void Show(Row row, int spot, double seconds)
        {
            Hide(); // so it slides in again
            ((Border)Window.FindName("Mark")).Background = row.Tint;
            ((TextBlock)Window.FindName("Initial")).Text = row.Initial;
            ((TextBlock)Window.FindName("Who")).Text = row.Name;
            Ui.Glass(Window);
            Ui.ShowAt(Window, spot % 3 / 2.0, spot / 3 / 2.0, 20);
            if (SystemParameters.ClientAreaAnimation)
            {
                double rest = Window.Top;
                var slide = new DoubleAnimation(rest + (spot < 3 ? -24 : 24), rest, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
                };
                Window.BeginAnimation(Window.TopProperty, slide);
            }
            timer.Interval = TimeSpan.FromSeconds(seconds);
            timer.Start();
        }

        void Hide()
        {
            timer.Stop();
            Window.BeginAnimation(Window.TopProperty, null);
            Window.Hide();
        }

        public void Close() { timer.Stop(); Window.Close(); }
    }

    public class MainWindow
    {
        const int HotkeyId = 1;
        public readonly Window Window;
        public readonly OverlayWindow Overlay;
        public readonly Toast Toast = new Toast();
        readonly Switcher switcher;
        readonly string startupName;
        readonly IntPtr handle;
        readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        readonly DispatcherTimer timer = new DispatcherTimer(), save = new DispatcherTimer();
        readonly HotkeyRecorder recorder = new HotkeyRecorder();
        readonly ListBox list;
        readonly Button open, add, rename, remove, hotkeyKeys;
        readonly TextBlock status, hotkeyNote;
        Hotkey hotkey;
        bool quitting, busy, toldAboutTray;
        string lastState;
        public event Action HasQuit;

        string HotkeyHelp
        {
            get
            {
                return "Hold it to show your accounts and press , or . to move. " + (Overlay.Keys.SwitchOnRelease
                    ? "Let go to switch to the selected one, or press Esc to cancel."
                    : "Press Enter to switch, or let go to close it without switching.");
            }
        }

        T Part<T>(string name) { return (T)Window.FindName(name); }

        public MainWindow(Switcher switcher, string startupName)
        {
            this.switcher = switcher;
            this.startupName = startupName;
            var data = switcher.Store.Data;
            Ui.SeeThrough = data.SeeThrough ?? Ui.DefaultSeeThrough;
            Window = Ui.Load<Window>("Main.xaml");
            list = Part<ListBox>("List");
            open = Part<Button>("Open");
            add = Part<Button>("Add");
            rename = Part<Button>("Rename");
            remove = Part<Button>("Remove");
            status = Part<TextBlock>("Status");
            hotkeyKeys = Part<Button>("HotkeyKeys");
            hotkeyNote = Part<TextBlock>("HotkeyNote");
            handle = new WindowInteropHelper(Window).EnsureHandle();
            HwndSource.FromHwnd(handle).AddHook(OnMessage);
            Ui.Glass(Window);

            using (var s = Ui.Resource("app.ico")) Window.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            using (var s = Ui.Resource("app.ico")) tray.Icon = new System.Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);

            Part<UIElement>("Bar").MouseLeftButtonDown += (s, e) => Window.DragMove();
            Part<Button>("CloseIt").Click += (s, e) => Window.Close();
            Part<Button>("Shrink").Click += (s, e) => Window.WindowState = WindowState.Minimized;
            var accountsTab = Part<RadioButton>("AccountsTab");
            RoutedEventHandler tab = (s, e) =>
            {
                bool on = accountsTab.IsChecked == true;
                Part<UIElement>("Accounts").Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                Part<UIElement>("Settings").Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                Part<UIElement>("GlassNote").Visibility = Ui.WindowsAllowsGlass() ? Visibility.Collapsed : Visibility.Visible;
            };
            accountsTab.Checked += tab;
            accountsTab.Unchecked += tab;

            open.Click += (s, e) => SwitchSelected();
            add.Click += (s, e) => AddAccount();
            rename.Click += (s, e) => RenameSelected();
            remove.Click += (s, e) => RemoveSelected();
            list.SelectionChanged += (s, e) => UpdateButtons();
            list.KeyDown += (s, e) => { if (e.Key == Key.Enter) SwitchSelected(); };
            list.MouseDoubleClick += (s, e) =>
            {
                if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) != null) SwitchSelected();
            };
            Window.Closing += OnClosing;

            Overlay = new OverlayWindow(StartSwitch);
            Overlay.Keys.SwitchOnRelease = data.SwitchOnRelease ?? false;
            BuildSettings(data);

            tray.Visible = true;
            tray.ContextMenuStrip = new Forms.ContextMenuStrip { Renderer = new Forms.ToolStripProfessionalRenderer(new DarkMenu()), ForeColor = System.Drawing.Color.WhiteSmoke };
            tray.ContextMenuStrip.Opening += (s, e) => { BuildTrayMenu(); e.Cancel = false; };
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowMe(); };
            BuildTrayMenu();

            Reload(data.CurrentId);
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.Tick += (s, e) =>
            {
                if (busy) return;
                try { switcher.Reconcile(); } catch (Exception x) { Trace.WriteLine(x); }
                Reload(null);
            };
            timer.Start();
        }

        void BuildSettings(Settings data)
        {
            hotkey = data.HotkeyKey == null ? new Hotkey(Hotkey.Shift, Forms.Keys.X)
                : data.HotkeyKey == 0 ? null : new Hotkey(data.HotkeyMods ?? 0, (Forms.Keys)data.HotkeyKey);
            hotkeyNote.Text = hotkey != null && !hotkey.Register(handle, HotkeyId) ? Taken(hotkey) : HotkeyHelp;
            ShowHotkey();
            recorder.Problem += text => hotkeyNote.Text = text;
            recorder.Done += made => Window.Dispatcher.BeginInvoke((Action)(() =>
            {
                hotkeyNote.Text = HotkeyHelp;
                if (made != null) SetHotkey(made); else ShowHotkey();
            }));
            hotkeyKeys.Click += (s, e) =>
            {
                if (recorder.Active) { recorder.Cancel(); return; }
                recorder.Start();
                hotkeyKeys.Content = "Press the new shortcut";
                hotkeyNote.Text = "Hold the Windows key, add Ctrl, Alt or Shift if you like, then press a key. Esc cancels.";
            };
            hotkeyKeys.LostKeyboardFocus += (s, e) => recorder.Cancel();
            Window.Deactivated += (s, e) => recorder.Cancel();
            Part<Button>("HotkeyOff").Click += (s, e) => { recorder.Cancel(); SetHotkey(null); };

            var level = Part<Slider>("GlassLevel");
            var value = Part<TextBlock>("GlassValue");
            level.Value = Ui.SeeThrough;
            value.Text = Ui.SeeThrough + "%";
            save.Interval = TimeSpan.FromMilliseconds(400);
            save.Tick += (s, e) => { save.Stop(); switcher.Store.Save(); };
            level.ValueChanged += (s, e) =>
            {
                int now = (int)Math.Round(level.Value);
                if (now == Ui.SeeThrough) return;
                Ui.SeeThrough = now;
                value.Text = now + "%";
                Ui.Glass(Window);
                data.SeeThrough = now;
                save.Stop(); // written once the slider rests
                save.Start();
            };

            var release = Part<CheckBox>("OnRelease");
            release.IsChecked = Overlay.Keys.SwitchOnRelease;
            release.Click += (s, e) =>
            {
                recorder.Cancel();
                Overlay.Keys.SwitchOnRelease = release.IsChecked == true;
                data.SwitchOnRelease = release.IsChecked;
                switcher.Store.Save();
                hotkeyNote.Text = HotkeyHelp;
            };
            var toast = Part<CheckBox>("ShowToast");
            var place = Part<UIElement>("ToastPlace");
            toast.IsChecked = data.ShowToast ?? true;
            place.IsEnabled = toast.IsChecked == true;
            place.Opacity = place.IsEnabled ? 1 : 0.45;
            toast.Click += (s, e) =>
            {
                data.ShowToast = toast.IsChecked;
                place.IsEnabled = toast.IsChecked == true;
                place.Opacity = place.IsEnabled ? 1 : 0.45;
                switcher.Store.Save();
            };
            BuildToastSeconds();
            ShowToastSpot();
            // Top and Bottom rule each other out, as do Left and Right. Center covers a direction with neither.
            PickSpot("ToastTop", on => on ? ToastSpot % 3 : 3 + ToastSpot % 3);
            PickSpot("ToastBottom", on => on ? 6 + ToastSpot % 3 : 3 + ToastSpot % 3);
            PickSpot("ToastLeft", on => ToastSpot / 3 * 3 + (on ? 0 : 1));
            PickSpot("ToastRight", on => ToastSpot / 3 * 3 + (on ? 2 : 1));
            PickSpot("ToastCenter", on => on ? ToastSpot / 3 * 3 + 1 : ToastSpot); // from a corner, to the middle of that edge
            var keep = Part<CheckBox>("KeepInTray");
            keep.IsChecked = data.KeepInTray ?? true;
            keep.Click += (s, e) => { data.KeepInTray = keep.IsChecked; switcher.Store.Save(); };
            var start = Part<CheckBox>("AtStart");
            start.IsChecked = Startup.IsOn(startupName);
            start.Click += (s, e) =>
            {
                try { Startup.Set(startupName, start.IsChecked == true); }
                catch (Exception x) { Dialog.Ask(Window, "Windows did not accept the change", x.Message, "OK", null); }
            };
        }

        int ToastSpot
        {
            get { return Math.Max(0, Math.Min(8, switcher.Store.Data.ToastSpot ?? Toast.DefaultSpot)); }
        }

        double ToastSeconds
        {
            get { return Math.Max(Toast.MinSeconds, Math.Min(Toast.MaxSeconds, switcher.Store.Data.ToastSeconds ?? Toast.DefaultSeconds)); }
        }

        void ShowToast() { Toast.Show(MakeRow(switcher.Current), ToastSpot, ToastSeconds); }

        void BuildToastSeconds()
        {
            var box = Part<TextBox>("ToastSeconds");
            var note = Part<TextBlock>("ToastSecondsNote");
            box.Text = ToastSeconds.ToString();
            box.TextChanged += (s, e) =>
            {
                double typed;
                bool ok = double.TryParse(box.Text, out typed) && typed >= Toast.MinSeconds && typed <= Toast.MaxSeconds;
                note.Text = ok ? "seconds" : "Use 1 to 60 seconds";
                if (!ok || typed == ToastSeconds) return;
                switcher.Store.Data.ToastSeconds = typed;
                save.Stop();
                save.Start();
            };
            box.LostKeyboardFocus += (s, e) => box.Text = ToastSeconds.ToString(); // back to the last good number
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { box.Text = ToastSeconds.ToString(); ShowToast(); } };
        }

        void PickSpot(string name, Func<bool, int> spot)
        {
            var box = Part<CheckBox>(name);
            box.Click += (s, e) =>
            {
                switcher.Store.Data.ToastSpot = spot(box.IsChecked == true);
                switcher.Store.Save();
                ShowToastSpot();
                ShowToast();
            };
        }

        void ShowToastSpot()
        {
            int down = ToastSpot / 3, across = ToastSpot % 3;
            Part<CheckBox>("ToastTop").IsChecked = down == 0;
            Part<CheckBox>("ToastBottom").IsChecked = down == 2;
            Part<CheckBox>("ToastLeft").IsChecked = across == 0;
            Part<CheckBox>("ToastRight").IsChecked = across == 2;
            Part<CheckBox>("ToastCenter").IsChecked = down == 1 || across == 1;
            Part<TextBlock>("ToastWhere").Text = "Shows at the " + new[] { "top left", "top center", "top right", "middle left", "center",
                "middle right", "bottom left", "bottom center", "bottom right" }[ToastSpot] + " of your screen.";
        }

        static string Taken(Hotkey h) { return h + " is in use by Windows or another app. Choose a different one."; }

        void ShowHotkey()
        {
            if (hotkey == null) { hotkeyKeys.Content = "Off, click to set"; return; }
            var keys = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (string k in hotkey.ToString().Split(new[] { " + " }, StringSplitOptions.None))
                keys.Children.Add(new Border { Style = (Style)Application.Current.Resources["Key"], Child = new TextBlock { Text = k } });
            hotkeyKeys.Content = keys;
        }

        public void SetHotkey(Hotkey wanted)
        {
            Hotkey.Unregister(handle, HotkeyId);
            if (wanted != null && !wanted.Register(handle, HotkeyId))
            {
                hotkeyNote.Text = Taken(wanted);
                if (hotkey != null) hotkey.Register(handle, HotkeyId);
                ShowHotkey();
                return;
            }
            hotkey = wanted;
            hotkeyNote.Text = HotkeyHelp;
            ShowHotkey();
            switcher.Store.Data.HotkeyMods = wanted == null ? 0 : wanted.Mods;
            switcher.Store.Data.HotkeyKey = wanted == null ? 0 : (int)wanted.Key;
            switcher.Store.Save();
        }

        IntPtr OnMessage(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            // Not while switching or while a question is open, which disables this window.
            if (msg == 0x312 && (int)w == HotkeyId && hotkey != null && !busy && IsWindowEnabled(handle))
                Overlay.Open(hotkey, switcher.Store.Data.Profiles.Select(MakeRow).ToList());
            return IntPtr.Zero;
        }

        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);

        Row MakeRow(Profile p)
        {
            bool current = p.Id == switcher.Store.Data.CurrentId;
            return new Row
            {
                Id = p.Id, Name = p.Name, Current = current, Tint = Ui.Tint(p.Tint),
                Note = switcher.IsRunning(p.Id) ? "Open now" : current ? "In use, Claude is closed" : "Not open"
            };
        }

        Profile Selected
        {
            get { var row = list.SelectedItem as Row; return row == null ? null : switcher.Store.Find(row.Id); }
        }

        void Reload(string select)
        {
            var store = switcher.Store;
            var rows = store.Data.Profiles.Select(MakeRow).ToList();
            string state = string.Join("|", rows.Select(r => r.Id + ":" + r.Name + ":" + r.Note + ":" + r.Current));
            if (state != lastState || select != null)
            {
                lastState = state;
                string keep = select ?? (Selected == null ? store.Data.CurrentId : Selected.Id);
                bool focused = list.IsKeyboardFocusWithin;
                list.ItemsSource = rows;
                list.SelectedItem = rows.FirstOrDefault(r => r.Id == keep) ?? rows.First(r => r.Current);
                if (focused)
                {
                    list.UpdateLayout();
                    var item = list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as UIElement;
                    if (item != null) item.Focus();
                }
                string tip = "Claude Switcher: " + switcher.Current.Name;
                tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            }
            UpdateButtons();
        }

        void UpdateButtons()
        {
            var p = Selected;
            open.IsEnabled = !busy && p != null;
            open.Content = p != null && p.Id == switcher.Store.Data.CurrentId ? "Open" : "Switch";
            add.IsEnabled = !busy;
            rename.IsEnabled = !busy && p != null;
            remove.IsEnabled = !busy && p != null && p.Id != Store.MainId;
            if (!busy) status.Text = switcher.Store.Data.CurrentId == Store.MainId ? ""
                : "Keep Claude Switcher running while you use this account, so browser sign-ins and links reach it.";
        }

        void SwitchSelected()
        {
            if (Selected != null) StartSwitch(Selected.Id);
        }

        // Public for tests.
        public async void StartSwitch(string id)
        {
            if (busy) return;
            busy = true;
            UpdateButtons();
            try
            {
                status.Text = "Switching to " + switcher.Store.Find(id).Name + "\u2026";
                bool other = id != switcher.Store.Data.CurrentId;
                string problem = await switcher.SwitchTo(id);
                if (problem != null) Dialog.Ask(Window, "Switching did not finish", problem, "OK", null);
                else if (other && (switcher.Store.Data.ShowToast ?? true)) ShowToast();
            }
            finally
            {
                busy = false;
                Reload(id);
            }
        }

        void AddAccount()
        {
            string name = Dialog.Ask(Window, "Add account", "Name it, for example Work or Personal.", "Add", "Cancel", "");
            if (name == null) return;
            var p = switcher.Store.Add(name);
            Reload(p.Id);
            if (Dialog.Ask(Window, "Open it and sign in?",
                "Claude will reopen signed out. Sign in there with this account; you only do this once.\n\n" +
                "If you sign in through your browser, make sure it uses the right account.", "Open Claude", "Later") != null) StartSwitch(p.Id);
        }

        void RenameSelected()
        {
            var p = Selected;
            if (p == null) return;
            string name = Dialog.Ask(Window, "Rename account", "", "Rename", "Cancel", p.Name);
            if (name == null) return;
            p.Name = name;
            switcher.Store.Save();
            Reload(p.Id);
        }

        void RemoveSelected()
        {
            var p = Selected;
            if (p == null || p.Id == Store.MainId) return;
            if (switcher.IsRunning(p.Id))
            {
                Dialog.Ask(Window, "\"" + p.Name + "\" is open", "Switch to another account first.", "OK", null);
                return;
            }
            if (Dialog.Ask(Window, "Remove \"" + p.Name + "\" from this computer?",
                "Its sign-in and anything Claude keeps only on this computer, such as Code session history, go to the Recycle Bin. " +
                "The Claude account itself is not affected.", "Remove", "Cancel") == null) return;
            string dir = switcher.Store.DirOf(p.Id);
            try
            {
                if (Directory.Exists(dir))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                Dialog.Ask(Window, "The folder could not be removed", e.Message, "OK", null);
                return;
            }
            switcher.Store.Data.Profiles.Remove(p);
            if (switcher.Store.Data.CurrentId == p.Id) switcher.Store.Data.CurrentId = Store.MainId;
            switcher.Store.Save();
            switcher.Reconcile();
            Reload(switcher.Store.Data.CurrentId);
        }

        void BuildTrayMenu()
        {
            var items = tray.ContextMenuStrip.Items;
            items.Clear();
            foreach (var p in switcher.Store.Data.Profiles)
            {
                string id = p.Id;
                bool current = id == switcher.Store.Data.CurrentId;
                items.Add(new Forms.ToolStripMenuItem(p.Name.Replace("&", "&&") + (current ? "  (in use)" : ""), null, (s, e) => StartSwitch(id)) { Enabled = !busy });
            }
            items.Add(new Forms.ToolStripSeparator());
            items.Add("Show Claude Switcher", null, (s, e) => ShowMe());
            items.Add("Quit Claude Switcher", null, (s, e) => Quit());
            foreach (Forms.ToolStripItem i in items) i.ForeColor = System.Drawing.Color.WhiteSmoke;
        }

        public void ShowMe()
        {
            Window.Show();
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            Window.Activate();
        }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            Window.Close();
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // On an added account the switcher has to stay to pass links on, whatever the setting.
            if (!quitting && (busy || (switcher.Store.Data.KeepInTray ?? true) || switcher.Store.Data.CurrentId != Store.MainId))
            {
                e.Cancel = true;
                Window.Hide();
                if (!toldAboutTray) tray.ShowBalloonTip(5000, "Still running", "Claude Switcher is in the system tray. Right-click its icon to quit.", Forms.ToolTipIcon.Info);
                toldAboutTray = true;
                return;
            }
            quitting = true;
            timer.Stop();
            if (save.IsEnabled) { save.Stop(); switcher.Store.Save(); }
            recorder.Dispose();
            Hotkey.Unregister(handle, HotkeyId);
            tray.Dispose();
            Overlay.Close();
            Toast.Close();
            switcher.Dispose();
            if (HasQuit != null) HasQuit();
        }

        class DarkMenu : Forms.ProfessionalColorTable
        {
            static readonly System.Drawing.Color Back = System.Drawing.Color.FromArgb(36, 35, 33), Lit = System.Drawing.Color.FromArgb(66, 64, 60);
            public override System.Drawing.Color ToolStripDropDownBackground { get { return Back; } }
            public override System.Drawing.Color ImageMarginGradientBegin { get { return Back; } }
            public override System.Drawing.Color ImageMarginGradientMiddle { get { return Back; } }
            public override System.Drawing.Color ImageMarginGradientEnd { get { return Back; } }
            public override System.Drawing.Color MenuItemSelected { get { return Lit; } }
            public override System.Drawing.Color MenuItemBorder { get { return Lit; } }
            public override System.Drawing.Color MenuBorder { get { return Lit; } }
            public override System.Drawing.Color SeparatorDark { get { return Lit; } }
            public override System.Drawing.Color SeparatorLight { get { return Back; } }
        }
    }
}
