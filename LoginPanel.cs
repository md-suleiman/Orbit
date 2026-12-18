using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Security.Principal;
using CodexSwitcher;

namespace Orbit {
    sealed partial class Desktop {
        void OpenVault(){
            if(polling||connecting||cliLogin!=null)throw new Notice("Finish the current Codex connection before switching.");
            p.Selected=0;p.Save();ShowSelection();
            bool connect=false;
            bool first;
            using(var gate=new Mutex(true,@"Global\CodexSwitcher_"+WindowsIdentity.GetCurrent().User.Value,out first)){
                if(!first)throw new Notice("Close the earlier Codex Switcher first.");
                var engine=new Engine(new WindowsHost());
                using(var f=Dialog("Orbit  |  Default Codex login",734,502)){
                    Caption(f,"DEFAULT CODEX LOGIN     /     WINDOWS ENCRYPTION     /     EXPERIMENTAL",22,13,670,27,Board.Mint);
                    Caption(f,"Finish work and quit ChatGPT, Codex and editors before saving or switching. Only save your own authorized logins. The desktop app can still require sign-in or 2FA.",22,45,685,49,Board.White);
                    var list=new ListBox{BackColor=Board.Bg,ForeColor=Board.White,Location=new Point(22,105),Size=new Size(688,150),BorderStyle=BorderStyle.FixedSingle,IntegralHeight=false,HorizontalScrollbar=true};
                    f.Controls.Add(list);
                    var status=Caption(f,"",22,262,683,75,Board.Amber);
                    var save=Btn(f,"Save current",22,346,145,DialogResult.None);
                    var swap=Btn(f,"Switch",179,346,121,DialogResult.None);
                    var verify=Btn(f,"I verified the login",312,346,178,DialogResult.None);
                    var restore=Btn(f,"Restore previous",502,346,208,DialogResult.None);
                    var forget=Btn(f,"Forget saved login",22,425,170,DialogResult.None);
                    var launch=Btn(f,"Open ChatGPT",204,425,160,DialogResult.None);
                    var browser=Btn(f,"Browser sign-in",376,425,186,DialogResult.None);
                    f.CancelButton=Btn(f,"Done",588,425,122,DialogResult.Cancel);
                    Func<Profile> selected=delegate{
                        if(list.SelectedIndex<0)throw new Notice("Choose a saved sign-in first.");
                        return engine.Data.Profiles[list.SelectedIndex];
                    };
                    string active="";
                    Action buttons=delegate{
                        var data=engine.Data;bool pending=data.PendingProfileId.Length!=0;
                        bool choice=list.SelectedIndex>=0&&list.SelectedIndex<data.Profiles.Count;
                        bool matching=choice&&data.Profiles[list.SelectedIndex].Id==active;
                        swap.Enabled=!pending&&choice&&!matching&&active!="";
                        swap.Text=matching&&!pending?"Current":"Switch";
                        forget.Enabled=!pending&&choice;
                        browser.Enabled=save.Enabled=!pending;
                        restore.Enabled=pending;verify.Enabled=pending&&matching;list.Enabled=!pending;
                    };
                    list.SelectedIndexChanged+=delegate{buttons();};
                    Action refresh=delegate{
                        int n=list.SelectedIndex;
                        list.Items.Clear();var data=engine.Data;bool pending=data.PendingProfileId.Length!=0;
                        active="";string issue="";
                        try{var found=engine.SelectedCurrent();if(found!=null)active=found.Id;}
                        catch(Exception e){issue=Program.Explain(e);}
                        foreach(var item in data.Profiles)list.Items.Add(item.Label+"     /     "+item.Email+(item.Id==active?"     •  current file":"")+(item.Id==data.PendingProfileId?"     •  awaiting check":""));
                        if(pending)list.SelectedIndex=data.Profiles.FindIndex(x=>x.Id==data.PendingProfileId);
                        else if(list.Items.Count>0)list.SelectedIndex=Math.Min(list.Items.Count-1,Math.Max(n,0));
                        status.Text=pending?"Verify the exact account and workspace in ChatGPT first. If you see the wrong login or a sign-in screen, quit ChatGPT and choose Restore previous. Recovery stays saved when you close Orbit.":
                            issue!=""?issue:active==""?"Choose Save current to keep the default Codex login before switching. If you have no file login, choose Browser sign-in, finish in your browser, then reopen Switch login.":
                            "Current file matches "+data.Profiles.Find(x=>x.Id==active).Label+". Select another saved row to switch. To add an account, use Browser sign-in and then Save current. Separate windows keep their own logins.";
                        buttons();
                        if(options.Recovery!=pending){options.Recovery=pending;options.Save(p);}
                    };
                    Action<Action> guard=delegate(Action a){
                        try{a();}catch(Exception e){MessageBox.Show(f,Program.Explain(e),"Orbit  |  Saved logins",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                        finally{
                            try{refresh();}catch(Exception e){MessageBox.Show(f,Program.Explain(e),"Orbit");f.Close();}
                            board.Stats[0]=new Usage();warned[0]=false;Invalidate();
                        }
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
                        if(yes("Replace the default Codex sign-in with "+target.Label+"? Orbit saves recovery first, then opens ChatGPT. Other clients using the default file can see the new login.")){
                            options.Recovery=true;options.Save(p);
                            engine.Switch(target.Id);
                        }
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
                    browser.Click+=delegate{
                        if(active==""&&!yes("No matching saved entry was found. A browser sign-in can replace the current default. Continue only if the current login is already saved or no longer needed."))return;
                        connect=true;f.Close();
                    };
                    launch.Click+=delegate{guard(engine.Launch);};
                    refresh();f.Scale(new SizeF(factor,factor));f.ShowDialog(this);
                }
            }
            ShowSelection();
            if(connect)BeginLogin();
            else if(!options.Recovery&&options.Monitor)Poll();
        }
    }
}
