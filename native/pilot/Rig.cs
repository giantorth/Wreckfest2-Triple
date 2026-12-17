using System;
using System.Windows;
using System.Windows.Media;

// Original, resolution-independent panoramic illustration. The same track
// is clipped to the three panels so its horizon crosses both bezels.
static class RigArt {
    static Color C(string s){return (Color)ColorConverter.ConvertFromString(s);}
    static Brush B(string s){return new SolidColorBrush(C(s));}
    static Brush Gradient(Point a,Point b,params string[] colors){
        var g=new LinearGradientBrush{StartPoint=a,EndPoint=b};
        for(int i=0;i<colors.Length;i++)g.GradientStops.Add(new GradientStop(C(colors[i]),(double)i/(colors.Length-1)));
        return g;
    }
    static Brush Down(params string[] c){return Gradient(new Point(0,0),new Point(0,1),c);}
    static void P(DrawingContext dc,string path,Brush b){dc.DrawGeometry(b,null,Geometry.Parse(path));}
    static void Line(DrawingContext dc,double x,double y,double x2,double y2,string color,double w){
        dc.DrawLine(new Pen(B(color),w),new Point(x,y),new Point(x2,y2));
    }
    static void Panorama(DrawingContext d){
        d.DrawRectangle(Down("#1F0411","#780724","#FF2733","#FF7952"),null,new Rect(0,0,500,89));
        d.DrawEllipse(new RadialGradientBrush(C("#FFFFE2"),C("#00FF6022")),null,new Point(261,80),93,40);
        d.DrawEllipse(B("#FFF4DC"),null,new Point(261,80),11,11);
        P(d,"M0,53 L67,64 94,63 171,75 0,66 Z M500,35 L333,69 500,45 Z M312,59 L400,28 428,24 Z",B("#40FFA393"));
        P(d,"M0,37 L86,66 107,64 139,72 174,68 184,72 198,70 227,80 239,76 269,82 302,72 318,74 342,62 350,64 379,56 410,62 500,36 V95 H0Z",B("#9921091A"));
        P(d,"M0,47 L85,72 102,70 135,78 181,76 202,81 246,85 280,83 324,77 337,79 395,60 439,68 500,50 V94 H0Z",B("#280C18"));
        for(int i=0;i<40;i++){
            double x=12*i, h=Math.Abs(x-250)/12;
            Line(d,x,88,x,84-h,"#31121B",.9);
            Line(d,x,84-h,x+4,84-h,"#FF8D79",1);
        }
        d.DrawRectangle(Down("#1D1019","#401321","#080910","#28101B"),null,new Rect(0,86,500,95));
        P(d,"M0,81 L239,86 0,131Z M500,75 L285,86 500,116Z",B("#AF0A28"));
        P(d,"M0,75 L239,86 0,98Z M500,71 L285,86 500,93Z",B("#240814"));
        P(d,"M0,89 L238,86 0,101Z M500,86 L283,86 500,99Z",B("#FC1F37"));
        P(d,"M0,94 L220,86 0,97Z M500,90 L289,86 500,96Z",B("#FFE3CF"));
        P(d,"M0,135 Q158,97 235,88 Q245,86 263,86 Q191,91 0,155Z",B("#FF203D"));
        P(d,"M0,148 Q151,98 247,87 Q170,98 0,157Z",B("#FFE7DB"));
        P(d,"M500,121 Q248,92 274,87 Q252,93 500,142Z",B("#FF1F34"));
        P(d,"M500,136 Q261,94 274,90 Q246,91 500,144Z",B("#FFDBCB"));
        P(d,"M66,172 Q173,104 251,88 Q185,104 83,172Z M202,150 L224,115 218,146Z M319,125 L281,93 333,126Z",B("#55FF4C67"));
        for(int i=0;i<15;i++){
            double t=i*i/220.0;
            Line(d,246-245*t,87+35*t,220-245*t,89+40*t,"#FF7480",.6+i*.09);
            Line(d,290+195*t,88+19*t,299+211*t,89+22*t,"#FFBAC0",.6+i*.07);
        }
        P(d,"M225,162 L237,124 240,124 237,162Z M241,111 L246,101 247,101 244,111Z M249,98 L252,94 253,94 251,98Z",B("#F5D1C9"));
        P(d,"M-5,0 H500 L0,65Z",B("#14FFFFFF"));
    }
    public static ImageSource Make(){
        var group=new DrawingGroup();
        using(var d=group.Open()){
            d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,500,190));
            d.DrawEllipse(new RadialGradientBrush(C("#77FF112D"),C("#00BA0016")),null,new Point(257,157),243,30);
            var chrome=Gradient(new Point(0,0),new Point(.85,1),"#F6E5E5","#4C4448","#0F1015","#96888C","#34292D");
            foreach(int x in new[]{86,250,414}){
                d.PushTransform(new TranslateTransform(x, x==250 ? -10 : 0));
                P(d,"M-9,127 L9,127 10,161 58,175 54,178 0,169 -54,178 -58,175 -10,161Z",chrome);
                P(d,"M-6,130 L9,130 9,162 44,173 0,167 -47,175 -6,162Z",B("#240E17"));
                Line(d,-50,176,0,167,"#EB6A78",.9);
                d.Pop();
            }
            string[] sides={"M8,13 Q8,7 14,8 L155,28 V137 L15,164 Q8,165 8,159Z","M161,27 H339 V138 H161Z","M345,28 L486,8 Q492,7 492,13 V159 Q492,165 485,164 L345,137Z"};
            string[] panels={"M14,14 L150,32 V132 L14,158Z","M166,32 H334 V133 H166Z","M350,32 L486,14 V158 L350,132Z"};
            for(int i=0;i<3;i++){
                var edge=Geometry.Parse(sides[i]);
                d.PushTransform(new TranslateTransform(i==2?4:-3,3));
                d.DrawGeometry(Down("#FFD8D8","#3A2531","#18151C","#79091C"),null,edge);
                d.Pop();
                d.DrawGeometry(B("#101017"),new Pen(chrome,2.2),edge);
                var screen=Geometry.Parse(panels[i]);
                d.PushClip(screen);
                Panorama(d);
                d.Pop();
                d.DrawGeometry(null,new Pen(B("#5CF99798"),.85),screen);
            }
            Line(d,238,136,262,136,"#FF2544",1.3);
        }
        var image=new DrawingImage(group);image.Freeze();return image;
    }
}