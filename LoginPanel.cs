using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Security.Principal;
using CodexSwitcher;

namespace Orbit {
    sealed partial class Desktop {
        void ManageLogins(){
            if(polling||connecting||cliLogin!=null)throw new Notice("Finish the Codex sign-in or wait for the current usage check. Turn off background checks in Settings before switching if needed.");
            if(MessageBox.Show(this,"Open your local sign-in vault? This uses Windows encryption for your user. It can open saved entries from the earlier Codex Switcher preview. Only save your own authorized logins. The official app may still require sign-in or 2FA.\r\n\r\nFinish your work and quit all Codex, ChatGPT and editor processes before saving, switching or restoring. Never share the vault.",
                "Orbit  |  Experimental login switch",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            bool first;
            using(var gate=new Mutex(true,@"Global\CodexSwitcher_"+WindowsIdentity.GetCurrent().User.Value,out first)){
                if(!first)throw new Notice("Close the earlier Codex Switcher first.");
                var engine=new Engine(new WindowsHost());
                using(var f=Dialog("Orbit  |  Default Codex login",734,477)){
                    Caption(f,"SAVED SIGN-INS     /     WINDOWS ENCRYPTION",22,13,670,27,Board.Mint);
                    Caption(f,"Only the default Codex login changes. Separate profile folders stay intact. Select the exact account and workspace. A saved file cannot guarantee an active session.",22,45,685,49,Board.White);
                    var list=new ListBox{BackColor=Board.Bg,ForeColor=Board.White,Location=new Point(22,105),Size=new Size(688,150),BorderStyle=BorderStyle.FixedSingle,IntegralHeight=false};
                    f.Controls.Add(list);
                    var status=Caption(f,"",22,264,683,60,Board.Amber);
                    var save=Btn(f,"Save current",22,335,145,DialogResult.None);
                    var swap=Btn(f,"Switch",179,335,121,DialogResult.None);
                    var verify=Btn(f,"I verified the login",312,335,178,DialogResult.None);
                    var restore=Btn(f,"Restore previous",502,335,208,DialogResult.None);
                    var forget=Btn(f,"Forget saved login",22,405,170,DialogResult.None);
                    var launch=Btn(f,"Open ChatGPT",204,405,160,DialogResult.None);
                    f.CancelButton=Btn(f,"Done",588,405,122,DialogResult.Cancel);
                    Func<Profile> selected=delegate{
                        if(list.SelectedIndex<0)throw new Notice("Choose a saved sign-in first.");
                        return engine.Data.Profiles[list.SelectedIndex];
                    };
                    Action refresh=delegate{
                        int n=list.SelectedIndex;
                        list.Items.Clear();var data=engine.Data;bool pending=data.PendingProfileId.Length!=0;
                        foreach(var item in data.Profiles)list.Items.Add(item.Label+"     /     "+item.Email+(item.Id==data.PendingProfileId?"     •  awaiting check":""));
                        if(pending)list.SelectedIndex=data.Profiles.FindIndex(x=>x.Id==data.PendingProfileId);
                        else if(list.Items.Count>0)list.SelectedIndex=Math.Min(list.Items.Count-1,Math.Max(n,0));
                        status.Text=pending?"Check the account AND workspace in ChatGPT. Wrong login or a login screen? Quit ChatGPT and choose Restore previous. Recovery stays saved if you close Orbit.":
                            "Sign in through ChatGPT, quit it, then save each login with a workspace label. Save the current login before switching.";
                        swap.Enabled=forget.Enabled=!pending&&list.Items.Count>0;save.Enabled=!pending;
                        restore.Enabled=verify.Enabled=pending;list.Enabled=!pending;
                    };
                    Action<Action> guard=delegate(Action a){
                        try{a();}catch(Exception e){MessageBox.Show(f,Program.Explain(e),"Orbit  |  Saved logins",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                        finally{refresh();board.Stats[0]=new Usage();Invalidate();}
                    };
                    Func<string,bool> yes=text=>MessageBox.Show(f,text,"Orbit  |  Confirm",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
                    save.Click+=delegate{guard(delegate{
                        using(var label=Dialog("Save a login",480,180)){
                            Caption(label,"Name this sign-in, including its workspace. A matching login will be refreshed in the encrypted vault.",18,13,440,50,Board.White);
                            var value=new TextBox{Location=new Point(19,77),Width=440,MaxLength=28,BackColor=Board.Bg,ForeColor=Board.White};
                            label.Controls.Add(value);
                            label.CancelButton=Btn(label,"Cancel",215,120,105,DialogResult.Cancel);
                            label.AcceptButton=Btn(label,"Save login",330,120,130,DialogResult.OK);
                            label.Scale(new SizeF(factor,factor));
                            if(label.ShowDialog(f)==DialogResult.OK)engine.Capture(value.Text);
                        }
                    });};
                    swap.Click+=delegate{guard(delegate{
                        var target=selected();
                        if(yes("Replace the default Codex sign-in with "+target.Label+"? Orbit saves recovery first, then opens ChatGPT. Other clients using the default file can see the new login."))engine.Switch(target.Id);
                    });};
                    verify.Click+=delegate{guard(delegate{
                        if(yes("Have you verified "+selected().Label+" in the actual app, including its workspace, and confirmed a request works? This clears the pending recovery snapshot."))engine.Confirm();
                    });};
                    restore.Click+=delegate{guard(delegate{
                        if(yes("Restore the sign-in saved just before this switch? Close the app first."))engine.Rollback();
                    });};
                    forget.Click+=delegate{guard(delegate{
                        var target=selected();if(yes("Remove "+target.Label+" from the vault? This does not sign out or revoke the login."))engine.Forget(target.Id);
                    });};
                    launch.Click+=delegate{guard(engine.Launch);};
                    refresh();f.Scale(new SizeF(factor,factor));f.ShowDialog(this);
                }
            }
            Status("Default login mode. Verify the active account before sending.","Select profile 1 in Project chat to use the current default Codex login.");
        }
    }
}
