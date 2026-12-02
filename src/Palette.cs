using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Folio {
    // All interface colours by role. The XAML refers to them as {DynamicResource Role}, so
    // switching the palette recolours every open window. Light is drawn by hand; dark and the
    // user's own palette are computed from three colours: page, text and side panel.
    internal sealed class Palette {
        internal const string DefaultPage="#F4ECD8";
        internal static readonly Palette Light=new Palette(new Dictionary<string,string> {
            {"Page","#FAF9F5"},{"Surface","#FFFFFF"},{"Bar","#FDFDFB"},{"Status","#F2F3EC"},{"Segment","#EDEFE8"},{"Wash","#EDF1E7"},{"Desk","#E4E8DF"},
            {"EditBar","#EAF0E5"},{"EditText","#42634F"},{"MenuHover","#EAF0E3"},
            {"Line","#E1E3DA"},{"Edge","#CBD6C6"},{"Rule","#CFD8CB"},{"QuoteBar","#81A381"},
            {"Text","#253732"},{"Ink","#293C33"},{"Soft","#344941"},{"Muted","#53695B"},{"Faint","#80907F"},{"Accent","#286341"},
            {"Selection","#92BA91"},{"Scroll","#7F9686"},{"Focus","#77A48D"},{"Tint","#186A9080"},{"Press","#31648972"},
            {"Primary","#D9E8CB"},{"PrimaryText","#244435"},
            {"Side","#203E35"},{"SideText","#E2EDE5"},{"SideStrong","#FFFFFF"},{"SideSoft","#B1C6B9"},{"SideLine","#456052"},{"SideSelected","#365A4F"},{"SideHover","#143F6857"},{"SideScroll","#C9DCCF"},
            {"InfoBar","#E3EEF6"},{"InfoLine","#C9DAE6"},{"InfoText","#24465C"},
            {"Tip","#2A4A3E"},{"TipText","#F2F6EE"},{"Saved","#749374"},{"Changed","#B07E3C"}
        });
        internal static readonly Palette Dark=MakeDark();
        internal static Palette Current=Light;

        readonly Dictionary<string,Color> colors=new Dictionary<string,Color>();
        readonly Dictionary<string,SolidColorBrush> brushes=new Dictionary<string,SolidColorBrush>();
        Palette() { }
        Palette(Dictionary<string,string> hex) { foreach (var pair in hex) Set(pair.Key,Parse(pair.Value).Value); }
        void Set(string role,Color color) {
            var brush=new SolidColorBrush(color); brush.Freeze(); colors[role]=color; brushes[role]=brush;
        }
        internal Brush this[string role] { get { return brushes[role]; } }
        internal Color ColorOf(string role) { return colors[role]; }
        internal bool IsDark { get { return DarkColor(colors["Page"]); } }

        static Palette MakeDark() {
            var p=Compute(Hex("#1C211F"),Hex("#DDE4DD"),Hex("#141A17"));
            p.Set("Primary",Hex("#A9CDB0")); p.Set("PrimaryText",Hex("#14261C")); p.Set("SideSelected",Hex("#2C4438"));
            return p;
        }
        // Null text or side means "choose it for me".
        internal static Palette Custom(Color page,Color? text,Color? side) {
            return Compute(page,text ?? TextFor(page),side ?? SideFor(page));
        }
        static Palette Compute(Color page,Color text,Color side) {
            bool dark=DarkColor(page); var p=new Palette(); Color pole=dark ? Colors.White : Colors.Black, far=dark ? Colors.Black : Colors.White;
            // A mid-tone page leaves little contrast to spare: its shades then move away from the text, not towards it.
            bool tight=Contrast(page,pole)<8; Func<double,Color> shade=k => Mix(page,tight ? far : text,k);
            Color surface=Mix(page,tight ? far : Colors.White,dark && !tight ? .06 : tight ? .15 : .65), wash=shade(.06), status=shade(.04), accent=Hex(dark ? "#8CC7A1" : "#286341");
            p.Set("Page",page); p.Set("Surface",surface); p.Set("Bar",Mix(page,surface,.6)); p.Set("Status",status);
            p.Set("Segment",shade(.08)); p.Set("Wash",wash); p.Set("Desk",shade(.1));
            accent=Readable(accent,tight ? page : wash,4.5);
            var editBar=tight ? shade(.12) : Mix(page,accent,.12); p.Set("EditBar",editBar); p.Set("EditText",Readable(Mix(text,accent,.4),editBar,4.5));
            p.Set("MenuHover",tight ? Mix(surface,far,.2) : Mix(surface,accent,.16));
            p.Set("Line",Mix(page,text,.13)); p.Set("Edge",Mix(page,text,.24)); p.Set("Rule",Mix(page,text,.22)); p.Set("QuoteBar",Mix(page,accent,.6));
            // The text is used exactly as chosen; only the shades derived from it are kept readable.
            p.Set("Text",text); p.Set("Ink",text); p.Set("Soft",Mix(text,page,.1));
            p.Set("Muted",Readable(Mix(text,page,.27),tight ? page : shade(.08),4.5)); p.Set("Faint",Readable(Mix(text,page,.42),surface,3)); p.Set("Accent",accent);
            p.Set("Selection",dark ? Hex("#6FB08A") : Hex("#92BA91")); p.Set("Scroll",Mix(text,page,.4)); p.Set("Focus",Mix(page,accent,.75));
            p.Set("Tint",Alpha(text,0x18)); p.Set("Press",Alpha(text,0x2C));
            Color sidePole=DarkColor(side) ? Colors.White : Colors.Black, sideText=Readable(Mix(sidePole,side,.12),side,4.5), selected=Mix(side,sideText,.18);
            p.Set("Side",side); p.Set("SideText",sideText); p.Set("SideStrong",Readable(sidePole,selected,4.5)); p.Set("SideSoft",Readable(Mix(sideText,side,.28),side,4.5));
            p.Set("SideLine",Mix(side,sideText,.2)); p.Set("SideSelected",selected); p.Set("SideHover",Alpha(sideText,0x14)); p.Set("SideScroll",sideText);
            // The main button takes the page colour where that stands out on the panel.
            var primary=Mix(Contrast(page,side)>=7 ? page : sideText,side,.14); p.Set("Primary",primary); p.Set("PrimaryText",Readable(side,primary,4.5));
            var info=Mix(page,Hex("#3E8DC0"),.15); p.Set("InfoBar",info); p.Set("InfoLine",Mix(page,Hex("#3E8DC0"),.35)); p.Set("InfoText",Readable(Hex(dark ? "#B9DAEE" : "#24465C"),info,4.5));
            var tip=dark ? Mix(page,Colors.White,.16) : DarkColor(side) ? side : Hex("#2A3330"); p.Set("Tip",tip); p.Set("TipText",Readable(Colors.White,tip,4.5));
            p.Set("Saved",Hex("#749374")); p.Set("Changed",Hex(dark ? "#D9A05B" : "#B07E3C"));
            return p;
        }

        internal static Color TextFor(Color page) {
            return Readable(Mix(DarkColor(page) ? Colors.White : Colors.Black,page,.15),page,7);
        }
        // A deep shade of the page's own hue; next to a dark page, a slightly darker one.
        internal static Color SideFor(Color page) {
            double h,s,v; ToHsv(page,out h,out s,out v);
            if (DarkColor(page)) return v<.1 ? Mix(page,Colors.White,.07) : Mix(page,Colors.Black,.3);
            return FromHsv(h,s<.015 ? .05 : Math.Max(.2,Math.Min(.48,s*3)),.25);
        }

        internal static void Use(Palette palette) {
            Current=palette;
            var set=new ResourceDictionary(); foreach (var pair in palette.brushes) set[pair.Key]=pair.Value;
            // One dictionary swapped as a whole: the interface updates once, not once per colour.
            var merged=Application.Current.Resources.MergedDictionaries;
            if (merged.Count==0) merged.Add(set); else merged[0]=set;
            foreach (Window window in Application.Current.Windows) TitleBar(window);
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        // The Windows title bar follows the page: dark above a dark page.
        internal static void TitleBar(Window window) {
            var handle=new WindowInteropHelper(window).Handle;
            if (handle==IntPtr.Zero) { window.SourceInitialized-=Initialized; window.SourceInitialized+=Initialized; return; }
            int dark=Current.IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(handle,20,ref dark,4)!=0) return; // before Windows 10 20H1
            SetWindowPos(handle,IntPtr.Zero,0,0,0,0,0x37); // redraw the frame; no move, size, order or focus change
        }
        static void Initialized(object sender,EventArgs e) { TitleBar((Window)sender); }

        internal static Color? Parse(string text) {
            text=(text ?? "").Trim().TrimStart('#'); uint value;
            if (text.Length==3) text=""+text[0]+text[0]+text[1]+text[1]+text[2]+text[2];
            if ((text.Length!=6 && text.Length!=8) || !UInt32.TryParse(text,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out value)) return null;
            return Color.FromArgb(text.Length==6 ? (byte)255 : (byte)(value>>24),(byte)(value>>16),(byte)(value>>8),(byte)value);
        }
        static Color Hex(string text) { return Parse(text).Value; }
        internal static string ToHex(Color c) { return "#"+c.R.ToString("X2")+c.G.ToString("X2")+c.B.ToString("X2"); }
        static Color Alpha(Color c,byte a) { return Color.FromArgb(a,c.R,c.G,c.B); }
        internal static Color Mix(Color a,Color b,double part) {
            Func<byte,byte,byte> at=(x,y) => (byte)Math.Round(x+(y-x)*part); return Color.FromRgb(at(a.R,b.R),at(a.G,b.G),at(a.B,b.B));
        }
        static double Channel(byte value) { double c=value/255.0; return c<=.03928 ? c/12.92 : Math.Pow((c+.055)/1.055,2.4); }
        static double Luminance(Color c) { return .2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B); }
        // WCAG contrast ratio, 1 to 21.
        internal static double Contrast(Color a,Color b) {
            double x=Luminance(a), y=Luminance(b); return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
        }
        internal static bool DarkColor(Color c) { return Contrast(c,Colors.White)>Contrast(c,Colors.Black); }
        // Moves a colour towards black or white until it can be read on the given background.
        static Color Readable(Color color,Color background,double minimum) {
            var pole=DarkColor(background) ? Colors.White : Colors.Black;
            for (int i=0;i<=20;i++) { var next=Mix(color,pole,i/20.0); if (Contrast(next,background)>=minimum) return next; }
            return pole;
        }
        // Hue 0–360, saturation and value 0–1.
        internal static void ToHsv(Color c,out double h,out double s,out double v) {
            double r=c.R/255.0, g=c.G/255.0, b=c.B/255.0, max=Math.Max(r,Math.Max(g,b)), d=max-Math.Min(r,Math.Min(g,b));
            h=d==0 ? 0 : max==r ? 60*((g-b)/d) : max==g ? 60*((b-r)/d+2) : 60*((r-g)/d+4);
            if (h<0) h+=360; s=max==0 ? 0 : d/max; v=max;
        }
        internal static Color FromHsv(double h,double s,double v) {
            h=((h%360)+360)%360/60; double c=v*s, x=c*(1-Math.Abs(h%2-1)), m=v-c;
            double r=h<1||h>=5 ? c : h<2||h>=4 ? x : 0, g=h<1 ? x : h<3 ? c : h<4 ? x : 0, b=h<2 ? 0 : h<3 ? x : h<5 ? c : x;
            return Color.FromRgb((byte)Math.Round((r+m)*255),(byte)Math.Round((g+m)*255),(byte)Math.Round((b+m)*255));
        }
    }
}
