using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace Orbit {
    static class Data {
        public static object Value(Map m,string k){object o;return m!=null&&m.TryGetValue(k,out o)?o:null;}
        public static string Str(Map m,string k){return Value(m,k) as string??"";}
        public static Map Obj(Map m,string k){return Value(m,k) as Map;}
        public static long Num(Map m,string k){
            object v=Value(m,k);
            if(v is int)return (int)v;if(v is long)return (long)v;return -1;
        }
        public static string Display(string raw){
            return new string(raw.Where(c=>!Char.IsControl(c)&&Char.GetUnicodeCategory(c)!=UnicodeCategory.Format).Take(100).ToArray());
        }
    }
    sealed class Meter {
        public int Left=-1;
        public long Minutes;
        public DateTime Reset=DateTime.MinValue;
        public bool Current {get{return Left>=0&&(Reset==DateTime.MinValue||Reset>DateTime.UtcNow);}}
        public string Percent {get{return Current?Left+"%":"—";}}
        public string Next {get{return Reset==DateTime.MinValue?"":Reset<=DateTime.UtcNow?"Refresh due":"Resets "+Reset.ToLocalTime().ToString("ddd d MMM, HH:mm");}}
        public string Title(string fallback){
            if(Minutes<=0)return fallback;
            if(Minutes%1440==0)return (Minutes/1440)+"d";
            return Minutes%60==0?(Minutes/60)+"h":Minutes+"m";
        }
        public static Meter Read(Map window){
            object value=Data.Value(window,"usedPercent")??Data.Value(window,"used_percent");
            if(!(value is int||value is long||value is decimal||value is double))return null;
            double used=Convert.ToDouble(value,CultureInfo.InvariantCulture);
            if(!(used>=0&&used<=100))return null;
            long mins=Data.Num(window,"windowDurationMins");
            if(mins<0)mins=Data.Num(window,"window_minutes");
            if(mins<0)mins=Data.Num(window,"window_duration_mins");
            if(mins>525600||mins==0)return null;
            long stamp=Data.Num(window,"resetsAt");
            if(stamp<0)stamp=Data.Num(window,"resets_at");
            if(stamp>1000000000000L)stamp/=1000;
            var meter=new Meter{Left=100-(int)Math.Ceiling(used),Minutes=mins};
            if(stamp>=253402214400L)return null;
            if(stamp>=0)meter.Reset=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(stamp);
            return meter;
        }
    }
    sealed class Usage {
        public Meter Short=new Meter(),Week=new Meter();
        public string Email="",Plan="",Workspace="",Problem="",Reference="",Reason="";
        public DateTime Updated=DateTime.MinValue;
        public bool Blocked,LocalOnly;
        public long Resets=-1;
        public bool Available {get{return Short.Current||Week.Current;}}
        public string Compact {get{
            if(!Available)return Blocked?"Limit reached":Reason!=""?Reason:Updated!=DateTime.MinValue?"Refresh due":Problem==""?"Check usage":"See Usage";
            return (LocalOnly?"~ ":"")+Short.Title("1st")+"  "+Short.Percent+"     "+Week.Title("2nd")+"  "+Week.Percent;
        }}
        public string Account {get{return String.Join("  /  ",new[]{Email,Workspace,Plan}.Where(s=>s!=""));}}
        public bool Low(int threshold){return !LocalOnly&&(Blocked||(Short.Current&&Short.Left<=threshold)||(Week.Current&&Week.Left<=threshold));}
        public static Usage Parse(Map account,Map result){
            Map a=Data.Obj(account,"account");
            if(Data.Str(a,"type")!="chatgpt")return new Usage{Reason="Connect Codex",Problem="No ChatGPT login in this Codex profile. Use Settings → Save + connect."};
            var u=new Usage{Email=Data.Display(Data.Str(a,"email")),Workspace=Data.Display(Data.Str(a,"workspaceName")),Plan=Data.Display(Data.Str(a,"planType"))};
            u.Reference=Data.Str(account,"userId")+"|"+Data.Str(Data.Obj(account,"workspaceRouting"),"chatgptAccountId");
            if(u.Plan!="")u.Plan=Char.ToUpperInvariant(u.Plan[0])+u.Plan.Substring(1);
            if(result==null){u.Reason="No reading";u.Problem="Codex did not return limits. Open Usage to retry.";return u;}
            Map r=Data.Obj(Data.Obj(result,"rateLimitsByLimitId"),"codex")??Data.Obj(result,"rateLimits");
            u.Blocked=Object.Equals(Data.Value(result,"ordinaryUsageAllowed"),false)||Object.Equals(Data.Value(r,"spendControlReached"),true)||Data.Str(r,"rateLimitReachedType")!="";
            u.Resets=Data.Num(Data.Obj(result,"rateLimitResetCredits"),"availableCount");
            u.Windows(r);
            u.Updated=DateTime.UtcNow;
            if(!u.Available){u.Problem="Codex reported no current limit windows for this account.";u.Reason="No current windows";}
            return u;
        }
        public void Windows(Map r){
            string bucket=Data.Str(r,"limitId")+Data.Str(r,"limit_id");
            if(bucket!=""&&!Profiles.Equal(bucket,"codex"))return;
            var first=Meter.Read(Data.Obj(r,"primary"));
            var second=Meter.Read(Data.Obj(r,"secondary"));
            if(first!=null&&second!=null&&first.Minutes>0&&second.Minutes>0&&first.Minutes>second.Minutes){
                var swap=first;first=second;second=swap;
            }
            if(first!=null&&first.Minutes==10080&&second==null){second=first;first=null;}
            if(second!=null&&second.Minutes==300&&first==null){first=second;second=null;}
            if(first!=null)Short=first;
            if(second!=null)Week=second;
        }
    }
}
