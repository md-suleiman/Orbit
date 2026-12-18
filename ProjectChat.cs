using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Diagnostics;

namespace Orbit {
    sealed partial class Desktop {
        void SelectProject(string path){
            var probe=new Profiles(Directory.GetParent(p.Root).FullName){Folder=path};
            new ProjectLog(probe);
            p.Folder=path;p.Save();options.Remember(path);options.Save(p);
            board.ScanStatus="Project chat keeps your task and replies together.";board.Tracking=false;
            RefreshProgress();
        }
        bool NewProject(){
            using(var f=Dialog("Orbit  |  New shared project",664,364)){
                Caption(f,"NEW PROJECT",22,14,603,27,Board.Mint);
                Caption(f,"Project name",22,57,594,25,Board.White);
                var name=new TextBox{Location=new Point(23,87),Width=608,MaxLength=80,BackColor=Board.Bg,ForeColor=Board.White,AccessibleName="Project name"};
                f.Controls.Add(name);
                string parent=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                var root=Caption(f,parent,22,133,453,38,Board.Soft);
                Btn(f,"Choose parent",492,134,143,DialogResult.None).Click+=delegate{
                    using(var picker=new FolderBrowserDialog{Description="Where should Orbit create the project?",SelectedPath=parent}){
                        if(picker.ShowDialog(f)==DialogResult.OK)root.Text=parent=picker.SelectedPath;
                    }
                };
                Caption(f,"All five profiles can use this folder. Orbit keeps the conversation under your Windows account. Project notes in .orbit-local are readable by anyone with folder access. Choose a trusted folder outside cloud sync for private work.",22,186,609,92,Board.White);
                f.CancelButton=Btn(f,"Cancel",320,301,121,DialogResult.Cancel);
                var create=Btn(f,"Create project",452,301,182,DialogResult.None);
                create.BackColor=Board.Mint;create.ForeColor=Board.Bg;f.AcceptButton=create;
                create.Click+=delegate{
                    try{
                        string dest=Conversation.CreateFolder(parent,name.Text);
                        SelectProject(dest);new ProjectLog(p).Enable();f.DialogResult=DialogResult.OK;
                    }catch(Exception e){MessageBox.Show(f,Program.Explain(e),"Orbit");}
                };
                f.Scale(new SizeF(factor,factor));return f.ShowDialog(this)==DialogResult.OK;
            }
        }
        void Recent(){
            using(var f=Dialog("Orbit  |  Recent projects",714,394)){
                Caption(f,"RECENT PROJECTS",20,13,664,30,Board.Mint);
                var list=new ListBox{BackColor=Board.Bg,ForeColor=Board.White,Location=new Point(20,57),Size=new Size(671,250),BorderStyle=BorderStyle.FixedSingle,HorizontalScrollbar=true};
                f.Controls.Add(list);
                foreach(var s in options.Recent)list.Items.Add(s);
                if(list.Items.Count>0)list.SelectedIndex=0;
                else Caption(f,"Choose New project or Open folder to add your first project.",23,310,430,64,Board.White);
                f.CancelButton=Btn(f,"Cancel",459,330,105,DialogResult.Cancel);
                var b=Btn(f,"Select",575,330,116,DialogResult.OK);b.Enabled=list.Items.Count>0;f.AcceptButton=b;
                list.DoubleClick+=delegate{if(list.SelectedIndex>=0)f.DialogResult=DialogResult.OK;};
                f.Scale(new SizeF(factor,factor));
                if(f.ShowDialog(this)==DialogResult.OK&&list.SelectedIndex>=0)SelectProject((string)list.SelectedItem);
            }
        }
        void OpenStudio(){
            if(String.IsNullOrWhiteSpace(p.Folder)){if(!NewProject())return;}
            var log=new ProjectLog(p);
            if(!log.Enabled()){
                if(MessageBox.Show(this,"Use this project with authorized profiles?\r\n\r\n"+p.Folder+"\r\n\r\nOrbit creates .orbit-local for project notes. Anyone with folder access can read those notes. Only send work and chat history you can share with the selected workspace. No private ChatGPT chats are imported.",
                    "Orbit  |  Enable project chat",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                log.Enable();
            }
            var tracker=new Checkpoints(p,log);var chat=new Conversation(p,log);
            string folder=p.Folder;
            using(var f=Dialog("Orbit  |  "+Path.GetFileName(folder)+"  ·  Project chat",860,636)){
                Caption(f,"PROJECT CHAT    /    "+Path.GetFileName(folder),23,11,480,32,Board.Mint);
                Caption(f,folder,23,43,800,25,Board.Soft);
                var choose=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Location=new Point(541,15),Width=295,AccessibleName="Active Codex profile"};
                for(int i=0;i<Profiles.Count;i++)choose.Items.Add((i+1)+"   /   "+p.Names[i]);
                choose.SelectedIndex=p.Selected;f.Controls.Add(choose);
                var timeline=TextArea(f,79,300,true);timeline.Width=816;timeline.MaxLength=8000000;timeline.AccessibleName="Shared conversation";
                var status=Caption(f,"",22,384,815,47,Board.Mint);
                var draft=TextArea(f,436,90,false);draft.Width=816;draft.MaxLength=32000;draft.AccessibleName="Message or original task";
                var leave=Btn(f,"Close",20,566,92,DialogResult.Cancel);
                var connect=Btn(f,"Settings",122,566,100,DialogResult.None);
                var desktop=Btn(f,"Desktop handoff",232,566,162,DialogResult.None);
                var stop=Btn(f,"Stop",404,566,80,DialogResult.None);stop.Enabled=false;
                var resume=Btn(f,"Continue",493,566,137,DialogResult.None);
                var send=Btn(f,"Review & send",640,566,196,DialogResult.None);
                send.BackColor=Board.Mint;send.ForeColor=Board.Bg;
                f.CancelButton=leave;
                var state=tracker.Load();
                CancellationTokenSource active=null;
                bool running=false,approved=false,discard=false;
                string intro="Type your task below. To pick up unfinished work later, choose a profile above and select Continue.";
                string lastStatus="";
                Func<string> history=delegate{
                    var b=new StringBuilder();
                    if(state.Goal!=""&&(chat.Rows.Count==0||chat.Rows[0].Body!=state.Goal))b.AppendLine("SAVED TASK").AppendLine(state.Goal).AppendLine();
                    foreach(var row in chat.Rows)
                        b.AppendLine(row.Who+"     /     Profile "+(row.Slot+1)+"     ·     "+row.Stamp).AppendLine(row.Body).AppendLine();
                    if(b.Length==0)b.AppendLine("Your shared project conversation").AppendLine().AppendLine("1   Pick an authorized profile.").AppendLine("2   Write your task below and review the destination before sending.").AppendLine("3   If work stops, select another profile and click Continue.").AppendLine().AppendLine("Each turn checks the same folder. The recent conversation travels with your task.").AppendLine("For an existing desktop chat, use Desktop handoff and paste the original request there.");
                    return b.ToString();
                };
                Action<string> render=delta=>{
                    timeline.Text=history()+delta;timeline.SelectionStart=timeline.TextLength;timeline.ScrollToCaret();
                };
                Action controls=delegate{
                    leave.Enabled=choose.Enabled=desktop.Enabled=connect.Enabled=draft.Enabled=send.Enabled=!running;
                    resume.Enabled=!running&&state.Goal!="";stop.Enabled=running;
                };
                Action chooseProfile=delegate{
                    p.Selected=choose.SelectedIndex;p.Save();ShowSelection();
                    status.ForeColor=Board.Mint;status.Text=board.Stats[p.Selected].Compact+"    /    "+(p.Selected==0?"Current default Codex login. ":"Separate Codex profile. ")+intro;
                };
                choose.SelectedIndexChanged+=delegate{chooseProfile();};
                connect.Click+=async delegate{
                    running=true;controls();stop.Enabled=false;
                    try{await StopPoll();Settings();}
                    catch(Exception e){MessageBox.Show(f,Program.Explain(e));}
                    finally{running=false;controls();}
                };
                desktop.Click+=async delegate{
                    if(draft.Text.Trim().Length>0&&state.Goal==""){MessageBox.Show(f,"Paste your original task into Desktop handoff. Your unsent draft stays here.");}
                    running=true;controls();stop.Enabled=false;
                    try{if(RecoveryDialog())await Inspect(true,false);state=tracker.Load();render("");}
                    catch(Exception e){MessageBox.Show(f,Program.Explain(e),"Orbit");}
                    finally{running=false;controls();}
                };
                stop.Click+=delegate{if(active!=null){active.Cancel();stop.Enabled=false;status.Text="Stopping this Codex turn…";}};
                Action<string> problem=message=>{status.ForeColor=Board.Amber;status.Text=message;};
                Func<bool,Task> submit=async delegate(bool continuation){
                    if(running)return;
                    if(connecting||cliLogin!=null){problem("Finish the browser sign-in first.");return;}
                    if(choose.SelectedIndex==0&&options.Recovery){problem("Verify or restore the pending default login in Switch login first.");return;}
                    string question=draft.Text.Trim();
                    if(question==""&&!continuation){draft.Focus();problem("Enter a task or question first.");return;}
                    if(continuation)question="Continue the latest unfinished request. Verify current files and changes first. Do not repeat completed work."+(question==""?"":"\r\n"+question);
                    int slot=choose.SelectedIndex;
                    running=true;approved=false;active=new CancellationTokenSource();controls();
                    var token=active.Token;status.ForeColor=Board.Mint;
                    CodexBridge rpc=null;
                    Func<Task> runTurn=async delegate{
                        await StopPoll();token.ThrowIfCancellationRequested();
                        status.Text="Saving the task and checking the current files…";
                        if(state.Goal=="")state=await Task.Run(()=>tracker.Save(question,true));
                        state=await Task.Run(()=>tracker.Capture());
                        string payload=chat.Compose(tracker,slot,question);
                        token.ThrowIfCancellationRequested();
                        status.Text="Checking the destination account through Codex…";
                        string exe=await Executable();string home=CodexBridge.Home(p,slot);
                        if(!Directory.Exists(home))throw new Notice("Connect this profile first using Settings › Save + connect.");
                        if(slot>0)Profiles.NotLink(p.Slot(slot));
                        rpc=new CodexBridge(exe,home);
                        {
                            var snapshot=await rpc.Inspect(token);Record(slot,snapshot);
                            if(snapshot.Email=="")throw new Notice("Codex did not return an identifiable ChatGPT login. Use Settings › Save + connect.");
                            if(snapshot.Blocked)throw new Notice("Usage is restricted for this account. Wait for availability or choose an authorized workspace.");
                            token.ThrowIfCancellationRequested();
                            if(!ApproveMessage(payload,snapshot,slot,f)){status.Text="Nothing sent. Your task is saved and the draft is still here.";return;}
                            await rpc.Recheck(snapshot,token);
                            if(!Profiles.Equal(p.Folder,folder)||log.ProjectId()=="")throw new Notice("Reopen the project and try again.");
                            chat.Add("You",question,slot);approved=true;draft.Clear();render("");
                            status.Text="Working in this project with "+p.Names[slot]+". You can stop and resume later.";
                            var clock=Stopwatch.StartNew();
                            await rpc.Run(folder,payload,token,delta=>{
                                if(clock.ElapsedMilliseconds<150)return;
                                clock.Restart();
                                f.BeginInvoke(new Action(delegate{if(running&&approved)render("Codex    /    Working…\r\n"+delta);}));
                            },text=>f.Invoke(new Action(delegate{chat.Add("Codex",text,slot);render("");})));
                            lastStatus="Completed. Ask a follow-up or select another profile to continue.";
                        }
                    };
                    try{
                        try{await runTurn();}
                        catch(Exception e){
                            lastStatus=e is OperationCanceledException?"Stopped. Check the project files before continuing.":Program.Explain(e);
                            if(approved)try{chat.Add("Orbit",lastStatus,slot);}catch{lastStatus+=" Chat checkpoint unavailable.";}
                            problem(lastStatus);
                        }
                        if(rpc!=null)await Task.Run(()=>rpc.Dispose());
                        if(approved){
                            try{state=await Task.Run(()=>tracker.Capture());}catch{lastStatus+=" Scan unavailable.";}
                            status.Text=lastStatus;
                        }
                    }finally{
                        active.Dispose();active=null;approved=running=false;controls();render("");if(lastStatus.StartsWith("Usage limit",StringComparison.Ordinal))choose.Focus();else draft.Focus();
                    }
                };
                send.Click+=async delegate{await submit(false);};resume.Click+=async delegate{await submit(true);};
                draft.KeyDown+=async delegate(object sender,KeyEventArgs key){if(key.Control&&key.KeyCode==Keys.Enter){key.SuppressKeyPress=true;await submit(false);}};
                f.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                    if(running){e.Cancel=true;problem("Wait for this turn to finish or press Stop before closing.");return;}
                    if(draft.Text.Trim().Length!=0&&!discard){
                        discard=MessageBox.Show(f,"Discard the text still in the input box? Saved tasks and sent messages will stay here.","Orbit",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;e.Cancel=!discard;
                    }
                };
                f.Scale(new SizeF(factor,factor));f.Shown+=delegate{draft.Focus();render("");};
                controls();chooseProfile();f.ShowDialog(this);
            }
            RefreshProgress();
        }
        bool ApproveMessage(string text,Usage u,int slot,Form owner){
            using(var f=Dialog("Orbit  |  Review project access",810,587)){
                Caption(f,"SEND TO PROFILE "+(slot+1)+"    /    "+p.Names[slot],21,10,762,24,Board.Mint);
                Caption(f,u.Account,21,38,765,42,Board.White);
                Caption(f,"Check the actual account and workspace above. Codex will receive this text and may read and edit the selected project. Share only authorized work. This consumes usage.",21,87,766,58,Board.Amber);
                var box=TextArea(f,154,350,true);box.Width=769;box.Text=text;box.Select(0,0);
                f.CancelButton=Btn(f,"Back",21,528,100,DialogResult.Cancel);
                Btn(f,"Send to Codex",591,528,198,DialogResult.OK);
                f.Scale(new SizeF(factor,factor));return f.ShowDialog(owner)==DialogResult.OK;
            }
        }
    }
}
