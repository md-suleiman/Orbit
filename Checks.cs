using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Orbit {
    static partial class Checks {
        static int count;
        static void Verify(bool ok,string msg){if(!ok)throw new Exception(msg); count++;Console.WriteLine("PASS  "+msg);}
        static bool Denied(Action task){try{task();}catch(Notice){return true;}return false;}
        [STAThread] static int Main(){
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
                CheckProjectThread(fake,again);
                CheckRecovery(fake,again);
                ExtraChecks(fake,again);
                if(Environment.OSVersion.Platform==PlatformID.Win32NT&&Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
                    Desktop.TestWindows(again,Verify);
                var board=new Board(again);
                Verify(board.Hit.All(x=>new Rectangle(0,0,Board.W,Board.H).Contains(x))&&board.Hit.Select((x,i)=>board.At(new Point(x.X+2,x.Y+2))==i).All(x=>x),"All profile, project and handoff targets are reachable");
                Verify(!board.Hit.Any(x=>board.Hit.Any(y=>x!=y&&x.IntersectsWith(y))),"Hit regions do not overlap");
                using(var bitmap=new Bitmap(Board.W,Board.H))using(var g=Graphics.FromImage(bitmap)){
                    for(int i=0;i<5;i++){again.Selected=i;board.Paint(g);}
                    Verify(bitmap.GetPixel(369,292).ToArgb()==Board.Mint.ToArgb(),"Rendered all profile selections");
                }
                Verify(!Directory.Exists(Path.Combine(fake,".codex"))&&!File.ReadAllText(p.Settings).Contains("untouched"),"No default state created or profile contents copied to preferences");
                Console.WriteLine("Passed "+count+" checks. Windows Store activation and sign-in require a real desktop trial.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
            finally{Directory.Delete(fake,true);}
        }
        static void CheckRecovery(string fake,Profiles p){
            p.Folder=Directory.CreateDirectory(Path.Combine(fake,"Recovery")).FullName;
            var log=new ProjectLog(p);
            Verify(Denied(()=>new Checkpoints(p,log)),"No checkpoint storage before opting in");
            log.Enable();
            var cp=new Checkpoints(p,log);
            Verify(!cp.Load().Tracking && Denied(()=>cp.ContinuePrompt(0)),"Empty task cannot be handed off");
            string task="Build the calendar "+(char)0x2605+"\r\nCheck navigation, keyboard access and export.";
            Verify(Denied(()=>cp.Save("",true))&&Denied(()=>cp.Save(new String('a',100001),true)),"Blank and oversized tasks refused");
            string a=Path.Combine(p.Folder,"layout.cs"),b=Path.Combine(p.Folder,"app.js");
            File.WriteAllText(a,"user-supplied-draft");
            File.WriteAllText(Path.Combine(p.Folder,".env.local"),"simulated private data");
            string ignored=Directory.CreateDirectory(Path.Combine(p.Folder,"node_modules")).FullName;
            File.WriteAllText(Path.Combine(ignored,"dependency.js"),"test");
            cp.Save(task,true);
            var initial=cp.Capture();
            Verify(initial.HasBaseline&&initial.Index.Count==1&&initial.Index.ContainsKey("layout.cs"),
                "First scan excludes dependency folders, dot-env and log files");
            Verify(cp.Capture().History.Count==initial.History.Count,"Unchanged scans produce no duplicate events");
            string first=cp.ContinuePrompt(0);
            Verify(first.EndsWith(task,StringComparison.Ordinal)&&first.Contains("slot 1")&&
                first.Contains("after each milestone")&&log.Preview()=="","Start and recover without a note");
            p.Save();
            File.WriteAllText(a,"partial edits from agent");
            File.WriteAllText(b,"unfinished");
            var other=new Profiles(fake);other.Load();other.Selected=2;
            var otherLog=new ProjectLog(other);
            var reopened=new Checkpoints(other,otherLog);
            var recovered=reopened.Capture();
            Verify(recovered.Goal==task&&recovered.History[0].Contains("Edited    layout.cs")&&
                recovered.History[0].Contains("Added     app.js"),"Recover changes made while Orbit was closed");
            string prompt=reopened.ContinuePrompt(2);
            Verify(prompt.EndsWith(task,StringComparison.Ordinal)&&prompt.Contains("slot 3")&&prompt.Contains("staged and unstaged")&&
                prompt.Contains("app.js")&&prompt.Contains("layout.cs")&&prompt.Contains(log.ProjectId()),
                "Another slot receives the original task and recovery instructions");
            Verify(!prompt.Contains("partial edits")&&!prompt.Contains("unfinished\r\n")&&!prompt.Contains("simulated private")&&
                !prompt.Contains(fake)&&!prompt.Contains(".env.local"),"Continuation omits source contents, excluded names and local absolute path");
            Verify(!Directory.GetFiles(log.DirectoryPath).Any(n=>File.ReadAllText(n).Contains(task))&&!File.ReadAllText(p.Settings).Contains(task),
                "Original task is outside project and launcher preferences");
            log.Add("unverified status - do not send this text to the clipboard",0);
            Verify(!cp.ContinuePrompt(3).Contains("unverified status")&&cp.ContinuePrompt(3).Contains("untrusted clues"),
                "Untrusted note instructions are not inserted into a prompt");
            File.Delete(b);
            var removed=cp.Capture();
            Verify(removed.History[0].Contains("Removed   app.js")&&File.ReadAllText(a)=="partial edits from agent",
                "Detect deletions without modifying the project");
            cp.Save(task,false);
            File.WriteAllText(b,"after pause");
            Verify(!cp.Capture().Index.ContainsKey("app.js"),"Paused tracking does not scan changes");
            cp.Save(task,true);
            Verify(cp.Capture().Index.ContainsKey("app.js"),"Resuming detects changes from the pause");
            for(int i=0;i<14;i++){
                File.WriteAllText(a,new String('x',i+1));
                cp.Capture();
            }
            Verify(cp.Load().History.Count==12,"File change history stays bounded");
            cp.Save("replacement task",true);
            Verify(!cp.ContinuePrompt(0).Contains(task),"Replaced task text stays out of future prompts");
            var different=new Profiles(fake);
            different.Folder=Directory.CreateDirectory(Path.Combine(fake,"Second project")).FullName;
            var another=new ProjectLog(different);another.Enable();
            Verify(new Checkpoints(different,another).Load().Goal=="","Projects cannot inherit each other's task");
            string store=Path.Combine(p.Root,"progress-"+log.ProjectId()+".bin");
            File.WriteAllBytes(store,new byte[]{1,65});
            Verify(Denied(()=>cp.Save("bad",false))&&File.ReadAllBytes(store).Length==2,"Unreadable checkpoint files are not overwritten");
            File.WriteAllText(Path.Combine(log.DirectoryPath,".orbit-id"),"changed");
            Verify(Denied(()=>cp.Capture()),"Abort if the folder binding changes");
        }
        static void CheckProjectThread(string fake,Profiles p){
            p.Folder="";
            Verify(Denied(()=>new ProjectLog(p)),"Thread needs an existing project");
            p.Folder=p.Home(1);
            Verify(Denied(()=>new ProjectLog(p)),"No notes in profile storage");
            p.Folder=fake;
            Verify(Denied(()=>new ProjectLog(p)),"No notes in the parent of profile storage");
            p.Folder=Directory.CreateDirectory(Path.Combine(fake,"Example app & docs")).FullName;
            p.Save();
            var log=new ProjectLog(p);
            Verify(!log.Enabled()&&Denied(()=>log.Add("Test",1))&&Denied(()=>log.Prompt(false,1))&&
                !Directory.Exists(log.DirectoryPath),"No writes before explicit creation");
            log.Enable();
            string ignore=Path.Combine(log.DirectoryPath,".gitignore");
            Verify(log.Enabled()&&log.Preview()==""&&File.ReadAllLines(ignore).Last()=="*","Git ignore rule precedes updates");
            Verify(Denied(()=>log.Add("",1))&&Denied(()=>log.Add(new string('x',12001),1))&&Denied(()=>log.Add("text",5)),"Invalid updates rejected");
            log.Add("First update "+(char)0x2605,0);
            var second=new Profiles(fake);second.Load();second.Selected=1;
            var same=new ProjectLog(second);
            same.Enable();
            Verify(same.Preview().Contains("First update "+(char)0x2605),"Another profile can reopen the same Unicode project log");
            string save=log.Prompt(false,0),resume=same.Prompt(true,1);
            string marker=File.ReadAllText(Path.Combine(log.DirectoryPath,".orbit-id"));
            Verify(save.Contains(marker)&&resume.Contains(marker)&&save.Contains("slot 1")&&resume.Contains("slot 2")&&
                !resume.Contains("First update")&&!resume.Contains(fake)&&!resume.Contains(p.Names[1]),"Both prompts refer to the right project without disclosing notes, paths or labels");
            Verify(save!=log.Prompt(false,0)&&resume!=same.Prompt(true,1),"Every prompt allocates a fresh update name");
            string agent=System.Text.RegularExpressions.Regex.Match(save,@"note-[a-f0-9]{32}\.md").Value;
            File.WriteAllText(Path.Combine(log.DirectoryPath,agent),"Simulated agent checkpoint");
            Verify(same.Preview().Contains("Simulated agent checkpoint"),"External agent updates appear on reload");
            System.Threading.Tasks.Parallel.For(0,10,i=>new ProjectLog(second).Add("Worker "+i,i%5));
            Verify(Directory.GetFiles(log.DirectoryPath,"note-*.md").Length==12&&
                Enumerable.Range(0,10).All(i=>same.Preview().Contains("Worker "+i)),"Concurrent updates preserve existing files");
            File.WriteAllText(Path.Combine(log.DirectoryPath,"unrelated.md"),"unrelated");
            Verify(!same.Preview().Contains("unrelated"),"Only update files are previewed");
            second.Folder=Directory.CreateDirectory(Path.Combine(fake,"Other")).FullName;
            var isolated=new ProjectLog(second);
            isolated.Enable();
            Verify(isolated.Preview()==""&&!isolated.Prompt(false,4).Contains(marker),"Each project has its own history and marker");
            File.WriteAllText(ignore,"modified");
            Verify(Denied(()=>log.Add("blocked",1))&&Denied(()=>log.Prompt(true,1))&&Denied(()=>log.Preview()),"Reject a modified Git ignore rule");
            second.Folder=Directory.CreateDirectory(Path.Combine(fake,"Foreign")).FullName;
            var foreign=new ProjectLog(second);
            Directory.CreateDirectory(foreign.DirectoryPath);
            Verify(Denied(()=>foreign.Enable())&&!Directory.EnumerateFileSystemEntries(foreign.DirectoryPath).Any(),"Do not adopt a pre-existing folder");
            Verify(!File.ReadAllText(p.Settings).Contains("First update"),"Preferences never contain update text");
        }
    }
}
