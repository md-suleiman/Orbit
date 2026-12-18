using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace Orbit {
    sealed class Notice : Exception { public Notice(string msg):base(msg){} }

    sealed class Profiles {
        public const int Count=5;
        public const string Family="OpenAI.Codex_2p2nqsd0c76g0";
        public static readonly string[] Defaults={"Main account","Account 2","Account 3","Account 4","Account 5"};
        public readonly string Root;
        public readonly string[] Names=(string[])Defaults.Clone();
        public readonly string[] CheckedOn=new string[Count];
        public string Folder="";
        public int Selected=1;
        public Profiles(string parent) {
            if(String.IsNullOrEmpty(parent)||!Path.IsPathRooted(parent)) throw new Notice("Windows did not return an absolute user profile folder.");
            Root=Path.Combine(parent,".orbit-desktop");
            for(int i=0;i<Count;i++) CheckedOn[i]="";
        }
        public static void Validate(int i) {
            if(i<0||i>=Count) throw new Notice("Invalid profile number.");
        }
        public string Slot(int i) {
            Validate(i);
            if(i==0) throw new Notice("The Windows default uses the normal ChatGPT shortcut.");
            return Path.Combine(Root,"desk-"+i);
        }
        public string Data(int i){return Path.Combine(Slot(i),"desktop");}
        public string Home(int i){return Path.Combine(Slot(i),"codex");}
        public static bool Equal(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        public static void NotLink(string p){
            FileAttributes a=File.GetAttributes(p);
            if((a&FileAttributes.ReparsePoint)!=0||(a&FileAttributes.Directory)==0)
                throw new Notice("A profile directory is linked or invalid. No launch was attempted.");
        }
        internal static bool Repairable(string account,FileSystemRights rights,bool inherited){
            const FileSystemRights allowed=FileSystemRights.ReadAndExecute|FileSystemRights.Synchronize;
            return !inherited&&Profiles.Equal(account,Environment.MachineName+@"\CodexSandboxUsers")&&
                (rights&~allowed)==0 && (rights&FileSystemRights.ReadData)!=0;
        }
        public void Initialize(Func<bool> consent=null){
            if(new DriveInfo(Path.GetPathRoot(Root)).DriveType!=DriveType.Fixed)
                throw new Notice("Orbit requires a local Windows user folder.");
            for(DirectoryInfo d=Directory.GetParent(Root);d!=null;d=d.Parent)NotLink(d.FullName);
            using(WindowsIdentity who=WindowsIdentity.GetCurrent()){
                SecurityIdentifier sid=who.User;
                if(!Directory.Exists(Root)){
                    DirectorySecurity a=new DirectorySecurity();
                    a.SetOwner(sid);
                    a.SetAccessRuleProtection(true,false);
                    a.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,
                     InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
                    Directory.CreateDirectory(Root,a);
                }
                NotLink(Root);
                DirectorySecurity access=Directory.GetAccessControl(Root);
                if(!sid.Equals(access.GetOwner(typeof(SecurityIdentifier)))||!access.AreAccessRulesProtected)
                    throw new Notice("The Orbit folder needs to be private and owned by your Windows user.");
                var extra=access.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .Where(rule=>rule.AccessControlType==AccessControlType.Allow&&!rule.IdentityReference.Equals(sid)).ToArray();
                if(extra.Length!=0){
                    const string error="Orbit found an extra Windows permission on .orbit-desktop. Review its Security tab. No profiles were deleted.";
                    foreach(var rule in extra){
                        string name;
                        try{name=rule.IdentityReference.Translate(typeof(NTAccount)).Value;}
                        catch(IdentityNotMappedException){throw new Notice(error);}
                        if(!Repairable(name,rule.FileSystemRights,rule.IsInherited))throw new Notice(error);
                    }
                    if(consent==null)throw new Notice(error);
                    if(!consent())throw new OperationCanceledException();
                    NotLink(Root);
                    var now=Directory.GetAccessControl(Root);
                    if(!now.GetSecurityDescriptorBinaryForm().SequenceEqual(access.GetSecurityDescriptorBinaryForm()))
                        throw new Notice("Permissions changed. Restart Orbit to check again.");
                    foreach(var rule in extra)now.RemoveAccessRuleSpecific(rule);
                    Directory.SetAccessControl(Root,now);
                    Initialize();return;
                }
            }
            Load();
        }
        public void Prepare(int i){
            NotLink(Root);
            foreach(string dir in new[]{Slot(i),Home(i),Data(i)}){
                Directory.CreateDirectory(dir);
                NotLink(dir);
            }
        }
        public ProcessStartInfo StartInfo(int i,string exe){
            string d=Data(i);
            var p=new ProcessStartInfo(exe,"--user-data-dir=\""+d+"\""){UseShellExecute=false,WorkingDirectory=Slot(i)};
            p.EnvironmentVariables["CODEX_HOME"]=Home(i);
            p.EnvironmentVariables["CODEX_SQLITE_HOME"]=Home(i);
            p.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"]=d;
            return p;
        }
        public int Identify(string[] args){
            string path=null;
            for(int j=1;j<args.Length;j++){
                string a=args[j];
                if(a.StartsWith("--type=",StringComparison.OrdinalIgnoreCase)||Equal(a,"--type"))return -1;
                if(a.StartsWith("--user-data-dir=",StringComparison.OrdinalIgnoreCase)){
                    if(path!=null)return -1;
                    path=a.Substring("--user-data-dir=".Length);
                }else if(Equal(a,"--user-data-dir")){
                    if(path!=null||j+1>=args.Length)return -1;
                    path=args[++j];
                }
            }
            // A process without a profile flag is ambiguous. Always use official activation for the default.
            if(String.IsNullOrWhiteSpace(path))return -1;
            for(int i=1;i<Count;i++)if(Equal(path.TrimEnd(new char[]{'\\','/'}),Data(i)))return i;
            return -1;
        }
        public static bool Evidence(string dir){
            if(!Directory.Exists(dir))return false;
            NotLink(dir);
            return Directory.EnumerateFileSystemEntries(dir).Any();
        }
        public bool HasState(int i){return i>0 && Evidence(Data(i))&&Evidence(Home(i));}
        public static bool AllowedName(string s){return !String.IsNullOrWhiteSpace(s)&&s.Length<=28&&!s.Any(Char.IsControl);}
        public void Rename(int i,string name){
            Validate(i);
            name=name.Trim();
            if(!AllowedName(name)||Names.Where((n,j)=>j!=i).Any(n=>Equal(n,name)))
                throw new Notice("Choose a unique name up to 28 characters.");
            Names[i]=name;
        }
        public bool IsChecked(int i,string v){ return !String.IsNullOrEmpty(v)&&CheckedOn[i]==v; }
        public string Settings {get{return Path.Combine(Root,"preferences.txt");}}
        public void Save(){
            NotLink(Root);
            var lines=new List<string>{"Orbit-1",Selected.ToString(),Folder};
            for(int i=0;i<Count;i++){ lines.Add(Names[i]); lines.Add(CheckedOn[i]); }
            string tmp=Path.Combine(Root,Guid.NewGuid().ToString("N")+".tmp");
            try{
                File.WriteAllLines(tmp,lines.ToArray(),new UTF8Encoding(false));
                if(File.Exists(Settings)){
                    if((File.GetAttributes(Settings)&FileAttributes.ReparsePoint)!=0)throw new Notice("Preferences file links are not supported.");
                    File.Replace(tmp,Settings,null);
                }else File.Move(tmp,Settings);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        public void Load(){
            if(!File.Exists(Settings))return;
            if((File.GetAttributes(Settings)&FileAttributes.ReparsePoint)!=0||new FileInfo(Settings).Length>65536)
                throw new Notice("Preferences file is invalid.");
            string[] s=File.ReadAllLines(Settings,Encoding.UTF8);
            int n;
            if(s.Length!=3+2*Count||s[0]!="Orbit-1"||!Int32.TryParse(s[1],out n))throw new Notice("Cannot read Orbit preferences. Your profiles are separate from preferences.txt.");
            Validate(n);Selected=n; Folder=s[2];
            for(int i=0;i<Count;i++){
                string name=s[3+2*i];
                if(!AllowedName(name))throw new Notice("An Orbit profile label is invalid.");
                Names[i]=name;
                CheckedOn[i]=s[4+2*i];
            }
        }
    }
}
