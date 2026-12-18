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
        public DateTime Reset=DateTime.MinValue;
        public bool Current {get{return Left>=0&&(Reset==DateTime.MinValue||Reset>DateTime.UtcNow);}}
        public string Percent {get{return Current?Left+"%":"—";}}
        public string Next {get{return Reset==DateTime.MinValue?"":Reset<=DateTime.UtcNow?"Refresh due":"Resets "+Reset.ToLocalTime().ToString("ddd d MMM, HH:mm");}}
    }
    sealed class Usage {
        public Meter Short=new Meter(),Week=new Meter();
        public string Email="",Plan="",Workspace="",Problem="",Reference="";
        public DateTime Updated=DateTime.MinValue;
        public bool Blocked;
        public long Resets=-1;
        public string Compact {get{return "5h  "+Short.Percent+"     7d  "+Week.Percent;}}
        public string Account {get{return String.Join("  /  ",new[]{Email,Workspace,Plan}.Where(s=>s!=""));}}
        public bool Low(int threshold){return Blocked||(Short.Current&&Short.Left<=threshold)||(Week.Current&&Week.Left<=threshold);}
        public static Usage Parse(Map account,Map result){
            Map a=Data.Obj(account,"account");
            if(Data.Str(a,"type")!="chatgpt")return new Usage{Problem="Connect a ChatGPT sign-in for this profile."};
            var u=new Usage{Email=Data.Display(Data.Str(a,"email")),Workspace=Data.Display(Data.Str(a,"workspaceName")),Plan=Data.Display(Data.Str(a,"planType"))};
            u.Reference=Data.Str(account,"userId")+"|"+Data.Str(Data.Obj(account,"workspaceRouting"),"chatgptAccountId");
            if(u.Plan!="")u.Plan=Char.ToUpperInvariant(u.Plan[0])+u.Plan.Substring(1);
            if(result==null){u.Problem="Usage unavailable";return u;}
            Map r=Data.Obj(Data.Obj(result,"rateLimitsByLimitId"),"codex")??Data.Obj(result,"rateLimits");
            u.Blocked=Object.Equals(Data.Value(result,"ordinaryUsageAllowed"),false)||Object.Equals(Data.Value(r,"spendControlReached"),true)||Data.Str(r,"rateLimitReachedType")!="";
            u.Resets=Data.Num(Data.Obj(result,"rateLimitResetCredits"),"availableCount");
            foreach(var name in new[]{"primary","secondary"}){
                Map w=Data.Obj(r,name);
                long mins=Data.Num(w,"windowDurationMins"),used=Data.Num(w,"usedPercent"),stamp=Data.Num(w,"resetsAt");
                if((mins!=300&&mins!=10080)||used<0||used>100)continue;
                var meter=new Meter{Left=100-(int)used};
                if(stamp>0&&stamp<253402214400L)meter.Reset=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(stamp);
                if(mins==300)u.Short=meter;else u.Week=meter;
            }
            u.Updated=DateTime.UtcNow;
            if(!u.Short.Current&&!u.Week.Current)u.Problem="No current 5h or 7d reading";
            return u;
        }
    }
}
