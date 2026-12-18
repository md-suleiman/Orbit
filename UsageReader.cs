using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Globalization;
using System.Collections.Generic;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Orbit {
    // Read only on explicit opt-in. Scan bounded tails of recent local rollouts.
    // Never merge session estimates with an account, an alert or a chat decision.
    static class SessionUsage {
        static bool Regular(string path){
            return (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
        }
        internal static Usage Event(string line,DateTime since){
            if(line.Length>32768||line.IndexOf("\"token_count\"",StringComparison.Ordinal)<0||
                line.IndexOf("\"rate_limits\"",StringComparison.Ordinal)<0)return null;
            Map packet;
            try{packet=Local.Json().DeserializeObject(line) as Map;}catch{return null;}
            Map body=Data.Obj(packet,"payload");
            if(Data.Str(packet,"type")!="event_msg"||Data.Str(body,"type")!="token_count")return null;
            DateTimeOffset when;
            if(!DateTimeOffset.TryParse(Data.Str(packet,"timestamp"),CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,out when)||when.UtcDateTime<since||when.UtcDateTime>DateTime.UtcNow.AddMinutes(1))return null;
            var u=new Usage{Updated=when.UtcDateTime,LocalOnly=true};
            u.Windows(Data.Obj(body,"rate_limits"));
            if(u.Short.Reset==DateTime.MinValue)u.Short=new Meter();
            if(u.Week.Reset==DateTime.MinValue)u.Week=new Meter();
            return u.Available?u:null;
        }
        public static Usage Recent(string home,CancellationToken cancel){
            Profiles.NotLink(home);
            string root=Path.Combine(home,"sessions");
            if(!Directory.Exists(root)||!Regular(root))return null;
            string auth=Path.Combine(home,"auth.json");
            DateTime since=DateTime.UtcNow.AddHours(-24);
            if(File.Exists(auth)){
                if(!Regular(auth))return null;
                DateTime changed=File.GetLastWriteTimeUtc(auth);
                if(changed>since)since=changed;
            }
            var files=new List<FileInfo>();
            for(int day=0;day<8;day++){
                cancel.ThrowIfCancellationRequested();
                string folder=root;
                foreach(string part in DateTime.Today.AddDays(-day).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture).Split('-')){
                    folder=Path.Combine(folder,part);
                    if(!Directory.Exists(folder)||!Regular(folder)){folder=null;break;}
                }
                if(folder!=null)files.AddRange(new DirectoryInfo(folder).EnumerateFiles("rollout-*.jsonl")
                    .Take(500).Where(f=>Regular(f.FullName)&&f.LastWriteTimeUtc>=since));
            }
            Usage last=null;
            foreach(var file in files.OrderByDescending(f=>f.LastWriteTimeUtc).Take(6)){
                cancel.ThrowIfCancellationRequested();
                try{
                    using(var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                        int count=(int)Math.Min(stream.Length,524288L);
                        long start=stream.Length-count;
                        stream.Position=start;
                        var data=new byte[count];
                        int got=0;
                        while(got<count){int n=stream.Read(data,got,count-got);if(n==0)break;got+=n;}
                        int end=got;
                        for(int j=got-1;j>=-1;j--){
                            if(j>=0&&data[j]!=10)continue;
                            if(j<0&&start>0)break;
                            cancel.ThrowIfCancellationRequested();
                            if(end-j>1&&end-j<=32769){
                                var hit=Event(Encoding.UTF8.GetString(data,j+1,end-j-1),since);
                                if(hit!=null&&(last==null||hit.Updated>last.Updated))last=hit;
                            }
                            end=j;
                        }
                        Array.Clear(data,0,data.Length);
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return last;
        }
    }
    static class CliSearch {
        // Only the verified app package and its publisher-matched runtime may auto-run.
        public static string Packaged(string root){
            var todo=new Queue<Tuple<string,int>>();
            todo.Enqueue(Tuple.Create(root,0));
            for(int i=0;i<220&&todo.Count>0;i++){
                var item=todo.Dequeue();
                try{
                    Profiles.NotLink(item.Item1);
                    string file=Path.Combine(item.Item1,"codex.exe");
                    if(File.Exists(file)&&(File.GetAttributes(file)&FileAttributes.ReparsePoint)==0)return file;
                    if(item.Item2>=6)continue;
                    foreach(string dir in Directory.EnumerateDirectories(item.Item1).Take(120)){
                        string name=Path.GetFileName(dir).ToLowerInvariant();
                        if(item.Item2==0||name=="bin"||name=="app"||name=="vendor"||name=="resources"||
                            name=="runtime"||name=="cli"||name=="codex"||name=="windows"||name=="win32"||
                            name.Contains("x64")||name.Contains("x86_64")||name.Contains("codex")||name=="app.asar.unpacked")
                            todo.Enqueue(Tuple.Create(dir,item.Item2+1));
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}catch(Notice){}
            }
            return null;
        }
        public static string Suggest(){
            var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var npm=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"npm\node_modules\@openai\codex");
            var vendor=@"vendor\x86_64-pc-windows-msvc\codex\codex.exe";
            return new[]{Path.Combine(home,@".local\bin\codex.exe"),Path.Combine(npm,@"node_modules\@openai\codex-win32-x64",vendor),
                Path.Combine(npm,vendor),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"npm\node_modules\@openai\codex-win32-x64",vendor)}
                .FirstOrDefault(File.Exists);
        }
    }
}
