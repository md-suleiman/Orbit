using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("Orbit")]
[assembly: AssemblyProduct("Orbit")]
[assembly: AssemblyDescription("Windows launcher and project checkpoints for local Codex work")]
[assembly: AssemblyVersion("2.0.1.0")]
[assembly: AssemblyFileVersion("2.0.1.0")]

namespace Orbit {
    sealed partial class Desktop {
        readonly Timer progressTimer=new Timer{Interval=20000};
        bool scanBusy;

        void StartProgressTimer(){
            progressTimer.Tick+=delegate{if(!board.Busy)RefreshProgress();};
            progressTimer.Start();
            RefreshProgress();
        }
        async void RefreshProgress(){
            if(closing||scanBusy)return;
            board.Tracking=false;
            board.ScanStatus="Project chat keeps a local conversation for all five profiles.";
            string folder=p.Folder;
            if(String.IsNullOrEmpty(folder)){Invalidate();return;}
            scanBusy=true;
            try{
                var snapshot=new Profiles(Directory.GetParent(p.Root).FullName){Folder=folder};
                var result=await Task.Run(delegate{
                    var log=new ProjectLog(snapshot);
                    if(!log.Enabled())return null;
                    var tracker=new Checkpoints(snapshot,log);
                    return tracker.Capture();
                });
                if(!closing&&folder==p.Folder&&result!=null&&result.Goal.Length>0){
                    board.Tracking=result.Tracking;
                    board.ScanStatus=result.Summary+"   /   Task saved";
                }
            }catch(Exception){
                if(!closing&&folder==p.Folder)board.ScanStatus="Scan unavailable. Check the folder in Desktop handoff.";
            }finally{
                scanBusy=false;
                if(!closing){
                    Invalidate();
                    if(folder!=p.Folder)RefreshProgress();
                }
            }
        }

