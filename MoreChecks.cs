using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Text;
using System.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Orbit {
    static partial class Checks {
        static Map Parse(string text){return Local.Json().DeserializeObject(text) as Map;}
        static void ExtraChecks(string root,Profiles p){
            var options=new Options{Single=true,Monitor=true,Threshold=23,Tray=false};
            options.Billing[2]="2030-06-12";
            options.Remember(p.Folder);options.Remember(p.Folder);
            options.Save(p);var restored=Options.Load(p);
            Verify(restored.Recent.Count==1&&restored.Billing[2]=="2030-06-12"&&restored.Single&&restored.Monitor&&!restored.Tray&&restored.Threshold==23,"Mode, renewal date, usage preference and recent projects persist");
            for(int i=0;i<15;i++)options.Remember(Path.Combine(root,"project-"+i));
            Verify(options.Recent.Count==12&&options.Recent[0].EndsWith("14"),"Recent list is bounded and newest first");
            string localGroup=Environment.MachineName+@"\CodexSandboxUsers";
            Verify(Profiles.Repairable(localGroup,FileSystemRights.ReadAndExecute|FileSystemRights.Synchronize,false),"Recognize local sandbox read permission");
            Verify(!Profiles.Repairable(localGroup,FileSystemRights.Modify,false)&&!Profiles.Repairable(localGroup,FileSystemRights.Read,true)
                &&!Profiles.Repairable("OtherDomain\\CodexSandboxUsers",FileSystemRights.Read,false),"Never repair broader, inherited or unrelated grants");
            var accounts=Parse("{\"account\":{\"type\":\"chatgpt\",\"email\":\"example@example.test\",\"workspaceName\":\"Example\",\"planType\":\"business\"}}");
            var response=Parse("{\"rateLimits\":{\"secondary\":{\"windowDurationMins\":300,\"usedPercent\":90,\"resetsAt\":2200000000},\"primary\":{\"windowDurationMins\":10080,\"usedPercent\":20}},\"rateLimitResetCredits\":{\"availableCount\":2}}");
            Usage u=Usage.Parse(accounts,response);
            Verify(u.Short.Left==10&&u.Week.Left==80&&u.Low(15)&&!u.Low(5)&&u.Resets==2,"Classify reversed usage windows, threshold and resets");
            Verify(u.Short.Next.Length>0&&u.Plan=="Business"&&u.Workspace=="Example","Codex plan and workspace metadata");
            Verify(Usage.Parse(null,null).Plan==""&&!Usage.Parse(accounts,null).Week.Current,"Missing account and unknown readings stay empty");
            var weekly=Usage.Parse(accounts,Parse("{\"rateLimits\":{\"primary\":{\"windowDurationMins\":10080,\"usedPercent\":22}}}"));
            Verify(weekly.Week.Left==78&&weekly.Short.Percent=="—","Weekly-only accounts do not invent five-hour usage");
            var expired=Usage.Parse(accounts,Parse("{\"rateLimits\":{\"primary\":{\"windowDurationMins\":300,\"usedPercent\":100,\"resetsAt\":50}}}"));
            Verify(!expired.Short.Current&&!expired.Low(10),"Expired readings do not create new low-usage alerts");
            Verify(Usage.Parse(accounts,Parse("{\"ordinaryUsageAllowed\":false}")).Blocked,"Explicit backend restriction honored");
            Verify(!Usage.Parse(accounts,Parse("{\"rateLimits\":{\"primary\":{\"windowDurationMins\":300,\"usedPercent\":135}}}")).Short.Current,"Invalid statistics fail closed");
            Verify(Usage.Parse(accounts,Parse("{\"rateLimitsByLimitId\":{\"codex\":{\"secondary\":{\"windowDurationMins\":300,\"usedPercent\":49}}}}")).Short.Left==51,"Multi-bucket Codex response");
            Verify(CodexBridge.Failure(Parse("{\"codexErrorInfo\":\"usageLimitExceeded\",\"message\":\"secret-detail\"}"),"test").StartsWith("Usage limit reached"),"Usage error does not leak raw server data");
            Verify(CodexBridge.Failure(Parse("{\"message\":\"secret-detail\"}"),"test").IndexOf("secret-detail")<0,"Errors scrub server details");
            Verify(Enumerable.Range(1,4).All(i=>CodexBridge.Home(p,i)==p.Home(i)),"App server routes four secondary profiles correctly");
            var si=CodexBridge.Start("codex.exe",p.Home(2),false);
            Verify(si.Arguments=="app-server"&&si.WorkingDirectory==p.Home(2)&&si.RedirectStandardInput&&!si.UseShellExecute&&si.EnvironmentVariables["OPENAI_API_KEY"]==null,"Stdio channel isolates keys and passes no user message on command line");
            Verify(CodexBridge.Start("codex.exe",p.Home(2),true).Arguments=="login","Sign-in delegated to Codex itself");
            Verify(Denied(()=>CodexBridge.Find(null,new Options())),"Missing executable stops without PATH lookup");
            Verify(Denied(()=>Conversation.CreateFolder(root,".."))&&Denied(()=>Conversation.CreateFolder(root,"abc/def"))&&Denied(()=>Conversation.CreateFolder(root,"COM2")),"Block unsafe project names");
            Verify(Denied(()=>Conversation.CreateFolder(p.Root,"bad")),"Block project creation inside profile data");
            var project=Conversation.CreateFolder(root,"Example chat & files");
            Verify(Directory.Exists(project)&&Denied(()=>Conversation.CreateFolder(root,"Example chat & files")),"New project creator will not overwrite a folder");
            p.Folder=project;var log=new ProjectLog(p);log.Enable();
            var history=new Conversation(p,log);var tracker=new Checkpoints(p,log);
            tracker.Save("Create a sample utility",true);tracker.Capture();
            history.Add("You","Build a calculator",0);history.Add("Codex","First change ✓",0);
            File.WriteAllText(Path.Combine(project,"Main.cs"),"example");
            tracker.Capture();
            history.Add("Orbit","Usage limit reached",0);
            Verify(Directory.GetFiles(log.DirectoryPath,"*",SearchOption.AllDirectories).All(x=>!File.ReadAllText(x).Contains("calculator")),"Chat stays out of the project directory");
            var encrypted=File.ReadAllBytes(Path.Combine(p.Root,"chat-"+log.ProjectId()+".bin"));
            Verify(!Encoding.UTF8.GetString(encrypted).Contains("calculator"),"No plain chat in the protected transcript file");
            var other=new Profiles(root){Selected=4,Folder=project};
            var again=new Conversation(other,new ProjectLog(other));
            Verify(again.Rows.Count==3&&again.Rows[1].Body=="First change ✓","Fifth profile reads shared local messages after restart");
            var payload=again.Compose(tracker,4,"Finish the calculator");
            Verify(payload.Contains("Build a calculator")&&payload.Contains("Usage limit reached")&&payload.Contains("Main.cs")&&payload.Contains("slot 5")&&payload.EndsWith("Finish the calculator"),"Handoff carries task, previous chat, observed file edits and latest request");
            again.Add("Codex",new String('Y',28000),4);
            Verify(again.Context().Length<24200&&again.Context().Contains("omitted"),"Context budget omits oldest chat text explicitly");
            p.Folder=Conversation.CreateFolder(root,"Isolated chat");
            var isolated=new ProjectLog(p);isolated.Enable();
            Verify(new Conversation(p,isolated).Rows.Count==0,"Separate projects cannot see each other's transcript");
            var marker=Path.Combine(log.DirectoryPath,".orbit-id");File.WriteAllText(marker,"invalid");
            Verify(Denied(()=>again.Add("You","do not save",0)),"Changed project marker blocks all further writes");
            Verify(Denied(()=>again.Compose(tracker,0,"invalid")),"Invalid project marker blocks handoff");
            var board=new Board(p){Single=true,Tracking=true};
            board.Stats[3]=u;board.Stats[4]=weekly;
            using(var img=new Bitmap(Board.W,Board.H))using(var g=Graphics.FromImage(img)){
                for(int i=0;i<5;i++){board.Focus=i;p.Selected=i;board.Paint(g);}
                Verify(img.GetPixel(390,32).ToArgb()==Board.Mint.ToArgb(),"Switch login mode renders all five profiles");
            }
        }
    }
}
