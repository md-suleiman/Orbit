using System;
using System.Drawing;
using System.Windows.Forms;

namespace Orbit {
    sealed partial class Desktop {
        static Label Caption(Form f,string title,int x,int y,int w,int h,Color color){
            var label=new Label{Text=title,Location=new Point(x,y),Size=new Size(w,h),ForeColor=color,
                UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
            f.Controls.Add(label);
            return label;
        }
        static TextBox TextArea(Form f,int y,int h,bool reading){
            var t=new TextBox{Multiline=true,AcceptsReturn=true,ReadOnly=reading,ScrollBars=ScrollBars.Vertical,
                Location=new Point(20,y),Size=new Size(690,h),MaxLength=reading?150000:ProjectLog.MaxNote,
                BorderStyle=BorderStyle.FixedSingle,BackColor=Board.Bg,ForeColor=Board.White};
            f.Controls.Add(t);
            return t;
        }
        void ProjectThread(){
            var log=new ProjectLog(p);
            int slot=p.Selected;
            if(!log.Enabled()){
                string info="Create a shared local thread here?\r\n\r\n"+log.DirectoryPath+
                    "\r\n\r\nAnyone with folder access can read the plain-text updates. Use this only if every participating workspace may access the project and notes."+
                    "\r\n\r\nOrbit creates a Git ignore rule for new files. Sync, backups, forced adds or other tools can still copy them. No chats or credentials are imported."+
                    "\r\n\r\nChoose No to keep using a temporary Handoff note instead.";
                if(MessageBox.Show(this,info,"Enable project thread",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                log.Enable();
            }
            using(var f=Dialog("Orbit  |  Project thread",730,552)){
                Caption(f,"PROJECT THREAD     /     SLOT "+(slot+1)+"     /     "+p.Names[slot],20,11,570,25,Board.Mint);
                Caption(f,log.DirectoryPath,20,36,580,26,Board.Soft);
                Button reload=Btn(f,"Refresh",608,18,102,DialogResult.None);
                Caption(f,"Newest updates first. All profiles using this folder can read these notes.",20,66,690,24,Board.White);
                TextBox view=TextArea(f,94,183,true);
                Caption(f,"Optional manual update     /     Leave out secrets and private workspace details.",20,284,690,25,Board.Soft);
                TextBox entry=TextArea(f,313,78,false);
                Caption(f,"Paste a copied prompt into a Codex chat opened in this exact folder. Review it before sending.",20,402,690,23,Board.Soft);
                Caption(f,"Save progress asks the current chat for an update. Continue reads updates in another chat.",20,426,690,22,Board.Soft);
                var save=Btn(f,"Copy save prompt",20,459,160,DialogResult.None);
                var resume=Btn(f,"Copy continue prompt",190,459,192,DialogResult.None);
                var add=Btn(f,"Add update",392,459,145,DialogResult.None);
                add.BackColor=Board.Mint;add.ForeColor=Board.Bg;
                f.CancelButton=Btn(f,"Close",608,459,102,DialogResult.Cancel);
                var state=Caption(f,"",20,506,690,30,Board.Mint);
                Action refresh=delegate{
                    string preview=log.Preview();
                    view.Text=preview.Length==0?
                        "No updates yet. Type a short summary below and choose Add update, or use Copy save prompt in the first chat. Then click Refresh.":preview;
                    view.Select(0,0);view.ScrollToCaret();
                    state.Text="Local notes only. No messages are sent automatically.";
                };
                Action<Action> guard=delegate(Action work){
                    try{work();}
                    catch(Exception e){
                        state.Text="Check the project folder and try again.";
                        MessageBox.Show(f,Program.Explain(e),"Orbit",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }
                };
                Action<bool> prompt=delegate(bool isContinue){
                    if(!String.IsNullOrWhiteSpace(entry.Text)){
                        state.Text="Use Add update first or clear your draft before copying a prompt.";
                        entry.Focus();return;
                    }
                    if(isContinue&&log.Preview().Length==0){
                        state.Text="Add an update here or save a checkpoint from the first chat before continuing.";
                        return;
                    }
                    Clipboard.SetText(log.Prompt(isContinue,slot));
                    state.Text=isContinue?"Copied. Paste in the next local chat and add your task before sending.":
                        "Copied. Paste in the current chat, then refresh after it writes an update.";
                };
                reload.Click+=delegate{guard(refresh);};
                save.Click+=delegate{guard(delegate{prompt(false);});};
                resume.Click+=delegate{guard(delegate{prompt(true);});};
                add.Click+=delegate{guard(delegate{
                    log.Add(entry.Text,slot);entry.Clear();refresh();
                    state.Text="Update saved locally. Open this project in the next profile to continue.";
                });};
                f.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                    if(!String.IsNullOrWhiteSpace(entry.Text)&&MessageBox.Show(f,"Discard your unsaved update?",
                        "Orbit",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)
                        e.Cancel=true;
                };
                f.Scale(new SizeF(factor,factor));
                f.Shown+=delegate{entry.Focus();};
                refresh();f.ShowDialog(this);
                Status("Project thread is available for this folder.","Use the same local folder in another profile. Confirm its account before sending the prompt.");
            }
        }
    }
}
