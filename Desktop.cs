using System;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Orbit {
    static class Program {
        [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
        [STAThread] public static int Main(string[] args){
            try {
                SetProcessDPIAware();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException+=delegate(object source,ThreadExceptionEventArgs fault) {
                    MessageBox.Show(Explain(fault.Exception)+"\r\n\r\nOrbit will close. ChatGPT can stay open.","Orbit 2.0.1",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    Application.Exit();
                };
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var profile=new Profiles(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                if(args.Length!=0){Windows.Inside(profile,args);return 0;}
                bool first;
                using(var gate=new Mutex(true,@"Local\OrbitDesktop_"+WindowsIdentity.GetCurrent().User.Value,out first)){
                    if(!first){
                        try{
                            using(var signal=EventWaitHandle.OpenExisting(@"Local\OrbitShow_"+WindowsIdentity.GetCurrent().User.Value)){
                                signal.Set();return 0;
                            }
                        }catch(WaitHandleCannotBeOpenedException){}
                        if(Windows.ActivateOrbit())return 0;
                        throw new Notice("The Orbit launcher is already running. Double-click Orbit in the system tray or close the earlier version. This message does not refer to a ChatGPT account.");
                    }
                    try{
                        profile.Initialize(OfferRepair);
                        using(var form=new Desktop(profile))Application.Run(form);
                    }finally{gate.ReleaseMutex();}
                }
                return 0;
            } catch(OperationCanceledException){return 0;} catch(Exception e){
                MessageBox.Show(Explain(e),"Orbit",MessageBoxButtons.OK,MessageBoxIcon.Warning);return 1;
            }
        }
        static bool OfferRepair(){
            return MessageBox.Show("Codex added read access to Orbit’s private folder for the local CodexSandboxUsers group. Remove just this read permission and recheck?\r\n\r\nThis can also remove inherited access below the folder. It does not delete profiles, change your project folder, or disable the sandbox. Finish any running tasks before continuing. Choose No to exit.",
                "Orbit  |  Restore folder privacy",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        public static string Explain(Exception e){
            if(e is CodexSwitcher.UserError)return e.Message;
            if(e is Notice)return e.Message;
            if(e is MissingMethodException||e is TypeLoadException||e is MissingFieldException){
                return "A Windows .NET component could not load.\r\n"+e.GetType().Name+"\r\n"+e.Message;
            }
            if(e is UnauthorizedAccessException)return "Windows denied access. Run normally under your own user and check folder permissions.";
            if(e is System.Management.ManagementException)return "Windows process information is unavailable. Orbit could not check for a matching window.";
            if(e is System.ComponentModel.Win32Exception)return "Windows could not open the app (error "+((System.ComponentModel.Win32Exception)e).NativeErrorCode+"). Check the Store installation.";
            if(e is DirectoryNotFoundException||e is FileNotFoundException)return "A folder or program has moved. Check the project path or select codex.exe again in Settings.";
            if(e is IOException)return "Windows could not access a local file. Check free space and close apps using the same file, then retry.";
            if(e is System.Security.Cryptography.CryptographicException)return "Windows could not use local encryption. Use the original Windows account. Keep your existing data.";
            if(e is ExternalException)return "Windows component error "+e.GetType().Name+" (0x"+e.HResult.ToString("X8")+").";
            return "Orbit could not finish ("+e.GetType().Name+"). Check the app installation and local folder access.";
        }
    }

    sealed partial class Desktop:Form {
        readonly Profiles p;
        readonly Board board;
        float factor;
        string note="";
        Dictionary<int,Live> live=new Dictionary<int,Live>();
        bool closing;
        readonly Stopwatch[] lastStart=new Stopwatch[Profiles.Count];
        string method="No profile launch yet";
        public Desktop(Profiles data){
            p=data; options=Options.Load(p);if(p.Folder!=""&&Directory.Exists(p.Folder))options.Remember(p.Folder); board=new Board(p){Single=options.Single,Threshold=options.Threshold};Text="Orbit 2.0.1  |  Projects and profiles";
            FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterScreen;
            DoubleBuffered=true; BackColor=Board.Bg; KeyPreview=true;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var area=Screen.PrimaryScreen.WorkingArea;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))
                factor=Math.Min(g.DpiX/96f,Math.Min((area.Width-40f)/Board.W,(area.Height-95f)/Board.H));
            factor=Math.Max(.60f,factor);
            ClientSize=new Size((int)Math.Ceiling(Board.W*factor),(int)Math.Ceiling(Board.H*factor));
            Shown+=StartDesktop;
            FormClosing+=delegate{closing=true;progressTimer.Dispose();Shutdown();};
        }
        void StartDesktop(object sender,EventArgs e){SetupTray();StartProgressTimer();Act(22);}
        protected override void OnPaint(PaintEventArgs e){e.Graphics.ScaleTransform(factor,factor);board.Paint(e.Graphics);}
        int Index(Point pt){return board.At(new Point((int)(pt.X/factor),(int)(pt.Y/factor)));}
        protected override void OnMouseMove(MouseEventArgs e){
            int i=Index(e.Location);
            if(i!=board.Hover){board.Hover=i;Cursor=i>=0?Cursors.Hand:Cursors.Default;Invalidate();}
        }
        protected override void OnMouseLeave(EventArgs e){board.Hover=-1;Invalidate();}
        int down=-1;
        protected override void OnMouseDown(MouseEventArgs e){down=e.Button==MouseButtons.Left?Index(e.Location):-1;}
        protected override void OnMouseUp(MouseEventArgs e){
            int i=Index(e.Location);
            if(i==down&&i>=0&&e.Button==MouseButtons.Left){board.Focus=-1;Act(i);}
            down=-1;
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key){
            if(board.Busy)return base.ProcessCmdKey(ref msg,key);
            if(key>=Keys.D1&&key<=Keys.D5){Act((int)key-(int)Keys.D1);return true;}
            if(key==Keys.Up||key==Keys.Down){
                Act((p.Selected+(key==Keys.Down?1:4))%5);return true;
            }
            if(key==Keys.Tab||key==(Keys.Tab|Keys.Shift)){
                int size=board.Hit.Length;
                board.Focus=(board.Focus+(key==Keys.Tab?1:(board.Focus<0?0:-1))+size)%size;Invalidate();return true;
            }
            if(key==Keys.Enter||key==Keys.Space){Act(board.Focus<0?5:board.Focus);return true;}
            if(key==Keys.F2){Act(7);return true;}
            if(key==(Keys.Control|Keys.U)){Act(21);return true;}
            if(key==Keys.F5){Act(11);return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        void Status(string text,string tip,bool warn=false){
            board.Message=text;board.Hint=tip;board.Warning=warn;Invalidate();
        }
        void Folders(){
            board.Ready.Clear();
            for(int i=1;i<5;i++)if(p.HasState(i))board.Ready.Add(i);
        }
        void Apply(Dictionary<int,Live> items){
            live=items;
            board.Open.Clear(); board.Background.Clear();
            foreach(var row in items){
                if(row.Value.Visible){board.Open.Add(row.Key);lastStart[row.Key]=null;}
                else board.Background.Add(row.Key);
            }
            Folders();
        }
        void ShowSelection(){
            int i=p.Selected;board.Renewal=options.Billing[i]??"";
            if(options.Recovery)Status("A login switch is waiting for verification.","Choose Switch login to verify the account and workspace or restore the previous login.",true);
            else if(board.Single)Status("Switch login changes the default Codex sign-in only.","Project chat still uses the selected profile. Select 1 to use the active default login.");
            else if(i==0)Status("Windows default opens the existing ChatGPT app.","Use Project chat for a shared conversation, or Desktop handoff to copy a prompt.");
            else if(board.Background.Contains(i))
                Status("ChatGPT is running in the background for this profile.","Choose Reopen window to request this profile again without signing out.");
            else if(live.ContainsKey(i)&&board.Ready.Contains(i))
                Status("Profile window detected. Both folders contain data.","Check the account and workspace in ChatGPT before you share project details.");
            else if(live.ContainsKey(i))
                Status("Window found. Separate storage still needs checking.","Open Codex in that window, then click Refresh here. Avoid signing out of an unexpected account.",true);
            else if(board.Ready.Contains(i))
                Status("Profile data found on this PC.",p.IsChecked(i,board.Version)?"Reopen this profile to return to its own ChatGPT window.":"Check the account in ChatGPT on this app version before continuing.");
            else Status("Ready to open a separate profile.","Sign in through ChatGPT. If the existing account appears unexpectedly, close that window.");
        }
        async Task Inspect(bool launch,bool direct){
            int i=p.Selected;
            Status("Checking the installed ChatGPT version...","Your existing ChatGPT session can stay signed in.");
            Package pkg=await Task.Run(()=>Windows.Discover());
            if(closing)return;
            package=pkg;board.Version=pkg.Version;
            if(launch && i==0){
                await Task.Run(()=>Windows.Launch(p,i,pkg,false));if(closing)return;
                method="Windows default";
                Status("Requested your normal ChatGPT window.","Use the account menu in ChatGPT to check who is signed in.");return;
            }
            Apply(await Task.Run(()=>Windows.Scan(p,pkg)));
            if(closing)return;
            if(!launch){ShowSelection();return;}
            Live found;
            live.TryGetValue(i,out found);
            if(found!=null&&!found.Visible){
                // Give a process closing its last window a moment to exit.
                await Task.Delay(800);if(closing)return;
                Apply(await Task.Run(()=>Windows.Scan(p,pkg)));if(closing)return;
                live.TryGetValue(i,out found);
            }
            if(found!=null&&found.Visible){
                if(Windows.Focus(found)){ShowSelection();return;}
                await Task.Delay(280);if(closing)return;
                Apply(await Task.Run(()=>Windows.Scan(p,pkg)));if(closing)return;
                if(live.TryGetValue(i,out found)&&found.Visible){
                    if(Windows.Focus(found)){ShowSelection();return;}
                    Status("A window exists but Windows kept it behind other apps.","Select its flashing taskbar icon, or use Win+Tab to check other desktops.",true);return;
                }
            }
            if(!Live.RequestOpen(found,lastStart[i]==null?TimeSpan.MaxValue:lastStart[i].Elapsed)){
                Status("A recent launch is still in the background.","Wait a few seconds and click Refresh. If no window appears, use Quit from the ChatGPT tray menu.",true);
                return;
            }
            bool reopening=found!=null;
            method=direct?"Direct":"Windows package";
            if(reopening)method+=" (reopen)";
            Status((reopening?"Reopening ":"Opening ")+p.Names[i]+"...","Waiting for a visible window belonging to the selected profile.");
            await Task.Run(()=>Windows.Launch(p,i,pkg,direct));if(closing)return;
            lastStart[i]=Stopwatch.StartNew();
            for(int tries=0;tries<15&&!closing;tries++){
                await Task.Delay(1000);if(closing)return;
                Apply(await Task.Run(()=>Windows.Scan(p,pkg)));if(closing)return;
                if(live.TryGetValue(i,out found)&&found.Visible){
                    if(!Windows.Focus(found))Status("The requested window is available.","Use the ChatGPT taskbar icon to bring it forward and confirm the account.");
                    else ShowSelection();
                    return;
                }
            }
            if(closing)return;
            if(live.ContainsKey(i)){
                Status("Only a background process was found. No window appeared.","Finish active work, quit ChatGPT from its tray menu, then Refresh and open this profile again.",true);
            }else Status("Could not match a separate ChatGPT window.","Check Details. If no new window appeared, try Direct launch. Do not sign out of the default.",true);
        }
        async void Act(int action){
            if(board.Busy||closing)return;
            board.Busy=true;
            try{
                if(action==15||action==16||action==17||action==20||action==5&&board.Single){
                    await StopPoll();if(closing)return;
                }
                if(action>=0&&action<5){board.Focus=-1;p.Selected=action;p.Save();ShowSelection();}
                else if(action==5&&board.Single){OpenVault();}
                else if(action==6&&board.Single){p.Selected=0;p.Save();await Inspect(true,false);}
                else if(action==5||action==11||action==22){
                    try{await Inspect(action==5,false);}
                    catch(Exception ex){
                        if(action==5)throw;
                        package=null;board.Version="";Apply(new Dictionary<int,Live>());
                        Status("Desktop detection needs attention.",Program.Explain(ex),true);
                    }finally{if(action==11||action==22&&options.Monitor)Poll();}
                }
                else if(action==6){
                    await Inspect(false,false);if(closing)return;
                    int i=p.Selected;
                    if(i==0){Status("Check the default account in ChatGPT.","Orbit leaves the default profile under Windows control.");return;}
                    if(!board.Open.Contains(i)||!board.Ready.Contains(i))
                        throw new Notice("Orbit needs a matching open window and data in both folders. Open the Codex view and refresh. If the profile looks wrong, close it without signing out.");
                    if(MessageBox.Show(this,"Does the ChatGPT window show the account and workspace you intended for "+p.Names[i]+"?\r\n\r\nThis records your own check for version "+board.Version+". It cannot verify the login automatically.","Check your profile",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                        p.CheckedOn[i]=board.Version;p.Save();Status("Account check recorded for this version.","You can switch workspaces in the ChatGPT account menu.");}
                }else if(action==7){
                    string result=Edit(false,p.Names[p.Selected]);
                    if(result!=null){p.Rename(p.Selected,result);p.Save();ShowSelection();}
                }else if(action==8){
                    using(var picker=new FolderBrowserDialog{ShowNewFolderButton=false,Description="Choose a project you can use in the selected workspaces"}){
                        if(p.Folder!=""&&Directory.Exists(p.Folder))picker.SelectedPath=p.Folder;
                        if(picker.ShowDialog(this)==DialogResult.OK){
                            string dest=Path.GetFullPath(picker.SelectedPath);
                            if(Profiles.Equal(dest,p.Root)||dest.StartsWith(p.Root+"\\",StringComparison.OrdinalIgnoreCase)||
                              p.Root.StartsWith(dest.TrimEnd(new char[]{'\\'})+"\\",StringComparison.OrdinalIgnoreCase))
                                throw new Notice("Choose a project folder outside Orbit's private profile data.");
                            SelectProject(dest);
                            Status("Folder selected. Use Copy path to open it in a profile.","Project chat sends work directly. Desktop handoff prepares a prompt to paste.");
                        }
                    }
                }else if(action==9){
                    if(String.IsNullOrEmpty(p.Folder)||!Directory.Exists(p.Folder))throw new Notice("Choose an existing project folder first.");
                    Clipboard.SetText(p.Folder);
                    Status("Project path copied.","In the intended Codex window, press Ctrl+O, paste the path and select the folder.");
                }else if(action==10){
                    string next=Edit(true,note);
                    if(next!=null){note=next;Status("Handoff note kept in memory until Orbit closes.","Review any copied text in the destination workspace before sending.");}
                }else if(action==12){
                    if(Details())await Inspect(true,true);
                }else if(action==13){
                    ProjectThread();
                }else if(action==14){
                    if(scanBusy)throw new Notice("Orbit is checking for file changes. Try again in a moment.");
                    if(RecoveryDialog()){
                        await Inspect(true,false);
                        if(!closing&&!board.Warning)Status("Continuation copied. Check the account and project in Codex.",
                            "Paste in a local chat in this same folder. Review the prompt before sending.");
                    }
                    if(!closing)RefreshProgress();
                }else if(action==15){Settings();}
                else if(action==16){if(NewProject())OpenStudio();}
                else if(action==17){OpenStudio();}
                else if(action==18){Recent();}
                else if(action==21){if(UsageDialog()){await StopPoll();if(!closing)Settings();}}
                else if(action==19||action==20){
                    bool single=action==20;
                    if(single&&!options.Single&&MessageBox.Show(this,"Switch login uses the default Codex sign-in file. You must explicitly save and switch each login. ChatGPT may keep its own sign-in or ask you to log in again. Your separate profiles stay intact.\r\n\r\nEnable this experimental mode? No credentials will change until you choose Switch.",
                        "Orbit  |  Switch login",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    board.Single=options.Single=single;
                    if(single)p.Selected=0;
                    p.Save();options.Save(p);ShowSelection();
                    if(single)OpenVault();
                }
            }catch(Exception e){
                if(!closing){
                    Status("Orbit needs your attention.",Program.Explain(e),true);
                    MessageBox.Show(this,Program.Explain(e),"Orbit",MessageBoxButtons.OK,MessageBoxIcon.Information);
                }
            }finally{board.Busy=false;if(!closing)Invalidate();}
        }
        Form Dialog(string title,int w,int h){
            var f=new Form{Text=title,ClientSize=new Size(w,h),AutoScaleMode=AutoScaleMode.None,
                FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,
                MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,BackColor=Board.Panel,ForeColor=Board.White,
                Font=new Font("Segoe UI",14,FontStyle.Regular,GraphicsUnit.Pixel)};
            return f;
        }
        Button Btn(Form f,string title,int x,int y,int w,DialogResult outcome){
            var b=new Button{Text=title,Location=new Point(x,y),Size=new Size(w,36),FlatStyle=FlatStyle.Flat,
                BackColor=outcome==DialogResult.OK?Board.Mint:Board.Bg,ForeColor=outcome==DialogResult.OK?Board.Bg:Board.White,DialogResult=outcome};
            b.FlatAppearance.BorderSize=0;f.Controls.Add(b);return b;
        }
        string Edit(bool handoff,string initial){
            int y=handoff?313:116;
            using(var f=Dialog(handoff?"Project handoff":"Rename profile",552,y+58)){
                f.Controls.Add(new Label{Text=handoff?"Paste a summary you can share with the destination workspace. Orbit keeps it in memory until you quit. Copied text can remain in clipboard history.":"This changes only the profile label. The login and folder stay in place.",Location=new Point(20,15),Size=new Size(512,58)});
                var entry=new TextBox{Text=initial,Location=new Point(20,handoff?80:58),Size=new Size(512,handoff?215:32),
                    Multiline=handoff,AcceptsReturn=handoff,ScrollBars=handoff?ScrollBars.Vertical:ScrollBars.None,MaxLength=handoff?15000:28,
                    BackColor=Board.Bg,ForeColor=Board.White,BorderStyle=BorderStyle.FixedSingle};
                f.Controls.Add(entry);
                if(handoff){
                    Btn(f,"Copy request",20,y,125,DialogResult.None).Click+=delegate{
                        Copy("Summarize this project's goal, current changes, tests, open issues and the next step for another chat. Omit credentials and anything private to this workspace.");};
                    Btn(f,"Copy note",155,y,113,DialogResult.None).Click+=delegate{Copy(entry.Text);};
                }
                f.CancelButton=Btn(f,"Cancel",312,y,100,DialogResult.Cancel);
                var ok=Btn(f,handoff?"Keep note":"Save",422,y,110,DialogResult.OK);
                if(!handoff)f.AcceptButton=ok;
                f.Scale(new SizeF(factor,factor));
                f.Shown+=delegate{entry.Focus();entry.SelectAll();};
                return f.ShowDialog(this)==DialogResult.OK?entry.Text:null;
            }
        }
        void Copy(string s){
            if(String.IsNullOrWhiteSpace(s)){MessageBox.Show("Enter a note first.");return;}
            try{Clipboard.SetText(s);MessageBox.Show("Copied to the Windows clipboard.","Orbit");}
            catch{MessageBox.Show("Clipboard unavailable. Try again.");}
        }
        bool Details(){
            int i=p.Selected;
            Live snapshot;live.TryGetValue(i,out snapshot);
            bool def=i==0;
            string report="Orbit 2.0.1  /  Windows x64\r\nChatGPT version: "+(board.Version==""?"not detected":board.Version)+
                "\r\nUsage: "+(polling?"checking":board.Stats[i].LocalOnly?"last session":board.Stats[i].Available?"live reading":board.Stats[i].Reason!=""?board.Stats[i].Reason:"no reading")+
                "\r\nCLI: "+(options.Binary==""?"Store lookup":"manually selected")+
                "\r\nSelected slot: "+(i+1)+"\r\nLast launch method: "+method+
                "\r\n"+(def?"Windows default. No profile override.":"Matching process: "+(live.ContainsKey(i)?"found":"not seen")+
                "\r\nWindow: "+Live.State(snapshot)+
                "\r\nDesktop folder has data: "+Profiles.Evidence(p.Data(i))+"\r\nCodex folder has data: "+Profiles.Evidence(p.Home(i))+
                "\r\nAccount checked by you on this version: "+p.IsChecked(i,board.Version));
            using(var f=Dialog("Orbit  |  Details",558,395)){
                f.Controls.Add(new Label{Text=report,Location=new Point(22,18),Size=new Size(514,203),Font=new Font("Consolas",14,FontStyle.Regular,GraphicsUnit.Pixel)});
                f.Controls.Add(new Label{Text="These are observations from the most recent refresh. Folder activity does not prove session isolation. Background only means a process was seen without a visible window. Try Reopen window first. Direct launch uses the installed executable if package launch fails.",Location=new Point(22,220),Size=new Size(514,103),ForeColor=Board.Soft});
                Btn(f,"Copy report",20,337,133,DialogResult.None).Click+=delegate{Copy(report);};
                if(!def)Btn(f,"Direct launch",168,337,148,DialogResult.OK);
                f.CancelButton=Btn(f,"Close",431,337,105,DialogResult.Cancel);
                f.Scale(new SizeF(factor,factor));
                return f.ShowDialog(this)==DialogResult.OK;
            }
        }
    }
}