        bool RecoveryDialog(){
            var log=new ProjectLog(p);
            if(!log.Enabled()){
                var answer=MessageBox.Show(this,"Enable checkpoints for this project?\r\n\r\n"+p.Folder+
                    "\r\n\r\nOrbit creates .orbit-local with a Git ignore rule. Anyone with folder access can read agent notes. Your original task and file index are saved separately under your Windows user."+
                    "\r\n\r\nUse a trusted folder approved for every participating account. Backups and sync can copy local files. Keep secrets out of the task and notes.",
                    "Orbit  |  Enable checkpoints",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
                if(answer!=DialogResult.Yes)return false;
                log.Enable();
            }
            var tracker=new Checkpoints(p,log);
            var state=tracker.Load();
            int slot=p.Selected;
            using(var f=Dialog("Orbit  |  Desktop handoff",784,624)){
                Caption(f,"CONTINUE PROJECT     /     PROFILE "+(slot+1)+"     /     "+p.Names[slot],22,10,739,28,Board.Mint);
                Caption(f,p.Folder,22,38,739,23,Board.Soft);
                Caption(f,"Original task",22,76,315,22,Board.White);
                Caption(f,"Recent progress",412,76,346,22,Board.White);
                var goal=TextArea(f,107,223,false);
                goal.Location=new Point(22,107);goal.Width=368;
                goal.MaxLength=Checkpoints.MaxGoal;goal.Text=state.Goal;
                goal.AccessibleName="Original task";
                var recent=TextArea(f,107,223,true);
                recent.Location=new Point(412,107);recent.Width=350;
                recent.AccessibleName="Recent file changes and agent notes";
                var watch=new CheckBox{Location=new Point(22,341),Size=new Size(738,28),
                    Text="Track file names, sizes and modification times every 20 seconds while Orbit is open",
                    ForeColor=Board.White,Checked=state.Goal.Length==0||state.Tracking};
                f.Controls.Add(watch);
                Caption(f,"The task and index stay in your Windows profile. Notes in .orbit-local are visible to anyone with project access.",
                    22,371,740,42,Board.Soft);
                Caption(f,"1    Paste the original request here, even if the first agent stopped without a note.",22,422,740,24,Board.White);
                Caption(f,"2    Preview the prompt, then copy it and open the selected profile.",22,447,740,24,Board.White);
                Caption(f,"3    In Codex, confirm the account and open this same folder. Paste, review and send.",22,472,740,24,Board.White);
                var status=Caption(f,"",22,504,739,40,Board.Mint);
                var close=Btn(f,"Close",22,564,95,DialogResult.Cancel);
                var refresh=Btn(f,"Refresh",127,564,105,DialogResult.None);
                var save=Btn(f,"Save task",445,564,123,DialogResult.None);
                var preview=Btn(f,"Preview prompt",578,564,184,DialogResult.None);
                preview.BackColor=Board.Mint;preview.ForeColor=Board.Bg;
                f.CancelButton=close;
                bool working=false,open=false;
                string original=goal.Text;
                bool initialTracking=watch.Checked;
                Action render=delegate{
                    string notes=log.Preview();
                    string entries=String.Join("\r\n\r\n",state.History.ToArray());
                    if(entries.Length>12000)entries=entries.Substring(0,12000);
                    if(notes.Length>64000)notes=notes.Substring(0,64000);
                    recent.Text=(entries.Length==0?"No file scans yet.":entries)+
                        "\r\n\r\nAGENT AND MANUAL NOTES\r\n\r\n"+(notes.Length==0?"No notes yet. You can still continue.":notes);
                    recent.Select(0,0);recent.ScrollToCaret();
                    status.Text=state.Goal.Length==0?"Save once. You can return to this folder after a restart.":state.Summary;
                };
                Func<bool,bool,Task> update=async delegate(bool persist,bool showPrompt){
                    if(working)return;
                    working=true;
                    save.Enabled=goal.Enabled=watch.Enabled=preview.Enabled=refresh.Enabled=close.Enabled=false;
                    status.ForeColor=Board.Mint;status.Text="Checking the project folder...";
                    try{
                        string task=goal.Text;
                        bool enabled=watch.Checked;
                        if(persist){
                            if(original.Length>0 && task!=original &&
                               MessageBox.Show(f,"Replace the saved task? Earlier notes and file observations will remain.",
                               "Update task",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){
                                status.Text="Your saved task is unchanged.";return;
                            }
                            state=await Task.Run(()=>tracker.Save(task,enabled));
                            original=task;initialTracking=enabled;
                        }
                        try{
                            state=await Task.Run(()=>tracker.Capture());
                            render();
                        }catch(Exception){
                            status.ForeColor=Board.Amber;
                            status.Text="Scan unavailable. The last saved task is intact. Pause tracking or check the folder.";
                            if(!showPrompt||MessageBox.Show(f,"The latest scan failed. Use the saved task and previous observations? The agent will check the current files.",
                                "Continue without a fresh scan",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                        }
                        if(showPrompt){
                            string value=tracker.ContinuePrompt(slot);
                            var choice=PreviewRecovery(value);
                            if(choice==DialogResult.Cancel){status.Text="Task saved. Nothing copied.";return;}
                            Clipboard.SetText(value);
                            if(choice==DialogResult.Yes){open=true;f.Close();}
                            else status.Text="Copied. Review the account and local folder before sending in Codex.";
                        }else if(persist && status.ForeColor!=Board.Amber)status.Text="Task saved.  "+state.Summary;
                    }catch(Exception e){
                        status.ForeColor=Board.Amber;
                        status.Text=Program.Explain(e);
                    }finally{
                        working=false;
                        if(!f.IsDisposed)save.Enabled=goal.Enabled=watch.Enabled=preview.Enabled=refresh.Enabled=close.Enabled=true;
                    }
                };
                save.Click+=async delegate{await update(true,false);};
                refresh.Click+=async delegate{await update(false,false);};
                preview.Click+=async delegate{await update(true,true);};
                f.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                    if(open)return;
                    if(working){e.Cancel=true;return;}
                    if((goal.Text!=original||watch.Checked!=initialTracking)&&MessageBox.Show(f,
                        "Discard unsaved changes to the task or tracking setting?","Orbit",MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)e.Cancel=true;
                };
                f.Scale(new SizeF(factor,factor));
                f.Shown+=delegate{goal.Focus();};
                render();
                f.ShowDialog(this);
                return open;
            }
        }

        DialogResult PreviewRecovery(string text){
            using(var f=Dialog("Orbit  |  Prompt preview",730,539)){
                Caption(f,"REVIEW BEFORE COPYING     /     "+p.Names[p.Selected],20,12,690,30,Board.Mint);
                Caption(f,"The prompt includes the task and recent file names. Only share approved content. Clipboard history may retain a copy.",20,47,690,46,Board.Soft);
                var box=TextArea(f,100,350,true);
                box.AccessibleName="Prompt preview";
                box.Text=text;box.Select(0,0);
                f.CancelButton=Btn(f,"Back",20,480,100,DialogResult.Cancel);
                Btn(f,"Copy only",393,480,120,DialogResult.OK);
                var launch=Btn(f,"Copy and open",525,480,185,DialogResult.Yes);
                launch.BackColor=Board.Mint;launch.ForeColor=Board.Bg;
                f.Scale(new SizeF(factor,factor));
                return f.ShowDialog(this);
            }
        }
    }
}
