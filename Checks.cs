using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Orbit {
    static class Checks {
        static int count;
        static void Verify(bool ok,string msg){if(!ok)throw new Exception(msg); count++;Console.WriteLine("PASS  "+msg);}
        static bool Denied(Action task){try{task();}catch(Notice){return true;}return false;}
        static int Main(){
            string fake=Path.Combine(Path.GetTempPath(),"Orbit checks & spaces "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fake);
            try{
                var p=new Profiles(fake);
                if(Environment.OSVersion.Platform==PlatformID.Win32NT)p.Initialize();else Directory.CreateDirectory(p.Root);
                string orig=Environment.GetEnvironmentVariable("CODEX_HOME");
                Verify(Denied(()=>p.Prepare(0))&&Denied(()=>p.Prepare(5)),"Default and invalid slots reject overrides");
                int[] ids={1,2,3,4};
                foreach(int i in ids)p.Prepare(i);
                Verify(ids.Select(x=>p.Home(x)).Concat(ids.Select(x=>p.Data(x))).Distinct().Count()==8,"Four profiles have eight distinct locations");
                Verify(ids.All(x=>Directory.Exists(p.Home(x))&&Directory.Exists(p.Data(x))),"Profile paths initialized before launch");
                Verify(ids.All(x=>!p.HasState(x)),"Empty profile folders do not count as app activity");
                string sentinel=Path.Combine(p.Home(1),"fixture.data");
                File.WriteAllText(sentinel,"untouched");
                p.Prepare(1);
                Verify(!p.HasState(1)&&File.ReadAllText(sentinel)=="untouched","Partial starts are distinguished and existing data preserved");
                Directory.CreateDirectory(Path.Combine(p.Data(1),"Example"));
                Verify(p.HasState(1)&&!p.HasState(2),"Folder evidence stays with the correct slot");
                var start=p.StartInfo(1,"ChatGPT.exe");
                Verify(!start.UseShellExecute&&start.Arguments=="--user-data-dir=\""+p.Data(1)+"\"","Quoted desktop path with spaces and ampersand");
                Verify(start.EnvironmentVariables["CODEX_HOME"]==p.Home(1)&&start.EnvironmentVariables["CODEX_SQLITE_HOME"]==p.Home(1)&&start.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"]==p.Data(1),"Child environment targets the intended stores");
                Verify(Environment.GetEnvironmentVariable("CODEX_HOME")==orig,"No modification to parent environment");
                Verify(ids.All(x=>p.Identify(new[]{"app","--user-data-dir="+p.Data(x)})==x),"Running windows route to their slot");
                Verify(p.Identify(new[]{"app","--user-data-dir",p.Data(2)})==2,"Separate argument form supported");
                Verify(p.Identify(new[]{"app","--user-data-dir="+p.Data(2),"--type=renderer"})==-1,"Renderer is never selected as main window");
                Verify(p.Identify(new[]{"app","--user-data-dir="+p.Data(2)+"-other"})==-1&&p.Identify(new[]{"app","--user-data-dir="+p.Data(2),"--user-data-dir="+p.Data(3)})==-1,"Ambiguous and partial matches rejected");
                Verify(p.Identify(new[]{"app"})==-1,"Unmarked process cannot impersonate a profile");
                Verify(Denied(()=>p.Rename(3,"Main account"))&&Denied(()=>p.Rename(2,"Line\nbreak")),"Reject duplicate or invalid labels");
                p.Rename(1,"Example & work");p.Selected=3;p.CheckedOn[1]="26.1212.5555.0";p.Folder=fake;
                p.Save();p.Save();
                var again=new Profiles(fake);again.Load();
                Verify(again.Names[1]==p.Names[1]&&again.Folder==fake&&again.Selected==3&&again.Home(1)==p.Home(1),"Preferences survive restart without moving profile data");
                Verify(again.IsChecked(1,"26.1212.5555.0")&&!again.IsChecked(1,"26.1213.123.0")&&!again.IsChecked(2,"26.1212.5555.0"),"User checks never transfer to other profiles or versions");
                string manifest="26.1212.5555.0|App|"+Path.Combine(fake,"ChatGPT.exe");
                Verify(Package.Parse(manifest).Version=="26.1212.5555.0"&&Denied(()=>Package.Parse(manifest+".bad")),"Package result validates the entry and version");
                Verify(Denied(()=>Windows.Inside(p,new[]{"--inside","0","26.1212.5555.0"}))&&Denied(()=>Windows.Inside(p,new[]{"--inside","3","bad"})),"Malformed helper requests fail before native calls");
                Live hidden=new Live{Pid=407,Window=IntPtr.Zero};
                Live shown=new Live{Pid=407,Window=new IntPtr(82)};
                Verify(Live.State(hidden)=="Background only" && Live.RequestOpen(hidden,TimeSpan.MaxValue),"Tray-only process does not block reopening the profile");
                Verify(!Live.RequestOpen(shown,TimeSpan.MaxValue) && Live.State(shown)=="Window available","Visible window receives focus instead of a duplicate launch");
                Verify(!Live.RequestOpen(hidden,TimeSpan.FromSeconds(17))&&Live.RequestOpen(hidden,TimeSpan.FromSeconds(21)),"Background launch requests are debounced");
                Verify(Live.RequestOpen(null,TimeSpan.Zero)&&Live.State(null)=="Closed","A completely closed instance can be opened");
                Verify(Windows.Rank(false,false,false,false,1100,700)==0&&Windows.Rank(true,true,false,false,800,500)==0&&Windows.Rank(true,false,true,false,800,500)==0,"Hidden windows, tool windows and owned popups do not count as the profile window");
                Verify(Windows.Rank(true,false,false,true,0,0)>0&&Windows.Rank(true,false,false,false,1100,700)>Windows.Rank(true,false,false,false,300,250),"Minimized windows can be restored and larger windows take priority");
                Verify(!Windows.Focus(hidden)&&!Windows.Focus(null),"No focus attempt with an invalid window");
                var board=new Board(again);
                Verify(board.Hit.All(x=>new Rectangle(0,0,Board.W,Board.H).Contains(x))&&board.Hit.Select((x,i)=>board.At(new Point(x.X+2,x.Y+2))==i).All(x=>x),"All profile, project and handoff targets are reachable");
                Verify(!board.Hit.Any(x=>board.Hit.Any(y=>x!=y&&x.IntersectsWith(y))),"Hit regions do not overlap");
                using(var bitmap=new Bitmap(Board.W,Board.H))using(var g=Graphics.FromImage(bitmap)){
                    for(int i=0;i<5;i++){again.Selected=i;board.Paint(g);}
                    Verify(bitmap.GetPixel(500,211).ToArgb()==Board.Mint.ToArgb(),"Rendered all profile selections");
                }
                Verify(!Directory.Exists(Path.Combine(fake,".codex"))&&!File.ReadAllText(p.Settings).Contains("untouched"),"No default state created or profile contents copied to preferences");
                Console.WriteLine("Passed "+count+" checks. Windows Store activation and sign-in require a real desktop trial.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
            finally{Directory.Delete(fake,true);}
        }
    }
}
