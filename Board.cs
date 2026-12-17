using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;

namespace Orbit {
    sealed class Board {
        public const int W=832,H=644;
        public readonly Profiles P;
        public string Version="", Message="Looking for the ChatGPT desktop app...",Hint="Your existing Windows login stays in the first slot.";
        public bool Busy,Warning,Tracking;
        public string ScanStatus="Save your task to resume work after an interruption.";
        public int Hover=-1,Focus=-1;
        public HashSet<int> Open=new HashSet<int>(), Background=new HashSet<int>(), Ready=new HashSet<int>();
        public readonly Rectangle[] Hit=new Rectangle[15];
        public static Color C(string hex){return ColorTranslator.FromHtml("#"+hex);}
        public static readonly Color Bg=C("101318"),Panel=C("191e25"),White=C("f3f5f8"),Soft=C("a7b2c0"),Line=C("303944"),Mint=C("96eed5"),Amber=C("ffd392");
        public static readonly Color[] Accents={C("acc5ff"),Mint,C("e0b7fc"),C("ffb398"),C("f6d990")};
        public Board(Profiles p){
            P=p;
            for(int i=0;i<5;i++)Hit[i]=new Rectangle(20,101+i*73,282,65);
            Hit[5]=new Rectangle(345,202,217,44);
            Hit[6]=new Rectangle(574,202,212,44);
            Hit[7]=new Rectangle(695,103,91,30);
            Hit[8]=new Rectangle(345,373,128,35);
            Hit[9]=new Rectangle(483,373,118,35);
            Hit[10]=new Rectangle(611,373,175,35);
            Hit[11]=new Rectangle(614,19,91,32);
            Hit[12]=new Rectangle(716,19,96,32);
            Hit[13]=new Rectangle(644,297,142,32);
            Hit[14]=new Rectangle(586,494,200,44);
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
        public void Paint(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            using(var fill=new SolidBrush(Bg))g.FillRectangle(fill,0,0,W,H);
            Logo(g,38,35,1.05f);
            Txt(g,"Orbit",66,13,94,41,24,White,true);
            Txt(g,"1.2   /   ChatGPT desktop",151,17,248,35,14,Soft);
            Txt(g,Version==""?"":"App "+Version,408,17,205,35,13,Soft,false,true);
            Button(g,11,"Refresh");Button(g,12,"Details");
            Txt(g,"PROFILES",25,70,175,27,12,Soft,true);
            Txt(g,"1 - 5",237,69,61,27,12,Soft,false,true);
            int sel=P.Selected;
            for(int i=0;i<5;i++){
                Rectangle r=Hit[i];bool selected=i==sel;
                Color a=Accents[i];
                Card(g,r,selected?C("202d34"):Hover==i?C("222831"):Panel,11,selected?a:Line);
                Card(g,new Rectangle(34,r.Y+13,39,39),C("11161d"),12,C("323e49"));
                Txt(g,(i+1).ToString(),34,r.Y+12,39,39,17,a,true,true);
                Txt(g,P.Names[i],84,r.Y+7,195,26,16,White,true);
                string sub=i==0?"Windows default":Open.Contains(i)?"Window available":Background.Contains(i)?"Background only":Ready.Contains(i)?"Saved locally":"Separate profile";
                Txt(g,sub,84,r.Y+31,188,23,13,Open.Contains(i)?Mint:Soft);
                if(Open.Contains(i))using(var b=new SolidBrush(Mint))g.FillEllipse(b,279,r.Y+39,7,7);
            }
            Card(g,new Rectangle(321,76,491,193),Panel,13,Line);
            Txt(g,sel==0?"WINDOWS DEFAULT":"PROFILE  "+(sel+1),344,99,307,29,12,Accents[sel],true);
            Button(g,7,"Rename");
            Txt(g,P.Names[sel],342,128,448,39,25,White,true);
            string detail=sel==0?"Uses your normal ChatGPT shortcut.":P.IsChecked(sel,Version)?"You checked this profile on this app version.":"Choose the workspace inside ChatGPT.";
            Txt(g,detail,344,165,445,26,14,Soft);
            Button(g,5,Busy?"Working...":Open.Contains(sel)?"Focus window":Background.Contains(sel)?"Reopen window":sel==0?"Open default":"Open profile",true);
            Button(g,6,P.IsChecked(sel,Version)?"Review account":"I checked the account");
            Card(g,new Rectangle(321,284,491,174),Panel,13,Line);
            Txt(g,"Local project",344,299,288,31,18,White,true);
            Button(g,13,"Project thread");
            Txt(g,P.Folder==""?"Choose a folder to use across profiles":P.Folder,344,331,446,28,14,P.Folder==""?Soft:Mint);
            Button(g,8,"Choose folder"); Button(g,9,"Copy path");Button(g,10,"Handoff note");
            Txt(g,"In Codex, press Ctrl+O and paste the folder path.",344,415,449,29,13,Soft);
            Card(g,new Rectangle(20,474,792,84),C("19262b"),13,C("30514d"));
            using(var pen=new Pen(Mint,2)){
                g.DrawLine(pen,50,505,50,527);
                using(var b=new SolidBrush(Mint)){
                    g.FillEllipse(b,46,500,8,8);g.FillEllipse(b,46,524,8,8);
                }
                g.DrawLine(pen,51,517,61,509);g.DrawEllipse(pen,59,503,7,7);
            }
            Txt(g,"Checkpoints",87,486,170,30,18,White,true);
            if(Tracking)Txt(g,"AUTO",246,488,76,25,11,Mint,true);
            Txt(g,ScanStatus,87,517,485,27,13,Soft);
            Button(g,14,"Continue project",true);
            using(var pen=new Pen(Line))g.DrawLine(pen,20,577,812,577);
            using(var b=new SolidBrush(Warning?Amber:Mint))g.FillEllipse(b,26,598,8,8);
            Txt(g,Message,43,585,764,29,14,Warning?Amber:White,true);
            Txt(g,Hint,43,609,764,23,13,Soft);
            if(Focus>=0)using(var p=new Pen(White,1){DashStyle=DashStyle.Dot}){
                var r=Hit[Focus];r.Inflate(3,3);g.DrawRectangle(p,r);
            }
        }
    }
}
