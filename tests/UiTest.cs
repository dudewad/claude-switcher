using System;using System.IO;using System.Linq;using System.Threading;using System.Diagnostics;using System.Reflection;using System.Runtime.InteropServices;
using System.Windows;using System.Windows.Controls;using System.Windows.Controls.Primitives;using ClaudeSwitcher;using WF=System.Windows.Forms;using K=System.Windows.Forms.Keys;using D=System.Drawing;
static class UiTest{
 [DllImport("user32.dll")]static extern void keybd_event(byte k,byte s,uint f,IntPtr e);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out R r);struct R{public int l,t,r,b;}
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int hh,uint f);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);[DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int n);[DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint m,IntPtr w,IntPtr l);[DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
 static int Front(){uint p;GetWindowThreadProcessId(GetForegroundWindow(),out p);return(int)p;}
 static int fails;static void Check(string n,bool ok){Console.WriteLine((ok?"PASS ":"FAIL ")+n);if(!ok)fails++;}
 static void Pump(int ms){var w=Stopwatch.StartNew();while(w.ElapsedMilliseconds<ms){WF.Application.DoEvents();Thread.Sleep(5);}}
 static T F<T>(object o,string n){return (T)o.GetType().GetField(n,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(o);}
 static void Click(ButtonBase b){b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
 static WF.Form back;
 // capture only over our own pattern window
 // keep: leave the pattern up for the next shot. Windows can go on showing the old blur when a window appears behind glass that is already open.
 static D.Bitmap Shot(IntPtr h,string file,bool keep=false){
  R r;GetWindowRect(h,out r);back.Bounds=new D.Rectangle(r.l-20,r.t-20,r.r-r.l+40,r.b-r.t+40);back.Show();back.TopMost=true;
  SetWindowPos(h,(IntPtr)(-1),0,0,0,0,0x13);Pump(500);
  var b=new D.Bitmap(back.Width,back.Height);using(var g=D.Graphics.FromImage(b))g.CopyFromScreen(back.Location,D.Point.Empty,b.Size);b.Save(file);if(!keep)back.Hide();return b;}
 [STAThread]static int Main(string[] a){
  if(a[0]=="dummy"){var df=new WF.Form{Text="other app",StartPosition=WF.FormStartPosition.CenterScreen,Width=300,Height=120};df.Shown+=(s,e)=>df.Activate();WF.Application.Run(df);return 0;}
  string home=a[0],o=a[1]+"\\";Directory.CreateDirectory(home);var app=Ui.CreateApp();
  back=new WF.Form{FormBorderStyle=WF.FormBorderStyle.None,ShowInTaskbar=false,StartPosition=WF.FormStartPosition.Manual};
  back.Paint+=(s,e)=>{var c=new[]{D.Brushes.White,D.Brushes.SteelBlue,D.Brushes.SandyBrown,D.Brushes.Black};for(int y=0;y<back.Height;y+=90)for(int x=0;x<back.Width;x+=110)e.Graphics.FillRectangle(c[(x/110+y/90)%4],x,y,110,90);};
  Check("Windows key required, others optional",Hotkey.Problem(6,K.X)!=null&&Hotkey.Problem(8,K.J)==null&&Hotkey.Problem(15,K.X)==null);
  Check("move/choose keys refused",Hotkey.Problem(8,K.Oemcomma)!=null&&Hotkey.Problem(8,K.Enter)!=null);
  Check("names",new Hotkey(6,K.D5).ToString()=="Win + Ctrl + Shift + 5"&&!new Hotkey(0,K.Oem1).ToString().Contains("Oem"));
  var c1=new KeyCatcher((k,d)=>true);Check("kept key: down and up",c1.Process(K.A,true)&&c1.Process(K.A,false)&&!c1.Process(K.B,false));
  c1.Process(K.Enter,true);c1.Stop();Check("held Enter stays kept",c1.Process(K.Enter,true)&&!c1.Process(K.C,true)&&c1.Process(K.Enter,false)&&!c1.Process(K.Enter,true));
  int chosen=-1;var hs=new HoldSwitcher();hs.Chosen+=i=>chosen=i;hs.Open(new Hotkey(4,K.X),3,0);
  Check("starts on next",hs.Selected==1);hs.OnKey(K.OemPeriod,true);hs.OnKey(K.OemPeriod,true);Check(". moves and wraps",hs.Selected==0);
  hs.OnKey(K.Oemcomma,true);Check(", moves back",hs.Selected==2);hs.OnKey(K.X,true);Check("holding does not cycle",hs.Selected==2);
  hs.OnKey(K.X,false);hs.OnKey(K.X,true);Check("tapping does",hs.Selected==0);hs.OnKey(K.Down,true);hs.OnKey(K.Enter,true);Check("Enter chooses",chosen==1&&!hs.IsOpen);hs.Dispose();
  chosen=-1;hs=new HoldSwitcher();hs.Chosen+=i=>chosen=i;hs.Open(new Hotkey(4,K.X),3,0);hs.Release();Check("off: letting go only closes",chosen==-1&&!hs.IsOpen);
  hs.SwitchOnRelease=true;hs.Open(new Hotkey(4,K.X),3,0);hs.OnKey(K.OemPeriod,true);hs.Release();Check("on: letting go switches",chosen==2&&!hs.IsOpen);
  chosen=-1;hs.Open(new Hotkey(4,K.X),3,0);hs.OnKey(K.Oemcomma,true);hs.Release();Check("on: active account is chosen too, to focus it",chosen==0&&!hs.IsOpen);chosen=-1;
  hs.Open(new Hotkey(4,K.X),3,0);hs.OnKey(K.Escape,true);hs.Release();Check("on: Esc cancels",chosen==-1);
  hs.Open(new Hotkey(4,K.X),3,0);hs.OnKey(K.Enter,true);hs.Release();Check("on: Enter still works, once",chosen==1);hs.Dispose();
  Hotkey rec=null;string prob=null;var hr=new HotkeyRecorder();hr.Done+=h=>rec=h;hr.Problem+=p=>prob=p;hr.Start();hr.OnKey(K.LControlKey,true);hr.OnKey(K.J,true);
  Check("recording refuses without Win",prob!=null&&hr.Active);hr.OnKey(K.LWin,true);hr.OnKey(K.J,true);Check("recording works",rec!=null&&rec.Mods==Hotkey.Ctrl&&rec.Key==K.J&&!hr.Active);hr.Dispose();

  // a settings file from the installed version, without the new fields
  File.WriteAllText(home+"\\settings.json","{\"CurrentId\":\"main\",\"MainDir\":null,\"Profiles\":[{\"Id\":\"main\",\"Name\":\"Main account\"},{\"Id\":\"work\",\"Name\":\"Work & Co\"},{\"Id\":\"home\",\"Name\":\"Personal\"}]}");
  var st=new Store(home);Check("old settings load, colours differ",st.Data.Profiles.Select(p=>p.Tint).Distinct().Count()==3);
  st.Data.HotkeyMods=Hotkey.Shift;st.Data.HotkeyKey=(int)K.F20;
  var m=new MainWindow(new Switcher(st,home+"\\test-main"),"ClaudeSwitcherTest");bool quit=false;m.HasQuit+=()=>quit=true;
  Check("see-through starts at 50%",Ui.SeeThrough==50&&((Slider)m.Window.FindName("GlassLevel")).Value==50);
  Check("starts hidden",!m.Window.IsVisible);var fg=GetForegroundWindow();var ov=new System.Windows.Interop.WindowInteropHelper(m.Overlay.Window).Handle;
  try{keybd_event(0x5B,0,0,IntPtr.Zero);keybd_event(0x10,0,0,IntPtr.Zero);keybd_event(0x83,0,0,IntPtr.Zero);Pump(300);
   Check("real shortcut shows switcher",m.Overlay.Window.IsVisible);Check("focus not taken",GetForegroundWindow()==fg);
   if(m.Overlay.Window.IsVisible){int was=m.Overlay.Keys.Selected;keybd_event(0xBE,0,0,IntPtr.Zero);keybd_event(0xBE,0,2,IntPtr.Zero);Pump(100);Check("real . moves",m.Overlay.Keys.Selected==was+1&&F<ListBox>(m.Overlay,"list").SelectedIndex==was+1);Check("every account fits",F<ListBox>(m.Overlay,"list").ActualHeight>=3*56&&m.Overlay.Window.ActualHeight>220);Shot(ov,o+"o50.png");}
  }finally{keybd_event(0x83,0,2,IntPtr.Zero);keybd_event(0x10,0,2,IntPtr.Zero);keybd_event(0x5B,0,2,IntPtr.Zero);}
  Pump(400);Check("letting go hides it, focus unchanged",!m.Overlay.Window.IsVisible&&GetForegroundWindow()==fg);
  Check("no keys stuck",!Hotkey.Down(K.LWin)&&!Hotkey.Down(K.ShiftKey)&&!Hotkey.Down(K.F20)&&!Hotkey.Down(K.OemPeriod));
  var rel=(CheckBox)m.Window.FindName("OnRelease");Check("off by default",rel.IsChecked==false&&!m.Overlay.Keys.SwitchOnRelease);
  rel.IsChecked=true;Click(rel);Check("toggle saved",new Store(home).Data.SwitchOnRelease==true&&m.Overlay.Keys.SwitchOnRelease);
  string went=null;m.Overlay.Keys.Chosen+=i=>went="chose "+i;
  foreach(bool back1 in new[]{true,false}){went=null;   // back to the active account first, then a real switch request (chosen index only checked here)
   typeof(MainWindow).GetField("busy",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(m,false);
   try{keybd_event(0x5B,0,0,IntPtr.Zero);keybd_event(0x10,0,0,IntPtr.Zero);keybd_event(0x83,0,0,IntPtr.Zero);Pump(300);
    if(m.Overlay.Window.IsVisible){if(back1){keybd_event(0xBC,0,0,IntPtr.Zero);keybd_event(0xBC,0,2,IntPtr.Zero);Pump(100);Shot(ov,o+"orel.png");}
     typeof(MainWindow).GetField("busy",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(m,true);} // busy: do not launch Claude from this test
   }finally{keybd_event(0x83,0,2,IntPtr.Zero);keybd_event(0x10,0,2,IntPtr.Zero);keybd_event(0x5B,0,2,IntPtr.Zero);}
   Pump(300);Check(back1?"real release on active account: chosen":"real release on another: switches",went==(back1?"chose 0":"chose 1")&&!m.Overlay.Window.IsVisible);}
  typeof(MainWindow).GetField("busy",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(m,false);
  m.ShowMe();Pump(300);var mh=new System.Windows.Interop.WindowInteropHelper(m.Window).Handle;Check("window shows",m.Window.IsVisible);
  Shot(mh,o+"main50.png",true);((RadioButton)m.Window.FindName("SettingsTab")).IsChecked=true;Pump(100);var b50=Shot(mh,o+"set50.png",true);
  var sl=(Slider)m.Window.FindName("GlassLevel");sl.Value=0;Pump(100);var b0=Shot(mh,o+"set0.png");
  Func<D.Bitmap,int> spread=b=>{var v=Enumerable.Range(1,(b.Width-60)/10).Select(i=>(int)(b.GetPixel(20+i*10,b.Height-40).GetBrightness()*255)).ToArray();return v.Max()-v.Min();};
  Console.WriteLine("     background variation: 50% = "+spread(b50)+", 0% = "+spread(b0));Check("see-through at 50, solid at 0",spread(b50)>15&&spread(b0)<=3);
  sl.Value=50;Pump(100);
  var tw=m.Toast.Window;var th=new System.Windows.Interop.WindowInteropHelper(tw).Handle;
  Check("toast on, bottom right by default",((CheckBox)m.Window.FindName("ShowToast")).IsChecked==true&&new Func<string>(()=>string.Join("",new[]{"Top","Bottom","Left","Right","Center"}.Where(n=>((CheckBox)m.Window.FindName("Toast"+n)).IsChecked==true)))()=="BottomRight");
  var fg2=GetForegroundWindow();var wa=WF.Screen.FromPoint(WF.Cursor.Position).WorkingArea;bool placed=true;
  Func<string> ticks=()=>string.Join("+",new[]{"Top","Bottom","Left","Right","Center"}.Where(n=>((CheckBox)m.Window.FindName("Toast"+n)).IsChecked==true));
  Action<string> tick=n=>{var c=(CheckBox)m.Window.FindName("Toast"+n);c.IsChecked=c.IsChecked!=true;Click(c);};
  var steps=new[]{"Top|Top+Right|2","Left|Top+Left|0","Center|Top+Center|1","Center|Top+Center|1","Top|Center|4","Left|Left+Center|3","Right|Right+Center|5","Bottom|Bottom+Right|8","Right|Bottom+Center|7","Left|Bottom+Left|6","Right|Bottom+Right|8"};
  foreach(var step in steps){var x=step.Split('|');tick(x[0]);Pump(320);int i=int.Parse(x[2]);R q;GetWindowRect(th,out q);int cx=(q.l+q.r)/2,cy=(q.t+q.b)/2;
   bool okx=i%3==0?q.l-wa.Left<60:i%3==2?wa.Right-q.r<60:Math.Abs(cx-(wa.Left+wa.Right)/2)<4,oky=i/3==0?q.t-wa.Top<60:i/3==2?wa.Bottom-q.b<60:Math.Abs(cy-(wa.Top+wa.Bottom)/2)<4;
   bool inside=q.l>=wa.Left&&q.r<=wa.Right&&q.t>=wa.Top&&q.b<=wa.Bottom;if(!(ticks()==x[1]&&tw.IsVisible&&okx&&oky&&inside)){placed=false;Console.WriteLine("     after "+step+": ticks "+ticks()+" at "+q.l+","+q.t+","+q.r+","+q.b+" in "+wa);}}
  Check("checkboxes: exclusive pairs, center fills in, preview lands in all nine spots",placed);Check("toast does not take focus",GetForegroundWindow()==fg2);Check("spot saved",new Store(home).Data.ToastSpot==8);
  Pump(2000);Check("toast still up before 3 seconds",tw.IsVisible);Pump(1500);Check("toast goes away by itself",!tw.IsVisible);
  var tb=(TextBox)m.Window.FindName("ToastSeconds");var tn=(TextBlock)m.Window.FindName("ToastSecondsNote");Check("duration defaults to 3",tb.Text=="3");
  var pg=(FrameworkElement)m.Window.FindName("Settings");foreach(var n in new[]{"ToastCenter","AtStart"}){var e1=(FrameworkElement)m.Window.FindName(n);var br=e1.TranslatePoint(new Point(e1.ActualWidth,e1.ActualHeight),pg);Check(n+" fits in the window",br.X<=pg.ActualWidth+0.5&&br.Y<=((FrameworkElement)pg.Parent).ActualHeight);}
  tb.Text="1";Pump(600);Check("duration saved",new Store(home).Data.ToastSeconds==1);tick("Right");Pump(500);bool up=tw.IsVisible;Pump(900);Check("1 second toast is shorter",up&&!tw.IsVisible);tick("Right");
  foreach(var bad in new[]{"","0","abc","61"}){tb.Text=bad;if(tn.Text=="seconds"){Check("bad duration refused: "+bad,false);}}Pump(600);Check("bad durations not saved",new Store(home).Data.ToastSeconds==1);
  tb.Text="3";Pump(600);Check("back to 3",tn.Text=="seconds"&&new Store(home).Data.ToastSeconds==3);Pump(600);
  m.Window.Dispatcher.Invoke((Action)(()=>m.StartSwitch("work")));var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<25000&&!tw.IsVisible)Pump(50);
  Check("toast after a real switch, with the name",tw.IsVisible&&((TextBlock)tw.FindName("Who")).Text=="Work & Co");if(tw.IsVisible)Shot(th,o+"toast.png");
  var wd=Claude.Running().First(x=>Claude.SameDir(x.Dir,st.DirOf("work")));Check("Claude in front after a switch",Front()==wd.Pid);
  Action<string,Action> again=(name,prep)=>{
   using(var other=Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"dummy"){UseShellExecute=false})){
    prep();var w0=Stopwatch.StartNew();while(Front()!=other.Id&&w0.ElapsedMilliseconds<4000){Pump(50);if(other.MainWindowHandle!=IntPtr.Zero&&w0.ElapsedMilliseconds>1500)Native.Focus(other.MainWindowHandle);other.Refresh();}
    bool was=Front()==other.Id;m.Overlay.Keys.SwitchOnRelease=true;
    try{keybd_event(0x5B,0,0,IntPtr.Zero);keybd_event(0x10,0,0,IntPtr.Zero);keybd_event(0x83,0,0,IntPtr.Zero);Pump(300);
     if(m.Overlay.Window.IsVisible){keybd_event(0xBC,0,0,IntPtr.Zero);keybd_event(0xBC,0,2,IntPtr.Zero);Pump(100);}
    }finally{keybd_event(0x83,0,2,IntPtr.Zero);keybd_event(0x10,0,2,IntPtr.Zero);keybd_event(0x5B,0,2,IntPtr.Zero);}
    var w1=Stopwatch.StartNew();while(Front()!=wd.Pid&&w1.ElapsedMilliseconds<6000)Pump(30);
    Check("shortcut on the active profile, "+name+": comes to front"+(was?"":" (other app was not in front!)")+" in "+w1.ElapsedMilliseconds+" ms",was&&Front()==wd.Pid);
    while(F<bool>(m,"busy")&&w1.ElapsedMilliseconds<20000)Pump(50);other.Kill();}};
  IntPtr cw=Native.MainWindowOf((uint)wd.Pid);
  again("behind another app",()=>{});again("minimized",()=>{ShowWindow(cw,6);Pump(300);});
  again("closed to the tray",()=>{PostMessage(cw,0x10,IntPtr.Zero,IntPtr.Zero);Pump(1200);Console.WriteLine("     hidden: "+!IsWindowVisible(cw)+", still running: "+Claude.Running().Any(x=>x.Pid==wd.Pid));});
  Pump(3700);m.Window.Dispatcher.Invoke((Action)(()=>m.StartSwitch("work")));Pump(2500);Check("no toast when already on that profile",!tw.IsVisible);
  ((CheckBox)m.Window.FindName("ShowToast")).IsChecked=false;Click((CheckBox)m.Window.FindName("ShowToast"));m.Window.Dispatcher.Invoke((Action)(()=>m.StartSwitch("main")));sw.Restart();
  while(sw.ElapsedMilliseconds<25000&&F<bool>(m,"busy"))Pump(50);Pump(300);Check("toast off: none after switching",!tw.IsVisible&&new Store(home).Data.CurrentId=="main");
  foreach(var r in Claude.Running().Where(x=>x.Dir.StartsWith(home,StringComparison.OrdinalIgnoreCase)))Check("test Claude closed",Claude.Close(r.Pid,20000));
  sl.Value=72;Pump(700);Check("slider saved",new Store(home).Data.SeeThrough==72);
  m.SetHotkey(new Hotkey(Hotkey.Alt,K.F20));Check("shortcut saved",new Store(home).Data.HotkeyMods==Hotkey.Alt);
  var cb=(CheckBox)m.Window.FindName("KeepInTray");
  m.Window.Close();Pump(100);Check("close keeps it in tray",!quit&&!m.Window.IsVisible);
  cb.IsChecked=false;Click(cb);m.ShowMe();m.Window.Close();Check("setting off: close quits",quit);
  Startup.Set("ClaudeSwitcherTest",true);bool on=Startup.IsOn("ClaudeSwitcherTest");Startup.Set("ClaudeSwitcherTest",false);Check("start with Windows on/off",on&&!Startup.IsOn("ClaudeSwitcherTest"));
  var t=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};string typed=null;
  t.Tick+=(s,e)=>{t.Stop();var w=app.Windows.OfType<Window>().Last(x=>x.IsVisible);Ui.SeeThrough=50;Ui.Glass(w);Shot(new System.Windows.Interop.WindowInteropHelper(w).Handle,o+"dlg.png");((TextBox)w.FindName("Input")).Text=" Team ";Click((Button)w.FindName("Yes"));};
  t.Start();typed=Dialog.Ask(null,"Add account","Name it, for example Work or Personal.","Add","Cancel","");Check("dialog returns text",typed=="Team");
  return fails;
 }}
