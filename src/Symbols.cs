using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Folio {
    internal static class Symbols {
        static readonly Dictionary<string,string> Paths = new Dictionary<string,string> {
            {"file","M5,2 L14,2 19,7 19,22 5,22 Z M14,2 V8 H19 M8,12 H16 M8,16 H14"},
            {"folder","M2,6 Q2,4 4,4 H9 L11,7 H20 Q22,7 22,9 V19 Q22,20 20,20 H4 Q2,20 2,18 Z"},
            {"book","M12,6 Q8,3 2,4 V19 Q8,18 12,21 Q16,18 22,19 V4 Q16,3 12,6 Z M12,6 V21"},
            {"edit","M4,16 L15,5 19,9 8,20 3,21 Z M15,5 L17,3 Q18,2 19,3 L21,5 Q22,6 21,7 L19,9"},
            {"code","M7,6 L2,12 7,18 M17,6 L22,12 17,18 M14,4 L10,20"},
            {"print","M6,8 V3 H18 V8 M6,17 H3 V9 H21 V17 H18 M6,14 H18 V21 H6 Z M17,11 H18"},
            {"theme","M4.8,8 A3.2,3.2 0 1 1 11.2,8 A3.2,3.2 0 1 1 4.8,8 M8,1 V2.2 M8,13.8 V15 M1,8 H2.2 M13.8,8 H15 M3.1,3.1 L3.9,3.9 M12.9,3.1 L12.1,3.9 M3.1,12.9 L3.9,12.1 M16.5,11.5 A5.5,5.5 0 1 0 22,17 A4.2,4.2 0 0 1 16.5,11.5 Z"},
            {"palette","M12,3 C6.5,3 2,7 2,12 C2,17 6.5,21 11.5,21 C13.2,21 14,19.9 13.7,18.6 C13.3,16.9 14.3,15.5 16,15.5 H18.5 C20.6,15.5 22,14 22,11.6 C22,6.7 17.5,3 12,3 Z M6.9,11.8 H7.1 M9.4,7.4 H9.6 M14.4,7.4 H14.6 M17.7,11 H17.9"},
            {"more","M4,12 H5 M11,12 H12 M18,12 H19"},
            {"panel","M3,4 H21 V20 H3 Z M9,4 V20"},
            {"outline","M8,5 H21 M8,12 H18 M8,19 H20 M3,5 H4 M3,12 H4 M3,19 H4"},
            {"save","M3,3 H17 L21,7 V21 H3 Z M7,3 V9 H16 V3 M7,21 V14 H17 V21"},
            {"plus","M12,5 V19 M5,12 H19"},
            {"collapse","M3,4 H21 V20 H3 Z M9,4 V20 M16,9 L13,12 16,15"},
            {"expand","M3,4 H21 V20 H3 Z M9,4 V20 M13,9 L16,12 13,15"},
            {"help","M12,2 A10,10 0 1 1 11.99,2 M9,9 Q9,6 12,6 Q16,6 15,10 C14,12 12,12 12,15 M12,18 L12.1,18"}
        };
        public static FrameworkElement Label(string icon,string text,double size=16) {
            var panel=new StackPanel { Orientation=Orientation.Horizontal };
            var path=new Path { Data=Geometry.Parse(Paths[icon]), StrokeThickness=1.65,
                StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round, StrokeLineJoin=PenLineJoin.Round };
            path.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding { Path=new PropertyPath("(0)", System.Windows.Documents.TextElement.ForegroundProperty), RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self) });
            var canvas=new Canvas { Width=24, Height=24 }; canvas.Children.Add(path);
            panel.Children.Add(new Viewbox { Child=canvas, Width=size, Height=size, VerticalAlignment=VerticalAlignment.Center });
            if (!string.IsNullOrEmpty(text)) panel.Children.Add(new TextBlock { Text=text, Margin=new Thickness(8,0,0,0), VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis });
            return panel;
        }
    }
}
