using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace Orbit {
    sealed class Board {
        public const int W=972,H=680;
        public readonly Profiles P;
        public string Version="", Message="Looking for the ChatGPT desktop app...",Hint="Your existing Windows login stays in the first slot.";
        public bool Busy,Warning,Tracking,Single=false,Checking;
        public int Threshold=15;
        public Usage[] Stats=System.Linq.Enumerable.Range(0,5).Select(i=>new Usage()).ToArray();
        public string Renewal="";
        public string ScanStatus="Project chat keeps a local conversation for all five profiles.";
        public int Hover=-1,Focus=-1;
        public HashSet<int> Open=new HashSet<int>(), Background=new HashSet<int>(), Ready=new HashSet<int>();
        public readonly Rectangle[] Hit=new Rectangle[22];
        public static Color C(string hex){return ColorTranslator.FromHtml("#"+hex);}
        public static readonly Color Bg=C("101318"),Panel=C("191e25"),White=C("f3f5f8"),Soft=C("a7b2c0"),Line=C("303944"),Mint=C("96eed5"),Amber=C("ffd392");
        public static readonly Color[] Accents={C("acc5ff"),Mint,C("e0b7fc"),C("ffb398"),C("f6d990")};
        public Board(Profiles p){
            P=p;
            for(int i=0;i<5;i++)Hit[i]=new Rectangle(24,110+i*98,290,88);
            Hit[5]=new Rectangle(358,275,277,39);
            Hit[6]=new Rectangle(645,275,279,39);
            Hit[7]=new Rectangle(836,102,88,31);
            Hit[8]=new Rectangle(505,433,132,37);
            Hit[9]=new Rectangle(754,433,90,37);
            Hit[10]=new Rectangle(847,433,77,37);
            Hit[11]=new Rectangle(649,21,87,33);
            Hit[12]=new Rectangle(744,21,83,33);
            Hit[13]=new Rectangle(646,433,99,37);
            Hit[14]=new Rectangle(358,531,251,43);
            Hit[15]=new Rectangle(835,21,113,33);
            Hit[16]=new Rectangle(358,433,138,37);
            Hit[17]=new Rectangle(620,531,304,43);
            Hit[18]=new Rectangle(824,361,100,32);
            Hit[19]=new Rectangle(207,21,165,33);
            Hit[21]=new Rectangle(542,21,99,33);
            Hit[20]=new Rectangle(380,21,145,33);
        }
        public int At(Point p){for(int i=0;i<Hit.Length;i++)if(Hit[i].Contains(p))return i;return -1;}
        static GraphicsPath Round(Rectangle r,float curve){
            float d=curve*2;
            var path=new GraphicsPath();
            path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        static void Card(Graphics g,Rectangle r,Color fill,int curve,Color edge){
            using(var path=Round(r,curve))using(var b=new SolidBrush(fill))using(var pen=new Pen(edge)){
                g.FillPath(b,path);g.DrawPath(pen,path);
            }
        }
        static void Txt(Graphics g,string s,int x,int y,int w,int h,int size,Color color,bool bold=false,bool center=false){
            using(var font=new Font(Environment.OSVersion.Platform==PlatformID.Win32NT?"Segoe UI":"DejaVu Sans",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var br=new SolidBrush(color))
            using(var fmt=new StringFormat{Alignment=center?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
                g.DrawString(s,font,br,new RectangleF(x,y,w,h),fmt);
            }
        }
        public static void Logo(Graphics g,float x,float y,float scale){
            var s=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);g.RotateTransform(-36);
            using(var a=new Pen(Mint,2.4f))using(var b=new SolidBrush(Mint)){
                g.DrawEllipse(a,-17,-8,34,16);g.FillEllipse(b,-4,-4,8,8);g.FillEllipse(b,8,-9,6,6);
            }
            g.Restore(s);
        }
        void Button(Graphics g,int i,string s,bool primary=false){
            Color fill=primary?(Hover==i?C("c3f7e8"):Mint):(Hover==i?C("36424e"):C("222934"));
            var r=Hit[i];Card(g,r,fill,8,primary?fill:Line);
            Txt(g,s,r.X,r.Y,r.Width,r.Height,i==5?15:13,primary?Bg:White,true,true);
        }
        void Gauge(Graphics g,int x,Meter m,string title) {
            Txt(g,title,x,172,155,23,13,Soft,true);
            Txt(g,m.Percent,x+180,168,88,29,18,m.Current&&m.Left<=Threshold?Amber:White,true,true);
            Card(g,new Rectangle(x,204,266,6),Line,3,Line);
            if(m.Current&&m.Left>0){
                var color=m.Left<=Threshold?Amber:Mint;
                Card(g,new Rectangle(x,204,Math.Max(6,m.Left*266/100),6),color,3,color);
            }
            Txt(g,m.Next,x,214,275,26,12,Soft);
        }
        public void Paint(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            using(var fill=new SolidBrush(Bg))g.FillRectangle(fill,0,0,W,H);
            Logo(g,43,37,1.18f);
            Txt(g,"Orbit",71,16,82,41,25,White,true);
            Txt(g,"2.0.1",148,20,55,34,13,Mint,true);
            Button(g,19,"Separate windows",!Single);Button(g,20,"Switch login",Single);
            Button(g,21,Checking?"Checking…":"Usage");Button(g,11,"Refresh");Button(g,12,"Details");Button(g,15,"Settings");
            Txt(g,"PROFILES",26,77,178,23,12,Soft,true);
            Txt(g,"1 – 5",243,77,68,23,12,Soft,false,true);
            int sel=P.Selected;
            for(int i=0;i<5;i++){
                Rectangle r=Hit[i];bool selected=i==sel;
                Color a=Accents[i];
                Card(g,r,selected?C("202d34"):Hover==i?C("222831"):Panel,11,selected?a:Line);
                Card(g,new Rectangle(39,r.Y+19,43,46),C("11161d"),11,C("323e49"));
                Txt(g,(i+1).ToString(),39,r.Y+19,43,46,17,a,true,true);
                Txt(g,P.Names[i],94,r.Y+8,199,25,16,White,true);
                string sub=i==0?"Windows default":Open.Contains(i)?"Window open":Background.Contains(i)?"In background":Ready.Contains(i)?"Saved locally":"Separate profile";
                Txt(g,Stats[i].Plan!=""?Stats[i].Plan+"   /   "+sub:sub,94,r.Y+32,203,22,12,Open.Contains(i)?Mint:Soft);
                Txt(g,Stats[i].Compact,94,r.Y+54,202,22,13,a,true);
            }
            Card(g,new Rectangle(334,78,614,258),Panel,14,Line);
            var u=Stats[sel];
            Txt(g,Single?(sel==0?"DEFAULT LOGIN    /    PROFILE 01":"SEPARATE PROFILE 0"+(sel+1)+"    /    SWITCH AFFECTS 01"):"PROFILE  0"+(sel+1),358,90,467,23,12,Accents[sel],true);
            Button(g,7,"Rename");
            Txt(g,P.Names[sel],356,110,465,37,24,White,true);
            string detail=u.LocalOnly?"Last local session · account unverified":u.Plan==""?(u.Problem!=""?u.Problem:"Click Usage for limits, resets and connection help."):u.Plan+(u.Workspace==""?"":"   /   "+u.Workspace);
            if(Renewal!="")detail+="     ·     Reminder  "+Renewal;
            Txt(g,detail,358,144,566,22,13,Soft);
            Gauge(g,358,u.Short,u.Short.Title("Primary")+" left");Gauge(g,652,u.Week,u.Week.Title("Secondary")+" left");
            string reading=u.LocalOnly?"Estimate from "+u.Updated.ToLocalTime().ToString("d MMM, HH:mm")+"   ·   Open Usage for details":u.Updated==DateTime.MinValue?(Checking?"Checking Codex…":"") :("Checked "+u.Updated.ToLocalTime().ToString("HH:mm")+(u.Resets<0?"":"    /    "+u.Resets+" resets available"));
            Txt(g,u.Blocked?"Usage limit reported. Review your project before a handoff.":u.LocalOnly?reading:u.Problem!=""?(u.Plan!=""?u.Problem:"Open Usage for details and next steps."):reading,358,237,570,26,13,u.Blocked?Amber:Soft);
            Button(g,5,Busy?"Working…":Single?"Default login vault":Open.Contains(sel)?"Focus window":Background.Contains(sel)?"Reopen window":sel==0?"Open ChatGPT":"Open profile",true);
            Button(g,6,Single?"Open default window":sel==0?"Check account":P.IsChecked(sel,Version)?"Review account":"I checked the account");
            Card(g,new Rectangle(334,350,614,248),Panel,14,Line);
            Txt(g,"Shared project",357,359,366,36,20,White,true);
            Button(g,18,"Recent");
            Txt(g,P.Folder==""?"Create a project or open an existing folder.":P.Folder,358,395,563,28,14,P.Folder==""?Soft:Mint);
            Button(g,16,"New project");Button(g,8,"Open folder");Button(g,13,"Notes");Button(g,9,"Path");Button(g,10,"Draft");
            Txt(g,Tracking?"Tracking    ·    "+ScanStatus:ScanStatus,358,486,565,25,13,Tracking?Mint:Soft);
            Button(g,14,"Desktop handoff");Button(g,17,"Project chat   →",true);
            using(var pen=new Pen(Line))g.DrawLine(pen,24,615,948,615);
            using(var b=new SolidBrush(Warning?Amber:Mint))g.FillEllipse(b,28,635,8,8);
            Txt(g,Message,46,625,896,28,14,Warning?Amber:White,true);
            Txt(g,Hint,46,650,896,21,13,Soft);
            if(Focus>=0)using(var p=new Pen(White,1){DashStyle=DashStyle.Dot}){
                var r=Hit[Focus];r.Inflate(3,3);g.DrawRectangle(p,r);
            }
        }
    }
}
