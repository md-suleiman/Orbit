using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Orbit {
    sealed class Package {
        public string Version,Exe,Id;
        public static Package Parse(string s){
            var parts=s.Trim().Split(new char[]{'|'});
            if(parts.Length!=3||!Regex.IsMatch(parts[0],@"\A\d+\.\d+\.\d+\.\d+\z")||
               !Regex.IsMatch(parts[1],@"\A[A-Za-z0-9.-]+\z")||!Path.IsPathRooted(parts[2])||
               !Profiles.Equal(Path.GetFileName(parts[2]),"ChatGPT.exe"))
                throw new Notice("ChatGPT's package layout has changed. Use the normal Start menu for now.");
            return new Package{Version=parts[0], Id=parts[1], Exe=parts[2]};
        }
    }
    sealed class Live {
        public int Pid;
        public IntPtr Window;
        public long Score;
        public bool Visible { get { return Window!=IntPtr.Zero; } }
        public static string State(Live match){
            return match==null?"Closed":match.Visible?"Window available":"Background only";
        }
        public static bool RequestOpen(Live match,TimeSpan sinceLaunch){
            return match==null||(!match.Visible && sinceLaunch.TotalSeconds>=20);
        }
    }
    static class Windows {
        const string Detect=@"
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$found=@(Get-AppxPackage -Name 'OpenAI.Codex' | Where-Object {$_.PackageFamilyName -eq 'OpenAI.Codex_2p2nqsd0c76g0'})
if($found.Count -ne 1){throw 'PACKAGE'}
$pkg=$found[0]
$m=Get-AppxPackageManifest -Package $pkg.PackageFullName
$apps=@($m.SelectNodes('//*[local-name()=''Application'']') | Where-Object { [IO.Path]::GetFileName($_.GetAttribute('Executable')) -eq 'ChatGPT.exe' })
if($apps.Count -ne 1){throw 'APPLICATION'}
$app=$apps[0]
$id=$app.GetAttribute('Id')
$rel=$app.GetAttribute('Executable')
if([IO.Path]::IsPathRooted($rel)){throw 'PATH'}
$root=[IO.Path]::GetFullPath($pkg.InstallLocation).TrimEnd([char]92)+[char]92
$exe=[IO.Path]::GetFullPath([IO.Path]::Combine($root,$rel))
if(!$exe.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)){throw 'PATH'}
";
        const string Activate=@"
if($pkg.Version.ToString() -ne $env:ORBIT_VERSION){throw 'UPDATE'}
Invoke-CommandInDesktopPackage -PackageFamilyName $pkg.PackageFamilyName -AppId $id -Command $env:ORBIT_HELPER -Args $env:ORBIT_ARG -PreventBreakaway -ErrorAction Stop | Out-Null
";
        static string Power(string script,string version,string arg){
            string system=Environment.GetFolderPath(Environment.SpecialFolder.System);
            string exe=Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe");
            // Both scripts are constants. No user text is evaluated as shell input.
            if(script.Contains("\""))throw new Notice("Invalid discovery command.");
            var si=new ProcessStartInfo(exe,"-NoLogo -NoProfile -NonInteractive -Command \""+script+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true,
                StandardOutputEncoding=new UTF8Encoding(false),WorkingDirectory=system};
            si.EnvironmentVariables["PSModulePath"]=Path.Combine(system,@"WindowsPowerShell\v1.0\Modules");
            if(arg!=null){
                si.EnvironmentVariables["ORBIT_HELPER"]=System.Reflection.Assembly.GetExecutingAssembly().Location;
                si.EnvironmentVariables["ORBIT_ARG"]=arg;
                si.EnvironmentVariables["ORBIT_VERSION"]=version;
            }
            using(var p=Process.Start(si)){
                var stdout=p.StandardOutput.ReadToEndAsync();
                var stderr=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(20000)){
                    try{p.Kill();}catch{}
                    throw new Notice("Windows package activation timed out. Check the desktop before retrying.");
                }
                if(!stdout.Wait(2000)||!stderr.Wait(2000)||p.ExitCode!=0){
                    string detail=stderr.IsCompleted && !stderr.IsFaulted?stderr.Result:"";
                    if(detail.Contains("UPDATE"))throw new Notice("ChatGPT updated during launch. Refresh and try again.");
                    if(arg!=null)throw new Notice("Windows could not start the packaged profile. Check for a new window, then try Direct launch in Details.");
                    if(detail.Contains("APPLICATION"))throw new Notice("The app entry in the ChatGPT manifest was not recognized.");
                    throw new Notice("Could not find the registered ChatGPT Store app. Open it from Start, then click Refresh.");
                }
                return stdout.Result.Trim();
            }
        }
        public static string Runtime(){
            string root=Power(@"
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
Get-AppxPackage -Name 'OpenAI.CodexPrimaryRuntime*' | Where-Object { $_.PublisherId -eq '3k8sg7r9htsxt' } | Sort-Object Version -Descending | Select-Object -First 1 | ForEach-Object { [Console]::WriteLine($_.InstallLocation) }
",null,null);
            if(String.IsNullOrEmpty(root)||!Path.IsPathRooted(root)||root.StartsWith(@"\\")||
                !Path.GetFileName(root).StartsWith("OpenAI.CodexPrimaryRuntime",StringComparison.OrdinalIgnoreCase))return null;
            return root;
        }
        public static Package Discover(){
            return Package.Parse(Power(Detect+"[Console]::WriteLine($pkg.Version.ToString()+'|'+$id+'|'+$exe)",null,null));
        }
        public static void Launch(Profiles profiles,int i,Package pkg,bool direct){
            Profiles.Validate(i);
            if(i==0){
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                    @"shell:AppsFolder\"+Profiles.Family+"!"+pkg.Id){UseShellExecute=false});
                return;
            }
            profiles.Prepare(i);
            if(direct){StartChild(profiles.StartInfo(i,pkg.Exe));return;}
            Power(Detect+Activate,pkg.Version,"--inside "+i+" "+pkg.Version);
        }
        static void StartChild(ProcessStartInfo si){
            if(!File.Exists(si.FileName))throw new Notice("The installed ChatGPT executable is unavailable. Try Refresh after the Store finishes updating.");
            foreach(string key in new[]{"ORBIT_HELPER","ORBIT_ARG","ORBIT_VERSION"})si.EnvironmentVariables.Remove(key);
            using(var p=Process.Start(si)){
                if(p==null)throw new Notice("Windows did not start ChatGPT.");
            }
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetCurrentPackagePath(ref uint n,StringBuilder path);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetCurrentPackageFamilyName(ref uint n,StringBuilder name);
        public static void Inside(Profiles profiles,string[] args){
            int i;
            if(args.Length!=3||args[0]!="--inside"||!Int32.TryParse(args[1],out i)||i<1||i>=Profiles.Count||
               !Regex.IsMatch(args[2],@"\A\d+\.\d+\.\d+\.\d+\z"))throw new Notice("Invalid launch request.");
            uint len=32768,cap=512;
            var root=new StringBuilder((int)len);
            var family=new StringBuilder((int)cap);
            if(GetCurrentPackageFamilyName(ref cap,family)!=0||!Profiles.Equal(family.ToString(),Profiles.Family)||
               GetCurrentPackagePath(ref len,root)!=0)
                throw new Notice("The helper did not receive the ChatGPT package identity. Try Direct launch in Details.");
            string dir=root.ToString().TrimEnd(new char[]{'\\'});
            if(!Path.GetFileName(dir).StartsWith("OpenAI.Codex_"+args[2]+"_",StringComparison.OrdinalIgnoreCase))
                throw new Notice("The app version changed during launch. Refresh Orbit.");
            string exe=Path.Combine(dir,"app","ChatGPT.exe");
            if(!File.Exists(exe))exe=Path.Combine(dir,"ChatGPT.exe");
            profiles.Prepare(i);
            StartChild(profiles.StartInfo(i,exe));
        }

        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern IntPtr CommandLineToArgvW(string cmd,out int count);
        [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr p);
        static string[] Args(string line){
            int count;IntPtr ptr=CommandLineToArgvW(line,out count);
            if(ptr==IntPtr.Zero)return new string[0];
            try{
                string[] a=new string[count];
                for(int i=0;i<count;i++)a[i]=Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr,i*IntPtr.Size));
                return a;
            }finally{ LocalFree(ptr); }
        }
        // Win32 top-level windows can outlive a close-to-tray action. Only
        // visible, non-tool windows are eligible for activation.
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int Left,Top,Right,Bottom; }
        delegate bool VisitWindow(IntPtr h,IntPtr data);
        [DllImport("user32.dll",SetLastError=true)] static extern bool EnumWindows(VisitWindow callback,IntPtr unused);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Bounds bounds);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint which);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW",ExactSpelling=true)] static extern int WindowBits(IntPtr h,int index);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int n);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool FlashWindow(IntPtr h,bool invert);

        internal static long Rank(bool visible,bool tool,bool owned,bool minimized,int width,int height){
            if(!visible||tool||owned)return 0;
            if(minimized)return 1;
            if(width<180||height<100)return 0;
            return (long)width*height;
        }
        static Dictionary<int,Live> Collect(Dictionary<int,int> processes){
            var result=new Dictionary<int,Live>();
            foreach(var entry in processes)
                if(!result.ContainsKey(entry.Value))result.Add(entry.Value,new Live{Pid=entry.Key});
            if(processes.Count==0)return result;
            VisitWindow callback=delegate(IntPtr h,IntPtr ignored){
                uint pid;int slot;Bounds r;
                if(GetWindowThreadProcessId(h,out pid)==0||!processes.TryGetValue((int)pid,out slot)||!GetWindowRect(h,out r))return true;
                long rank=Rank(IsWindowVisible(h),(WindowBits(h,-20)&0x80)!=0,GetWindow(h,4)!=IntPtr.Zero,
                    IsIconic(h),r.Right-r.Left,r.Bottom-r.Top);
                if(rank>result[slot].Score)result[slot]=new Live{Pid=(int)pid,Window=h,Score=rank};
                return true;
            };
            if(!EnumWindows(callback,IntPtr.Zero))throw new Notice("Windows could not list the current windows. Click Refresh before trying again.");
            return result;
        }
        public static Dictionary<int,Live> Scan(Profiles profiles,Package pkg){
            var processes=new Dictionary<int,int>();
            int session;
            using(var current=Process.GetCurrentProcess())session=current.SessionId;
            using(var search=new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name='ChatGPT.exe' AND SessionId="+session))
            using(var rows=search.Get()){
                foreach(ManagementObject m in rows)using(m){
                    string path=m["ExecutablePath"] as string;
                    string cmd=m["CommandLine"] as string;
                    if(!Profiles.Equal(path,pkg.Exe)||String.IsNullOrEmpty(cmd))continue;
                    int index=profiles.Identify(Args(cmd));
                    if(index>0)processes[Convert.ToInt32(m["ProcessId"])]=index;
                }
            }
            return Collect(processes);
        }
        public static bool Focus(Live a){
            uint pid;
            if(a==null||!a.Visible||GetWindowThreadProcessId(a.Window,out pid)==0||pid!=a.Pid||!IsWindowVisible(a.Window))return false;
            if(IsIconic(a.Window))ShowWindowAsync(a.Window,9);
            if(GetForegroundWindow()==a.Window||SetForegroundWindow(a.Window))return true;
            FlashWindow(a.Window,true);
            return false;
        }
        public static bool ActivateOrbit(){
            using(var current=Process.GetCurrentProcess()){
                string app=System.Reflection.Assembly.GetExecutingAssembly().Location;
                foreach(var other in Process.GetProcessesByName(current.ProcessName))using(other){
                    try{
                        if(other.Id==current.Id||other.SessionId!=current.SessionId||!Profiles.Equal(other.MainModule.FileName,app))continue;
                        if(other.MainWindowHandle!=IntPtr.Zero)return Focus(new Live{Pid=other.Id,Window=other.MainWindowHandle});
                    }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
                return false;
            }
        }
    }
}
