using System;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexKit {
static class Brand {
    static readonly DrawingImage vector=CreateVector();
    public static ImageSource VectorLogo {get{return vector;}}
    static Pen RoundPen(Brush brush,double width) {
        return new Pen(brush,width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
    }
    static DrawingImage CreateVector(){
        var group=new DrawingGroup();using(var dc=group.Open()){
            var tile=new SolidColorBrush(Color.FromRgb(32,43,61));
            var blue=new SolidColorBrush(Color.FromRgb(173,203,241));
            var cream=new SolidColorBrush(Color.FromRgb(249,244,233));
            var mint=new SolidColorBrush(Color.FromRgb(165,223,200));
            var ink=new SolidColorBrush(Color.FromRgb(40,74,72));
            dc.DrawRoundedRectangle(tile,null,new Rect(0,0,256,256),62,62);
            var loop=RoundPen(blue,17);
            dc.DrawGeometry(null,loop,Geometry.Parse("M143 202 C96 212 48 180 46 135 C43 91 76 54 120 51 C147 49 171 59 187 78"));
            dc.DrawGeometry(null,loop,Geometry.Parse("M187 52 L189 74 Q190 82 182 81 L160 78"));
            var face=RoundPen(cream,14);
            dc.DrawGeometry(null,face,Geometry.Parse("M89 99 L106 113 Q111 117 106 121 L90 135 M147 114 L147 116"));
            dc.DrawGeometry(null,RoundPen(cream,11),Geometry.Parse("M115 147 Q131 160 147 145"));
            dc.DrawEllipse(mint,null,new Point(185,184),36,36);
            dc.DrawGeometry(null,RoundPen(ink,11),Geometry.Parse("M168 183 L178 193 Q181 196 184 192 L203 172"));
        }group.Freeze();var image=new DrawingImage(group);image.Freeze();return image;
    }
    // The cover is drawn once at logical size and shared across DPI changes.
    internal static readonly DrawingImage OverviewArt=CreateOverviewArt();
    static DrawingImage CreateOverviewArt(){
        var group=new DrawingGroup();
        using(var dc=group.Open()){
            Func<string,Brush> fill=MorandiTheme.Solid;
            Func<string,string,Brush> wash=(a,b)=>new LinearGradientBrush(((SolidColorBrush)fill(a)).Color,((SolidColorBrush)fill(b)).Color,65);
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,320,170));
            var glow=new RadialGradientBrush(Color.FromArgb(84,45,181,186),Colors.Transparent);
            dc.DrawEllipse(glow,null,new Point(183,85),135,84);
            var wire=RoundPen(fill("#406AA9CF"),1);
            var star=fill("#536597B5");
            for(int i=0;i<12;i++){
                double x=16+i*26;
                for(int j=0;j<6;j++)
                    dc.DrawEllipse(star,null,new Point(x,18+j*26),1,1);
            }
            dc.DrawGeometry(null,wire,Geometry.Parse("M8 90 H60 L94 56 H141 M26 125 H72 L96 101 H128 M59 31 H97 L120 54 M217 46 H245 L265 26 H302 M213 118 H256 L280 94 H313 M172 132 L191 151 H255"));
            foreach(var dot in new[]{new Point(60,90),new Point(26,125),new Point(97,31),new Point(265,26),new Point(280,94),new Point(255,151)}){
                dc.DrawEllipse(fill("#274F66"),RoundPen(fill("#6CBEC7"),1),dot,3,3);
            }
            var plate=Geometry.Parse("M96 78 Q87 73 96 68 L165 36 Q174 32 183 36 L252 68 Q261 73 252 78 L183 110 Q174 114 165 110 Z");
            var edge=Geometry.Parse("M91.5 73 Q91 76 96 78 L165 110 Q174 114 183 110 L252 78 Q257 76 256.5 73 V80 Q257 83 252 85 L183 117 Q174 121 165 117 L96 85 Q91 83 91.5 80 Z");
            for(int i=2;i>=0;i--){
                dc.PushTransform(new TranslateTransform(0,10+i*16));
                dc.DrawGeometry(i==0?wash("#358C9A","#184360"):wash("#325379","#1C3456"),RoundPen(fill("#527FA5"),.8),edge);
                dc.DrawGeometry(i==0?wash("#387B89","#1A405E"):wash("#29516B","#1A314F"),RoundPen(fill(i==0?"#8FE5DA":"#7496C2"),1.2),plate);
                for(int k=0;k<3;k++)dc.DrawEllipse(fill(i==0?"#BAFFF0":"#92B1F0"),null,new Point(106+k*5,86.5+k*2.3),1.4,1.4);
                dc.Pop();
            }
            dc.PushTransform(new RotateTransform(-8,174,59));
            dc.DrawRoundedRectangle(fill("#5531436B"),null,new Rect(122,27,110,76),12,12);
            dc.DrawRoundedRectangle(wash("#213F55","#112137"),RoundPen(wash("#A4FFE8","#75A1EB"),1.8),new Rect(119,21,110,76),11,11);
            dc.DrawLine(wire,new Point(120,39),new Point(228,39));
            for(int i=0;i<3;i++)dc.DrawEllipse(fill(new[]{"#81E8D3","#89B5F8","#8995C6"}[i]),null,new Point(130+8*i,30.5),2,2);
            dc.DrawGeometry(null,RoundPen(fill("#9EFAE5"),4.2),Geometry.Parse("M148 53 L162 65 L148 77 M173 78 H193"));
            dc.Pop();
            var center=new Point(223,89);
            dc.DrawEllipse(fill("#123442"),null,center,18,18);
            dc.DrawEllipse(wash("#ACFFDF","#54D3C0"),null,center,15,15);
            dc.DrawGeometry(null,RoundPen(fill("#0E4248"),3),Geometry.Parse("M216 89 L221 94 L230 84"));
            dc.DrawGeometry(fill("#AEF7E8"),null,Geometry.Parse("M79 43 Q80 51 87 51 Q80 52 79 59 Q78 52 71 51 Q78 50 79 43 Z M269 58 Q270 64 275 64 Q270 65 269 70 Q268 65 263 64 Q268 63 269 58 Z"));
        }
        group.Freeze();
        var result=new DrawingImage(group);
        result.Freeze();
        return result;
    }
    public static BitmapFrame WindowIcon(){using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Brand.app.ico")){var decoder=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);var frame=decoder.Frames[decoder.Frames.Count-1];frame.Freeze();return frame;}}
    public static BitmapImage Logo() {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Brand.logo.png")) {
            if(stream==null)throw new InvalidOperationException("Missing logo resource");
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();image.Freeze();return image;
        }
    }
}
}
