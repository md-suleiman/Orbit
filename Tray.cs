using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using System.Threading;
using Timer=System.Windows.Forms.Timer;
namespace Orbit {
    sealed partial class Desktop {
        readonly Options options;
        Package package;
        NotifyIcon tray;
        readonly Timer usageTimer=new Timer{Interval=300000};
        bool polling,connecting;
        readonly bool[] warned=new bool[5];
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        Process cliLogin;
        EventWaitHandle restoreSignal;
        RegisteredWaitHandle watch;
        CancellationTokenSource cycle;
        Task runningPoll;
        void RestoreBoard(){
            if(closing)return;
            Show();WindowState=FormWindowState.Normal;Activate();
            if(OwnedForms.Length>0)OwnedForms[OwnedForms.Length-1].Activate();
        }
        void SetupTray(){
            board.Renewal=options.Billing[p.Selected];
            restoreSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\OrbitShow_"+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value);
            watch=ThreadPool.RegisterWaitForSingleObject(restoreSignal,delegate{
                try{BeginInvoke(new Action(RestoreBoard));}catch(InvalidOperationException){}
            },null,-1,false);
            tray=new NotifyIcon{Text="Orbit  |  Projects and profiles",Icon=Icon??SystemIcons.Application,Visible=true};
            tray.MouseClick+=delegate(object o,MouseEventArgs args){if(args.Button==MouseButtons.Left)RestoreBoard();};
            tray.BalloonTipClicked+=delegate{RestoreBoard();};
            var menu=new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=true,RenderMode=ToolStripRenderMode.System};
            var show=menu.Items.Add("Show Orbit",null,delegate{RestoreBoard();});
            menu.Items.Add(new ToolStripSeparator());
            var slots=new ToolStripMenuItem[5];
            for(int n=0;n<5;n++){
                int i=n;
                slots[n]=new ToolStripMenuItem();
                slots[n].Click+=delegate{
                    if(board.Busy)return;
                    RestoreBoard();Act(i);
                    if(!board.Single&&p.Selected==i)Act(5);
                };
                menu.Items.Add(slots[n]);
            }
            menu.Items.Add(new ToolStripSeparator());
            var vault=menu.Items.Add("Switch default login…",null,delegate{RestoreBoard();Act(20);});
            var chat=menu.Items.Add("Project chat…",null,delegate{RestoreBoard();Act(17);});
            var usage=menu.Items.Add("Usage and resets…",null,delegate{RestoreBoard();Act(21);});
            var refresh=menu.Items.Add("Refresh usage",null,delegate{Poll();});
            menu.Items.Add(new ToolStripSeparator());
            var minimize=new ToolStripMenuItem("Minimize to tray");
            minimize.Click+=delegate{
                bool old=options.Tray;
                try{
                    options.Tray=!old;options.Save(p);
                    if(!options.Tray&&!Visible)RestoreBoard();
                }catch(Exception ex){options.Tray=old;RestoreBoard();MessageBox.Show(this,Program.Explain(ex),"Orbit");}
            };
            menu.Items.Add(minimize);
            var settings=menu.Items.Add("Settings…",null,delegate{RestoreBoard();Act(15);});
            menu.Items.Add(new ToolStripSeparator());
            var quit=menu.Items.Add("Quit Orbit",null,delegate{Close();});
            menu.Opening+=delegate{
                bool idle=!board.Busy&&!closing;
                show.Text=Visible&&WindowState!=FormWindowState.Minimized?"Bring Orbit to front":"Show Orbit";
                for(int i=0;i<5;i++){
                    slots[i].Checked=p.Selected==i;
                    slots[i].Text=(board.Single?"Select ":"Open ")+p.Names[i].Replace("&","&&")+"     "+board.Stats[i].Compact;
                    slots[i].Enabled=idle;
                }
                minimize.Checked=options.Tray;
                refresh.Text=polling?"Checking usage…":"Refresh usage";
                refresh.Enabled=idle&&!polling&&!connecting&&cliLogin==null;
                vault.Enabled=idle&&!connecting&&cliLogin==null;
                minimize.Enabled=chat.Enabled=usage.Enabled=settings.Enabled=quit.Enabled=idle;
            };
            tray.ContextMenuStrip=menu;
            Resize+=delegate{if(options.Tray&&WindowState==FormWindowState.Minimized&&!closing)Hide();};
            usageTimer.Interval=60000;
            int ticks=0;
            usageTimer.Tick+=delegate{
                Invalidate();
                if(++ticks>=5&&!board.Busy){ticks=0;if(options.Monitor)Poll();}
            };
            usageTimer.Start();Remind();
        }
        void Remind(){
            var due=new System.Collections.Generic.List<string>();
            for(int slot=0;slot<5;slot++){
                DateTime value;
                if(DateTime.TryParseExact(options.Billing[slot],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out value)
                    &&value>=DateTime.Today&&value<=DateTime.Today.AddDays(3))due.Add("Profile "+(slot+1)+"  /  "+value.ToString("d MMM"));
            }
            if(due.Count>0&&tray!=null)tray.ShowBalloonTip(7000,"Orbit  /  Your renewal reminders",String.Join("   •   ",due),ToolTipIcon.Info);
        }
        void Shutdown(){
            lifetime.Cancel();usageTimer.Dispose();
            if(watch!=null)watch.Unregister(null);
            if(restoreSignal!=null)restoreSignal.Dispose();
            if(tray!=null){tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();}
            if(cliLogin!=null)cliLogin.Dispose();
        }
        async Task<string> Executable(){
            if(package==null&&options.Binary.Length==0){
                try{package=await Task.Run(()=>Windows.Discover());}catch(Notice){}
            }
            return await Task.Run(()=>CodexBridge.Find(package,options));
        }
        void Record(int i,Usage u){
            if(closing)return;
            board.Stats[i]=u;
            if(!u.LocalOnly&&u.Updated!=DateTime.MinValue){
                bool low=u.Low(options.Threshold);
                if(options.Alerts&&low&&!warned[i]&&tray!=null){
                    tray.ShowBalloonTip(7000,"Orbit  /  Profile "+(i+1),u.Blocked?"Usage limit reached. Your project chat can continue after review.":u.Compact+" left. Review your progress.",ToolTipIcon.Warning);
                }
                warned[i]=low;
            }
            Invalidate();
        }
        void Poll(){
            if(polling||closing||connecting||cliLogin!=null)return;
            cycle=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            runningPoll=RunPoll(cycle);
        }
        async Task StopPoll(){
            if(!polling||cycle==null)return;
            cycle.Cancel();await runningPoll;
        }
        async Task RunPoll(CancellationTokenSource source){
            polling=board.Checking=true;Invalidate();
            var token=source.Token;
            bool estimates=options.Estimates;
            try{
                string exe=null,error="";
                try{exe=await Executable();}
                catch(Exception ex){error=Program.Explain(ex);}
                token.ThrowIfCancellationRequested();
                int start=p.Selected;
                for(int i=0;i<5;i+=2){
                    var a=ReadSlot((start+i)%5,exe,error,estimates,token);
                    if(i+1<5)await Task.WhenAll(a,ReadSlot((start+i+1)%5,exe,error,estimates,token));else await a;
                    token.ThrowIfCancellationRequested();
                }
            }catch(OperationCanceledException){}
            catch(Exception e){if(!closing)Status("Usage check interrupted.",Program.Explain(e),true);}
            finally{
                source.Dispose();cycle=null;polling=board.Checking=false;
                if(!closing)Invalidate();
            }
        }
        async Task ReadSlot(int slot,string exe,string failure,bool estimates,CancellationToken token){
            Usage sample;
            try{
                sample=await Task.Run(async delegate{
                    token.ThrowIfCancellationRequested();
                    string home=CodexBridge.Home(p,slot);
                    if(!Directory.Exists(home))return new Usage{Reason="Set up profile",Problem="Open this profile and sign in, or use Settings → Save + connect."};
                    if(slot>0)Profiles.NotLink(p.Slot(slot));
                    Profiles.NotLink(home);
                    if(slot==0&&options.Recovery)return new Usage{Reason="Verify login",Problem="Open Switch login to verify or restore the default login first."};
                    Usage reading=new Usage{Reason="Check CLI",Problem=failure};
                    if(exe!=null){
                        try{
                            using(var rpc=new CodexBridge(exe,home,true))reading=await rpc.Inspect(token);
                        }catch(OperationCanceledException){throw;}
                        catch(Exception ex){reading=new Usage{Reason="Check connection",Problem=Program.Explain(ex)};}
                    }
                    if(estimates&&!reading.Available&&!reading.Blocked){
                        try{
                            var recent=SessionUsage.Recent(home,token);
                            if(recent!=null){recent.Problem=reading.Problem;return recent;}
                            reading.Problem+=" No recent session estimate.";
                        }catch(OperationCanceledException){throw;}
                        catch{reading.Problem+=" Local estimate unavailable.";}
                    }
                    return reading;
                });
            }catch(OperationCanceledException){throw;}
            catch(Exception ex){sample=new Usage{Reason="Check profile",Problem=Program.Explain(ex)};}
            token.ThrowIfCancellationRequested();Record(slot,sample);
        }
        bool UsageDialog(){
            using(var f=Dialog("Orbit  |  Usage and resets",770,606))
            using(var tick=new Timer{Interval=400}){
                Caption(f,"CODEX USAGE    /    REMAINING",22,12,710,31,Board.Mint);
                Caption(f,"Choose a profile for details. Refresh checks all profiles even if scheduled checks are off.",22,46,726,38,Board.White);
                var names=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Location=new Point(23,91),Width=368,AccessibleName="Profile to inspect"};
                f.Controls.Add(names);
                for(int i=0;i<5;i++)names.Items.Add((i+1)+"    "+p.Names[i]);
                names.SelectedIndex=p.Selected;
                var mode=Caption(f,"",405,88,339,34,Board.Mint);
                var account=Caption(f,"",23,133,714,42,Board.White);
                var left=Caption(f,"",23,180,347,74,Board.Mint);
                var right=Caption(f,"",391,180,351,74,Board.Mint);
                var note=Caption(f,"",23,255,723,86,Board.Amber);
                var estimate=new CheckBox{Checked=options.Estimates,Text="Use an estimate from recent local Codex sessions if live usage fails",Location=new Point(23,350),Size=new Size(715,36),ForeColor=Board.White};
                f.Controls.Add(estimate);
                Caption(f,"Optional for all profiles. Orbit scans the ends of recent session files on this PC for usage events. These files can contain chats. Orbit does not copy their text. Estimates may belong to a previous login and never trigger alerts.",23,393,715,94,Board.Soft);
                var auto=Caption(f,"",23,487,715,36,Board.Soft);
                var reload=Btn(f,"Refresh now",23,543,145,DialogResult.None);
                var settings=Btn(f,"Profile settings",179,543,170,DialogResult.Yes);
                f.CancelButton=Btn(f,"Done",620,543,123,DialogResult.Cancel);
                Func<Meter,string,string> display=(m,name)=>m.Title(name)+"    /    "+m.Percent+" remaining\r\n"+(m.Next==""?"Reset time unavailable":m.Next);
                Action render=delegate{
                    var item=board.Stats[names.SelectedIndex];
                    bool login=connecting||cliLogin!=null;
                    reload.Enabled=!polling&&!login;settings.Enabled=!login;
                    reload.Text=polling?"Checking…":"Refresh now";
                    mode.Text=login?"Waiting for browser sign-in":item.Updated==DateTime.MinValue?(polling?"Checking Codex…":"No reading"):
                        (item.LocalOnly?"Session estimate":"Codex")+"    ·    "+item.Updated.ToLocalTime().ToString("d MMM, HH:mm");
                    account.Text=item.LocalOnly?"Last session only. Account and workspace unverified.":item.Account==""?"No confirmed Codex account":item.Account;
                    left.Text=display(item.Short,"Primary");right.Text=display(item.Week,"Secondary");
                    note.Text=item.Blocked?"Codex reports a usage restriction. Check the account in the official app.":item.Problem!=""?item.Problem:
                        item.Available?"Reset times use your local time zone."+(item.Resets<0?"":"    Available resets: "+item.Resets):polling?"Checking profile connections…":"Use Refresh now to get current limits.";
                    auto.Text=(options.Monitor?"Automatic checks every 5 minutes":"Automatic checks off")+"    /    "+(options.Alerts?"Alert at "+options.Threshold+"% remaining":"Alerts off");
                };
                estimate.CheckedChanged+=async delegate{
                    estimate.Enabled=false;
                    try{
                        await StopPoll();if(f.IsDisposed||!f.Visible)return;
                        bool old=options.Estimates;
                        options.Estimates=estimate.Checked;
                        try{options.Save(p);}catch{options.Estimates=old;throw;}
                        if(!options.Estimates)for(int i=0;i<5;i++)if(board.Stats[i].LocalOnly)board.Stats[i]=new Usage();
                        Poll();
                    }catch(Exception ex){MessageBox.Show(f,Program.Explain(ex),"Orbit");}
                    finally{if(!f.IsDisposed)estimate.Enabled=true;}
                };
                reload.Click+=delegate{Poll();render();};
                names.SelectedIndexChanged+=delegate{render();};
                tick.Tick+=delegate{render();};tick.Start();
                if(!polling)Poll();
                render();f.Scale(new SizeF(factor,factor));
                if(f.ShowDialog(this)==DialogResult.Yes){
                    p.Selected=names.SelectedIndex;p.Save();ShowSelection();
                    return true;
                }
                return false;
            }
        }
        async void BeginLogin(){
            if(cliLogin!=null||connecting||polling||closing){Status("Wait for the active sign-in or usage refresh to finish.","Reopen Settings to try again.",true);return;}
            int i=p.Selected;
            if(i==0&&options.Recovery){MessageBox.Show(this,"Resolve the pending login in Switch login before connecting the default profile.","Orbit");return;}
            if(MessageBox.Show(this,"Start the official Codex browser login for "+p.Names[i]+"? It can replace the Codex login in this profile. Finish work and close apps using it first. Profile 1 uses the default Codex home. The ChatGPT window may use a separate session.",
                "Orbit  |  Connect Codex",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            try{
                connecting=true;var exe=await Executable();if(closing)return;
                if(i>0)p.Prepare(i);
                string home=CodexBridge.Home(p,i);
                if(!Directory.Exists(home))Directory.CreateDirectory(home);
                cliLogin=Process.Start(CodexBridge.Start(exe,home,true));connecting=false;
                var process=cliLogin;
                Status("Complete sign-in through the official browser page.","This connects Codex for profile "+(i+1)+". Return here when finished.");
                int result=await Task.Run(delegate{process.WaitForExit();return process.ExitCode;});
                if(closing)return;
                cliLogin.Dispose();cliLogin=null;
                board.Stats[i]=new Usage();warned[i]=false;
                Status(result==0?"Codex login finished. Check the account before sending.":"Login did not finish.","Use Settings to connect again or check usage.",result!=0);
                if(result==0)Poll();
            }catch(Exception e){
                connecting=false;if(cliLogin!=null)cliLogin.Dispose();cliLogin=null;
                if(!closing)MessageBox.Show(this,Program.Explain(e),"Orbit");
            }
        }
        void Settings(){
            int slot=p.Selected;
            using(var f=Dialog("Orbit  |  Settings",716,580)){
                Caption(f,"CODEX CONNECTION    /    "+p.Names[slot],23,14,660,28,Board.Mint);
                Caption(f,"Orbit looks in the Store app and its runtime for the official Codex CLI. Browse also checks common CLI installs. Only choose an official codex.exe that you installed and trust.",23,48,670,64,Board.White);
                string chosen=options.Binary,digest=options.Digest;
                var source=Caption(f,chosen==""?"Automatic  /  ChatGPT Store package":chosen,23,115,425,38,Board.Soft);
                Btn(f,"Browse…",466,116,105,DialogResult.None).Click+=delegate{
                    using(var pick=new OpenFileDialog{Filter="Codex CLI (codex.exe)|codex.exe",Title="Choose the official Codex CLI",CheckFileExists=true}){
                        var suggested=CliSearch.Suggest();
                        if(suggested!=null){pick.InitialDirectory=Path.GetDirectoryName(suggested);pick.FileName=Path.GetFileName(suggested);}
                        if(pick.ShowDialog(f)!=DialogResult.OK)return;
                        try{
                            string path=pick.FileName;
                            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||!Profiles.Equal(Path.GetFileName(path),"codex.exe")||path.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                                throw new Notice("Choose the official codex.exe on a local fixed drive.");
                            var hash=Local.Hash(path);
                            if(MessageBox.Show(f,"Trust this program with Codex access and your project? Only proceed if you installed this official Codex CLI yourself.\r\n\r\n"+path+"\r\n\r\nSHA-256   "+hash,"Check executable",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                                chosen=path;digest=hash;source.Text=path;
                            }
                        }catch(Exception e){MessageBox.Show(f,Program.Explain(e));}
                    }
                };
                Btn(f,"Automatic",580,116,111,DialogResult.None).Click+=delegate{chosen=digest="";source.Text="Automatic  /  ChatGPT Store package";};
                Func<string,bool,int,CheckBox> check=(label,value,y)=>{
                    var box=new CheckBox{Text=label,Checked=value,ForeColor=Board.White,Location=new Point(24,y),Size=new Size(661,30)};
                    f.Controls.Add(box);return box;
                };
                var monitor=check("Check signed-in profiles every 5 minutes through Codex while Orbit runs",options.Monitor,174);
                var alerts=check("Show a tray notification when remaining usage falls to",options.Alerts,214);
                alerts.Width=428;
                var limit=new NumericUpDown{Minimum=1,Maximum=100,Value=options.Threshold,Location=new Point(463,217),Width=70};
                f.Controls.Add(limit);Caption(f,"%",540,212,44,32,Board.White);
                var hide=check("Minimize to the tray. Closing Orbit exits the app.",options.Tray,253);
                Caption(f,"Optional renewal reminder for this profile",24,297,375,29,Board.White);
                var date=new DateTimePicker{ShowCheckBox=true,Format=DateTimePickerFormat.Short,Location=new Point(465,298),Width=209};
                DateTime d;bool known=DateTime.TryParseExact(options.Billing[slot],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d);
                if(known&&d>=date.MinDate&&d<=date.MaxDate)date.Value=d;else known=false;
                date.Checked=known;f.Controls.Add(date);
                Caption(f,"For usage details and session estimates, open Usage. Save + connect starts an official Codex browser sign-in for this profile. The ChatGPT app can have a separate login.",24,339,659,60,Board.Soft);
                var u=board.Stats[slot];
                Caption(f,u.Account==""?"Use Connect if Codex has no sign-in in this profile.":u.Account,24,407,664,30,Board.Mint);
                Caption(f,u.Problem==""?u.Compact+"    "+u.Short.Next+"    "+u.Week.Next:u.Problem,24,440,664,48,Board.Soft);
                var connect=Btn(f,"Save + connect",23,513,162,DialogResult.Yes);
                connect.Enabled=cliLogin==null&&!polling&&!connecting;
                Btn(f,"CLI guide",196,513,120,DialogResult.None).Click+=delegate{
                    try{Process.Start(new ProcessStartInfo("https://developers.openai.com/codex/cli/"){UseShellExecute=true});}catch{MessageBox.Show(f,"Open developers.openai.com/codex/cli in your browser.");}
                };
                f.CancelButton=Btn(f,"Cancel",433,513,120,DialogResult.Cancel);
                Btn(f,"Save",567,513,123,DialogResult.OK);
                f.Scale(new SizeF(factor,factor));
                var answer=f.ShowDialog(this);if(answer!=DialogResult.OK&&answer!=DialogResult.Yes)return;
                bool changed=options.Binary!=chosen||options.Digest!=digest;
                options.Binary=chosen;options.Digest=digest;options.Alerts=alerts.Checked;options.Tray=hide.Checked;
                board.Threshold=options.Threshold=(int)limit.Value;options.Monitor=monitor.Checked;
                options.Billing[slot]=date.Checked?date.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):"";
                board.Renewal=options.Billing[slot];options.Save(p);

                Remind();if(answer==DialogResult.Yes)BeginLogin();else if(options.Monitor||changed)Poll();
            }
        }
    }
}
