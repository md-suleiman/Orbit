using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Orbit {
    // A single stdio session from identity check to final answer. No access tokens
    // are requested, logged, copied into prompts or passed on a command line.
    sealed class CodexBridge : IDisposable {
        readonly Process child;
        readonly StreamWriter input;
        readonly JavaScriptSerializer json=Local.Json();
        int seq;
        readonly string home;
        string rateFailure="";
        readonly bool meterOnly;
        public static string Find(Package pkg,Options options){
            if(options.Binary!=""){
                var info=new FileInfo(options.Binary);
                if(!info.Exists || !Profiles.Equal(info.Name,"codex.exe") || (info.Attributes&FileAttributes.ReparsePoint)!=0 ||
                    !Profiles.Equal(Local.Hash(info.FullName),options.Digest))
                    throw new Notice("The selected Codex CLI changed. Choose its trusted codex.exe again in Settings.");
                return info.FullName;
            }
            if(pkg!=null){
                string file=CliSearch.Packaged(Path.GetDirectoryName(pkg.Exe));
                if(file!=null)return file;
                if(Environment.OSVersion.Platform==PlatformID.Win32NT){
                    try{
                        var runtime=Windows.Runtime();
                        if(runtime!=null){file=CliSearch.Packaged(runtime);if(file!=null)return file;}
                    }catch(Notice){}
                }
            }
            throw new Notice("Codex CLI not found. Use Settings → Browse to select the official codex.exe or enable session estimates in Usage.");
        }
        internal static string Plain(string path){
            if(path.StartsWith(@"\\?\",StringComparison.Ordinal)&&path.Length>6&&Char.IsLetter(path[4])&&path[5]==':'&&path[6]=='\\')path=path.Substring(4);
            return path.TrimEnd('\\','/');
        }
        internal static bool SameFolder(string a,string b){
            try{
                if(String.IsNullOrWhiteSpace(a)||String.IsNullOrWhiteSpace(b))return false;
                a=Plain(a);b=Plain(b);
                return Path.IsPathRooted(a)&&Path.IsPathRooted(b)&&Profiles.Equal(Path.GetFullPath(a),Path.GetFullPath(b));
            }catch{return false;}
        }
        public static string Home(Profiles p,int i){
            Profiles.Validate(i);
            if(i==0){
                if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODEX_HOME"))||!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME")))
                    throw new Notice("Profile 1 expects the default Codex folder. Custom home overrides were detected.");
                return Path.Combine(Directory.GetParent(p.Root).FullName,".codex");
            }
            return p.Home(i);
        }
        public static ProcessStartInfo Start(string exe,string dir,bool login){
            Profiles.NotLink(dir);
            var si=new ProcessStartInfo(exe,login?"login":"app-server"){
                UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=!login,RedirectStandardInput=!login,
                RedirectStandardOutput=!login,RedirectStandardError=!login};
            if(!login){si.StandardOutputEncoding=new UTF8Encoding(false);si.StandardErrorEncoding=new UTF8Encoding(false);}
            foreach(var key in new[]{"OPENAI_API_KEY","OPENAI_BASE_URL","CODEX_API_KEY","CODEX_ACCESS_TOKEN","CODEX_ELECTRON_USER_DATA_PATH","CODEX_APP_SERVER_URL","CODEX_REMOTE","CODEX_REMOTE_AUTH_TOKEN_ENV_VAR"})
                si.EnvironmentVariables.Remove(key);
            si.EnvironmentVariables["CODEX_HOME"]=dir;
            si.EnvironmentVariables["CODEX_SQLITE_HOME"]=dir;
            return si;
        }
        public CodexBridge(string exe,string dir,bool usageOnly=false){
            meterOnly=usageOnly;
            home=dir;child=Process.Start(Start(exe,dir,false));
            try{
                child.ErrorDataReceived+=delegate{};child.BeginErrorReadLine();
                input=new StreamWriter(child.StandardInput.BaseStream,new UTF8Encoding(false)){AutoFlush=true};
            }catch{Dispose();throw;}
        }
        public void Dispose(){
            try{if(input!=null)input.Close();}catch{}
            try{if(!child.WaitForExit(2200)){child.Kill();child.WaitForExit(2000);}}catch{}
            child.Dispose();
        }
        void Write(object payload){input.WriteLine(json.Serialize(payload));}
        async Task<Map> Read(DateTime deadline,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            if(DateTime.UtcNow>deadline)throw new Notice("Codex did not respond in time. Check your connection, then retry.");
            var line=child.StandardOutput.ReadLineAsync();
            while(!line.IsCompleted){
                cancel.ThrowIfCancellationRequested();
                if(DateTime.UtcNow>deadline)throw new Notice(meterOnly?"Usage check timed out. Check your connection or try session estimates.":"Codex timed out. Your chat is saved. Check the sign-in or open the desktop handoff.");
                await Task.WhenAny(line,Task.Delay(200)).ConfigureAwait(false);
            }
            string raw=await line.ConfigureAwait(false);
            if(raw==null)throw new Notice("The Codex process closed. Check your CLI version and profile login.");
            if(raw.Length>7900000)throw new Notice("The Codex response was too large. Try a smaller task.");
            return json.DeserializeObject(raw) as Map;
        }
        bool ClientRequest(Map packet){
            if(!packet.ContainsKey("id")||!packet.ContainsKey("method"))return false;
            Write(new{id=packet["id"],error=new{code=-32601,message="No external approval or credential requests supported by Orbit"}});
            return true;
        }
        async Task<Map> Call(string method,object args,CancellationToken cancel){
            int id=++seq; Write(new{id=id,method=method,@params=args});
            DateTime deadline=DateTime.UtcNow.AddSeconds(meterOnly?9:method=="initialize"?18:35);
            for(;;){
                Map packet=await Read(deadline,cancel).ConfigureAwait(false);
                if(packet==null||ClientRequest(packet)||Data.Num(packet,"id")!=id)continue;
                if(packet.ContainsKey("error")){
                    if(method=="account/rateLimits/read"){
                        var error=Data.Obj(packet,"error");
                        string message=Data.Str(error,"message").ToLowerInvariant();
                        rateFailure=Data.Num(error,"code")==-32601?"This Codex CLI lacks usage support. Update it or use session estimates.":
                            message.Contains("auth")||message.Contains("login")||message.Contains("401")?"Codex needs a fresh sign-in. Use Settings → Save + connect.":
                            message.Contains("429")?"Codex requested fewer checks. Wait a few minutes before retrying.":
                            message.Contains("403")?"This workspace denied the limit check. Check the workspace in Codex.":
                            "The usage service did not respond. Check your connection or try session estimates.";
                        return null;
                    }
                    throw new Notice(Failure(Data.Obj(packet,"error"),method));
                }
                return Data.Obj(packet,"result");
            }
        }
        internal static string Failure(Map error,string stage){
            string msg=Data.Str(error,"message").ToLowerInvariant();
            if(Data.Str(error,"codexErrorInfo")=="usageLimitExceeded"||msg.Contains("usage limit")||msg.Contains("quota")||msg.Contains("rate limit"))
                return "Usage limit reached. The task is saved. Choose an authorized profile and review Continue.";
            if(msg.Contains("auth")||msg.Contains("login"))return "Sign in to Codex for this profile, then try again.";
            if(msg.Contains("sandbox"))return "Codex could not start its sandbox. Complete Windows setup in the official app.";
            return "Codex could not complete "+stage+". Check sign-in, connectivity and permissions in the official app.";
        }
        public async Task<Usage> Inspect(CancellationToken cancel){
            var data=await Call("initialize",new{clientInfo=new{name="orbit_windows",title="Orbit",version="2.0.1"}},cancel).ConfigureAwait(false);
            string folder=Data.Str(data,"codexHome");
            if(!SameFolder(folder,home))
                throw new Notice("The Codex app server did not confirm the expected profile directory. Update the CLI or use Desktop handoff.");
            Write(new{method="initialized",@params=new{}});
            var a=await Call("account/read",new{refreshToken=false},cancel).ConfigureAwait(false);
            var rate=Data.Str(Data.Obj(a,"account"),"type")=="chatgpt"?await Call("account/rateLimits/read",new{},cancel).ConfigureAwait(false):null;
            var u=Usage.Parse(a,rate);
            if(rateFailure!=""){u.Problem=rateFailure;u.Reason="Limits unavailable";}
            return u;
        }
        public async Task Recheck(Usage expected,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            var a=await Call("account/read",new{refreshToken=false},cancel).ConfigureAwait(false);
            var now=Usage.Parse(a,null);
            if(now.Email==""||now.Email!=expected.Email||now.Plan!=expected.Plan||now.Workspace!=expected.Workspace||
                now.Reference!=expected.Reference)
                throw new Notice("Your account or workspace changed. Nothing was sent. Review the destination again.");
        }
        public async Task Run(string folder,string prompt,CancellationToken cancel,Action<string> report,Action<string> save){
            cancel.ThrowIfCancellationRequested();
            Map started=await Call("thread/start",new{cwd=folder,ephemeral=true,sandbox="workspace-write",approvalPolicy="on-request"},cancel).ConfigureAwait(false);
            string tid=Data.Str(Data.Obj(started,"thread"),"id");
            string cwd=Data.Str(started,"cwd");
            Map policy=Data.Obj(started,"sandbox");
            if(tid==""||!SameFolder(cwd,folder)||
                Data.Str(policy,"type")!="workspaceWrite")
                throw new Notice("Codex did not confirm the requested project and workspace sandbox. No message sent.");
            cancel.ThrowIfCancellationRequested();
            Map response=await Call("turn/start",new{threadId=tid,input=new[]{new{type="text",text=prompt}}},cancel).ConfigureAwait(false);
            string turn=Data.Str(Data.Obj(response,"turn"),"id");
            if(turn=="")throw new Notice("No turn ID received. Check your files before retrying.");
            var partial=new StringBuilder();
            try{
                while(true){
                    var msg=await Read(DateTime.UtcNow.AddMinutes(20),cancel).ConfigureAwait(false);
                    if(msg==null||ClientRequest(msg))continue;
                    string method=Data.Str(msg,"method");Map args=Data.Obj(msg,"params");
                    if(Data.Str(args,"threadId")!=tid||(Data.Str(args,"turnId")!=""&&Data.Str(args,"turnId")!=turn))continue;
                    var item=Data.Obj(args,"item");
                    string type=Data.Str(item,"type");
                    if(method=="item/agentMessage/delta"){
                        if(partial.Length<180000)partial.Append(Data.Str(args,"delta"));
                        report(partial.ToString());
                    }
                    if(method=="item/completed"&&type=="agentMessage"){
                        var body=Data.Str(item,"text");if(body=="")body=partial.ToString();
                        partial.Clear();if(!String.IsNullOrWhiteSpace(body))save(body);
                    }
                    if(method=="item/completed"&&type=="fileChange")report("File edits applied. Checking the next step…");
                    if(method=="item/started"&&type=="commandExecution")report("Running a command in the project sandbox…");
                    if(method=="turn/completed"){
                        var done=Data.Obj(args,"turn");if(Data.Str(done,"id")!=turn)continue;
                        string status=Data.Str(done,"status");
                        if(status=="interrupted")throw new OperationCanceledException();
                        if(status!="completed")throw new Notice(Failure(Data.Obj(done,"error"),"this turn"));
                        break;
                    }
                }
            }catch(OperationCanceledException){
                try{Write(new{id=++seq,method="turn/interrupt",@params=new{threadId=tid,turnId=turn}});}catch{}
                throw;
            }finally{if(!String.IsNullOrWhiteSpace(partial.ToString()))save("[Partial response]\r\n"+partial.ToString());}
        }
    }
}
