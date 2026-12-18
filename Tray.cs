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
        void RestoreBoard(){
            if(closing)return;
            Show();WindowState=FormWindowState.Normal;Activate();
        }
        void SetupTray(){
            board.Renewal=options.Billing[p.Selected];
            tray=new NotifyIcon{Text="Orbit  |  ChatGPT profiles",Icon=Icon??SystemIcons.Application,Visible=true};
            tray.DoubleClick+=delegate{RestoreBoard();};
            tray.BalloonTipClicked+=delegate{RestoreBoard();};
            var menu=new ContextMenuStrip{ShowImageMargin=false};
            menu.Opening+=delegate(object o,System.ComponentModel.CancelEventArgs e){
                while(menu.Items.Count>0){var old=menu.Items[0];menu.Items.RemoveAt(0);old.Dispose();}
                menu.Items.Add("Show Orbit",null,delegate{RestoreBoard();});
                menu.Items.Add(new ToolStripSeparator());
                for(int n=0;n<5;n++){
                    int i=n;
                    var choice=menu.Items.Add(p.Names[i].Replace("&","&&")+"     "+board.Stats[i].Compact,null,delegate{
                        if(board.Busy)return;
                        RestoreBoard();Act(i);if(!board.Single)Act(5);
                    });
                    choice.Enabled=!board.Busy;
                }
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Project chat",null,delegate{RestoreBoard();Act(17);}).Enabled=!board.Busy;
                menu.Items.Add("Refresh usage",null,delegate{RestoreBoard();if(!options.Monitor)Act(15);else Poll();}).Enabled=!board.Busy&&!polling;
                menu.Items.Add("Settings",null,delegate{RestoreBoard();Act(15);}).Enabled=!board.Busy;
                menu.Items.Add("Quit Orbit",null,delegate{Close();}).Enabled=!board.Busy;
            };
            tray.ContextMenuStrip=menu;
            Resize+=delegate{if(options.Tray&&WindowState==FormWindowState.Minimized&&!closing)Hide();};
            usageTimer.Tick+=delegate{if(!board.Busy)Poll();};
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
            if(u.Updated!=DateTime.MinValue){
                bool low=u.Low(options.Threshold);
                if(options.Alerts&&low&&!warned[i]&&tray!=null){
                    tray.ShowBalloonTip(7000,"Orbit  /  Profile "+(i+1),u.Blocked?"Usage limit reached. Your project chat can continue after review.":u.Compact+" left. Review your progress.",ToolTipIcon.Warning);
                }
                warned[i]=low;
            }
            Invalidate();
        }
        async void Poll(){
            if(polling||closing||!options.Monitor||connecting||cliLogin!=null)return;
            polling=true;
            try{
                // Use a verified Store path or an explicitly chosen, hash-pinned native executable.
                string exe=await Executable();
                int firstSlot=p.Selected;
                for(int n=0;n<5&&!closing&&options.Monitor;n++){
                    int i=(firstSlot+n)%5;
                    try{
                        var dir=CodexBridge.Home(p,i);
                        if(!Directory.Exists(dir)){Record(i,new Usage{Problem="Open this profile and sign in first."});continue;}
                        if(i!=0)Profiles.NotLink(p.Slot(i));
                        Usage snap=await Task.Run(async delegate{
                            using(var rpc=new CodexBridge(exe,dir))return await rpc.Inspect(lifetime.Token);
                        });
                        if(options.Monitor)Record(i,snap);
                    }catch(OperationCanceledException){break;}
                    catch(Exception ex){Record(i,new Usage{Problem=ex is Notice?ex.Message:"Cannot reach the Codex CLI. Check Settings."});}
                }
            }catch(Exception e){if(!closing)Status("Usage check unavailable.",Program.Explain(e),true);}
            finally{polling=false;if(!closing)Invalidate();}
        }
        async void BeginLogin(){
            if(cliLogin!=null||connecting||polling||closing){Status("Wait for the active sign-in or usage refresh to finish.","Reopen Settings to try again.",true);return;}
            int i=p.Selected;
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
                Caption(f,"Orbit uses the official Codex CLI for usage and project chat. It looks in the Store app first. You can choose a trusted native codex.exe. Never pick an executable sent with a project.",23,48,670,64,Board.White);
                string chosen=options.Binary,digest=options.Digest;
                var source=Caption(f,chosen==""?"Automatic  /  ChatGPT Store package":chosen,23,115,425,38,Board.Soft);
                Btn(f,"Browse…",466,116,105,DialogResult.None).Click+=delegate{
                    using(var pick=new OpenFileDialog{Filter="Codex CLI (codex.exe)|codex.exe",Title="Choose the official Codex CLI",CheckFileExists=true}){
                        if(pick.ShowDialog(f)!=DialogResult.OK)return;
                        try{
                            string path=pick.FileName;
                            if(!Profiles.Equal(Path.GetFileName(path),"codex.exe")||path.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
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
                Caption(f,"You enter this date. Codex reports plan and usage windows when available. A dash means no current reading. Figures reflect the active workspace in each Codex profile.",24,339,659,60,Board.Soft);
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
                options.Binary=chosen;options.Digest=digest;options.Alerts=alerts.Checked;options.Tray=hide.Checked;
                options.Threshold=(int)limit.Value;options.Monitor=monitor.Checked;
                options.Billing[slot]=date.Checked?date.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):"";
                board.Renewal=options.Billing[slot];options.Save(p);
                if(!options.Monitor)for(int i=0;i<5;i++)board.Stats[i]=new Usage();
                Remind();if(answer==DialogResult.Yes)BeginLogin();else Poll();
            }
        }
    }
}
