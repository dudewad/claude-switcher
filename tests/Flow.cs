using System;using System.IO;using System.Linq;using System.Threading;using System.Threading.Tasks;using System.Diagnostics;using System.Windows.Forms;using System.Drawing;
using ClaudeSwitcher;
static class Flow{
 static int fails; static void Check(string n,bool ok){Console.WriteLine((ok?"PASS ":"FAIL ")+n);if(!ok)fails++;}
 static void Pump(Func<bool> done,int s){var w=Stopwatch.StartNew();while(w.Elapsed.TotalSeconds<s&&!done()){Application.DoEvents();Thread.Sleep(20);}}
 static string Sw(Switcher s,string id){var t=s.SwitchTo(id);Pump(()=>t.IsCompleted,60);return t.IsCompleted?t.Result:"TIMEOUT";}
 static int[] Live(){var l=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Claude");return Claude.Running().Where(r=>Claude.SameDir(r.Dir,l)).Select(r=>r.Pid).ToArray();}
 static bool HasLog(string dir){try{using(var s=new StreamReader(new FileStream(Path.Combine(dir,"logs","main.log"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)))return s.ReadToEnd().Contains("does not answer a sign-in");}catch(IOException){return false;}}
 [STAThread] static int Main(string[] a){
  Trace.Listeners.Add(new ConsoleTraceListener()); Application.EnableVisualStyles();
  SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext()); WindowsFormsSynchronizationContext.AutoInstall=false;
  string home=a[0], main=Path.Combine(home,"test-main"); Directory.CreateDirectory(main); var live=Live();
  // store
  var st=new Store(home); var w1=st.Add("Work & Co"); var p1=st.Add("P\u00e9rsonal"); var w2=st.Add("Work Co");
  Check("ids unique and safe: "+w1.Id+","+p1.Id+","+w2.Id, st.Data.Profiles.Select(p=>p.Id).Distinct().Count()==4);
  Check("names survive reload", new Store(home).Find(w1.Id).Name=="Work & Co");
  string bad=Path.Combine(home,"bad"); Directory.CreateDirectory(Path.Combine(bad,"profiles","work")); File.WriteAllText(Path.Combine(bad,"settings.json"),"{oops");
  var bs=new Store(bad); Check("damaged settings: profile folder still listed, bad file kept", bs.Find("work")!=null&&Directory.GetFiles(bad,"*unreadable*").Length==1);
  Check("hostile links refused", !Claude.IsLink("claude://x\" --foo")&&!Claude.IsLink("https://x")&&!Claude.IsLink("claude://a b"));
  st.Data.Profiles.Remove(w2); Directory.Delete(st.DirOf(w2.Id)); st.Save();
  // switching
  var s1=new Switcher(st,main);
  Check("switch to main", Sw(s1,"main")==null&&s1.IsRunning("main"));
  Check("switch to work closes main", Sw(s1,w1.Id)==null&&s1.IsRunning(w1.Id)&&!s1.IsRunning("main"));
  Pump(()=>false,5);
  Claude.Launch(main,"claude://login/google-auth?code=fake&hop_nonce=x");
  Pump(()=>HasLog(st.DirOf(w1.Id)),15);
  Check("sign-in link reaches work, main stays closed", HasLog(st.DirOf(w1.Id))&&!s1.IsRunning("main"));
  Check("switch work -> personal", Sw(s1,p1.Id)==null&&s1.IsRunning(p1.Id)&&!s1.IsRunning(w1.Id));
  Check("switch back to main", Sw(s1,"main")==null&&s1.IsRunning("main")&&!s1.IsRunning(p1.Id));
  foreach(var r in Claude.Running().Where(r=>r.Dir.StartsWith(home,StringComparison.OrdinalIgnoreCase)))Check("cleanup close",Claude.Close(r.Pid,20000));
  Check("live app untouched", live.Length==1&&live.SequenceEqual(Live()));
  return fails;
 }}


