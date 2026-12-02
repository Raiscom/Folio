using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Folio {
    // The user's own colours. Null text or side: chosen automatically from the page.
    internal struct ColorSet {
        internal Color Page; internal Color? Text, Side;
        internal Palette ToPalette() { return Palette.Custom(Page,Text,Side); }
    }

    // "Свои цвета": ready-made backgrounds, a colour field and a HEX box. Every change is
    // shown in the main window at once; closing without "Готово" brings the old colours back.
    internal sealed class ColorDialog {
        const string Layout = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
 Title='Свои цвета' Width='440' SizeToContent='Height' ResizeMode='NoResize' WindowStartupLocation='Manual' ShowInTaskbar='False'
 Background='{DynamicResource Page}' FontFamily='Segoe UI' FontSize='14' Foreground='{DynamicResource Text}' UseLayoutRounding='True' TextOptions.TextFormattingMode='Display'>
 <StackPanel Margin='24,20,24,20'>
  <TextBlock Text='Готовые варианты' FontWeight='SemiBold'/>
  <WrapPanel x:Name='Presets' Margin='-5,8,-5,0'/>
  <Border Margin='0,18,0,0' Background='{DynamicResource Segment}' Padding='3' CornerRadius='7' HorizontalAlignment='Left'>
   <StackPanel Orientation='Horizontal'><Button x:Name='PickPage' Content='Фон'/><Button x:Name='PickText' Content='Текст'/><Button x:Name='PickSide' Content='Боковая панель'/></StackPanel>
  </Border>
  <Border x:Name='Field' Margin='0,12,0,0' Height='170' Focusable='True' Cursor='Cross' BorderThickness='1' BorderBrush='{DynamicResource Edge}' ToolTip='Насыщенность и яркость'>
   <Grid ClipToBounds='True'>
    <Rectangle x:Name='FieldHue'/>
    <Rectangle><Rectangle.Fill><LinearGradientBrush StartPoint='0,0' EndPoint='1,0'><GradientStop Color='#FFFFFFFF' Offset='0'/><GradientStop Color='#00FFFFFF' Offset='1'/></LinearGradientBrush></Rectangle.Fill></Rectangle>
    <Rectangle><Rectangle.Fill><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#00000000' Offset='0'/><GradientStop Color='#FF000000' Offset='1'/></LinearGradientBrush></Rectangle.Fill></Rectangle>
    <Canvas><Ellipse x:Name='FieldMark' Width='14' Height='14' Stroke='#FFFFFF' StrokeThickness='2'><Ellipse.Effect><DropShadowEffect BlurRadius='4' ShadowDepth='0' Opacity='.9' Color='#000000'/></Ellipse.Effect></Ellipse></Canvas>
   </Grid>
  </Border>
  <Border x:Name='Hue' Margin='0,10,0,0' Height='18' Focusable='True' Cursor='Hand' BorderThickness='1' BorderBrush='{DynamicResource Edge}' ToolTip='Оттенок'>
   <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='1,0'>
    <GradientStop Color='#FF0000' Offset='0'/><GradientStop Color='#FFFF00' Offset='.1667'/><GradientStop Color='#00FF00' Offset='.3333'/><GradientStop Color='#00FFFF' Offset='.5'/><GradientStop Color='#0000FF' Offset='.6667'/><GradientStop Color='#FF00FF' Offset='.8333'/><GradientStop Color='#FF0000' Offset='1'/>
   </LinearGradientBrush></Border.Background>
   <Canvas><Rectangle x:Name='HueMark' Width='6' Height='16' Stroke='#FFFFFF' StrokeThickness='2'><Rectangle.Effect><DropShadowEffect BlurRadius='4' ShadowDepth='0' Opacity='.9' Color='#000000'/></Rectangle.Effect></Rectangle></Canvas>
  </Border>
  <DockPanel Margin='0,12,0,0' Height='34'>
   <Button x:Name='Auto' DockPanel.Dock='Right' Content='Подобрать автоматически' ToolTip='Folio выберет цвет под фон страницы'/>
   <Border x:Name='Sample' Width='34' CornerRadius='5' BorderThickness='1' BorderBrush='{DynamicResource Edge}'/>
   <TextBox x:Name='Hex' Width='96' Margin='8,0,0,0' MaxLength='9' HorizontalAlignment='Left' VerticalContentAlignment='Center' Padding='7,2' FontFamily='Consolas' FontSize='15'
    Background='{DynamicResource Surface}' Foreground='{DynamicResource Text}' CaretBrush='{DynamicResource Text}' BorderBrush='{DynamicResource Edge}' ToolTip='Код цвета, например #F4ECD8'/>
  </DockPanel>
  <TextBlock x:Name='Contrast' Margin='0,12,0,0' TextWrapping='Wrap' FontSize='13' Foreground='{DynamicResource Muted}'/>
  <StackPanel Orientation='Horizontal' HorizontalAlignment='Right' Margin='0,18,0,0'>
   <Button x:Name='Done' Content='Готово' IsDefault='True' Background='{DynamicResource Primary}' Foreground='{DynamicResource PrimaryText}' FontWeight='SemiBold' Padding='18,6'/>
   <Button x:Name='Cancel' Content='Отмена' IsCancel='True' Margin='8,0,0,0'/>
  </StackPanel>
 </StackPanel>
</Window>";
        static readonly string[,] Ready = {
            {"Сепия",Palette.DefaultPage},{"Серый","#E9EAEC"},{"Голубой","#E6EFF5"},{"Мятный","#E3F0E6"},
            {"Розовый","#F6E9E8"},{"Графит","#2B2E32"},{"Полночь","#16202E"},{"Чёрный","#000000"}
        };

        readonly Window window;
        readonly Action<ColorSet> preview;
        ColorSet colors;
        int target;                 // 0 page, 1 text, 2 side panel
        double hue, saturation, value;
        bool typing, accepted;

        // Null when cancelled.
        internal static ColorSet? Show(Window owner,ColorSet start,Action<ColorSet> preview) {
            var dialog=new ColorDialog(owner,start,preview);
            dialog.window.ShowDialog();
            return dialog.accepted ? dialog.colors : (ColorSet?)null;
        }
        T Get<T>(string name) where T:class { return (T)window.FindName(name); }

        ColorDialog(Window owner,ColorSet start,Action<ColorSet> preview) {
            this.preview=preview; colors=start;
            window=(Window)XamlReader.Parse(Layout);
            window.Owner=owner; window.Icon=owner.Icon; Palette.TitleBar(window); Place(owner);
            for (int i=0;i<Ready.GetLength(0);i++) {
                var page=Palette.Parse(Ready[i,1]).Value; var look=Palette.Custom(page,null,null);
                var button=new Button { Width=86,Height=40,MinHeight=0,Margin=new Thickness(5,4,5,4),Padding=new Thickness(0),BorderThickness=new Thickness(1),
                    Content=Ready[i,0],FontSize=13,Background=look["Page"],Foreground=look["Text"],BorderBrush=look["Edge"],ToolTip=Ready[i,1] };
                button.Click+=delegate { colors=new ColorSet { Page=page }; Select(0); preview(colors); };
                Get<WrapPanel>("Presets").Children.Add(button);
            }
            Get<Button>("PickPage").Click+=delegate { Select(0); };
            Get<Button>("PickText").Click+=delegate { Select(1); };
            Get<Button>("PickSide").Click+=delegate { Select(2); };
            Get<Button>("Auto").Click+=delegate { if (target==1) colors.Text=null; else colors.Side=null; Select(target); preview(colors); };
            Get<Button>("Done").Click+=delegate { accepted=true; window.Close(); };
            var field=Get<Border>("Field"); var strip=Get<Border>("Hue");
            Drag(field,delegate(double x,double y) { saturation=x; value=1-y; });
            Drag(strip,delegate(double x,double y) { hue=x*359.9; });
            field.KeyDown+=delegate(object s,KeyEventArgs e) {
                double step=.02;
                if (e.Key==Key.Left) saturation-=step; else if (e.Key==Key.Right) saturation+=step;
                else if (e.Key==Key.Down) value-=step; else if (e.Key==Key.Up) value+=step; else return;
                saturation=Limit(saturation); value=Limit(value); e.Handled=true; Changed(true);
            };
            strip.KeyDown+=delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Left) hue=Math.Max(0,hue-3); else if (e.Key==Key.Right) hue=Math.Min(359.9,hue+3); else return;
                e.Handled=true; Changed(true);
            };
            Get<TextBox>("Hex").TextChanged+=delegate {
                if (typing) return;
                var parsed=Palette.Parse(Get<TextBox>("Hex").Text); if (parsed==null) return;
                var opaque=Color.FromRgb(parsed.Value.R,parsed.Value.G,parsed.Value.B);
                FromColor(opaque); Store(opaque); Marks(false); preview(colors);
            };
            // Opening the dialog already shows the own colours, whichever mode was on.
            window.Loaded+=delegate { Select(0); preview(colors); };
        }
        // At the right edge of the main window, so the text stays visible while choosing.
        void Place(Window owner) {
            var source=PresentationSource.FromVisual(owner);
            var corner=source.CompositionTarget.TransformFromDevice.Transform(owner.PointToScreen(new Point(owner.ActualWidth,0)));
            window.Left=corner.X-window.Width-40; window.Top=corner.Y+70;
        }
        static double Limit(double v) { return Math.Max(0,Math.Min(1,v)); }
        void Drag(Border surface,Action<double,double> pick) {
            Action<MouseEventArgs> move=delegate(MouseEventArgs e) {
                var p=e.GetPosition(surface); pick(Limit(p.X/surface.ActualWidth),Limit(p.Y/surface.ActualHeight)); Changed(true);
            };
            surface.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) { surface.Focus(); surface.CaptureMouse(); move(e); e.Handled=true; };
            surface.MouseMove+=delegate(object s,MouseEventArgs e) { if (surface.IsMouseCaptured) move(e); };
            surface.MouseLeftButtonUp+=delegate { surface.ReleaseMouseCapture(); };
        }
        Color Shown() {
            return target==0 ? colors.Page : target==1 ? colors.Text ?? Palette.TextFor(colors.Page) : colors.Side ?? Palette.SideFor(colors.Page);
        }
        void Store(Color color) { if (target==0) colors.Page=color; else if (target==1) colors.Text=color; else colors.Side=color; }
        void FromColor(Color color) {
            double h; Palette.ToHsv(color,out h,out saturation,out value);
            // Grey has no hue of its own: keep the slider where it was.
            if (saturation>0) hue=h;
        }
        void Select(int which) {
            target=which;
            var names=new[]{"PickPage","PickText","PickSide"};
            for (int i=0;i<names.Length;i++) {
                var b=Get<Button>(names[i]); bool on=i==which;
                if (on) b.SetResourceReference(Control.BackgroundProperty,"Surface"); else b.Background=Brushes.Transparent;
                if (on) b.SetResourceReference(Control.BorderBrushProperty,"Rule"); else b.BorderBrush=Brushes.Transparent;
                b.FontWeight=on ? FontWeights.SemiBold : FontWeights.Normal;
            }
            FromColor(Shown()); Marks(true);
        }
        void Changed(bool text) { Store(Palette.FromHsv(hue,saturation,value)); Marks(text); preview(colors); }
        void Marks(bool text) {
            var color=Shown(); var field=Get<Border>("Field"); var strip=Get<Border>("Hue");
            Get<Rectangle>("FieldHue").Fill=new SolidColorBrush(Palette.FromHsv(hue,1,1));
            var mark=Get<Ellipse>("FieldMark"); Canvas.SetLeft(mark,saturation*(field.ActualWidth-2)-7); Canvas.SetTop(mark,(1-value)*(field.ActualHeight-2)-7);
            Canvas.SetLeft(Get<Rectangle>("HueMark"),hue/360*(strip.ActualWidth-2)-3);
            Get<Border>("Sample").Background=new SolidColorBrush(color);
            if (text) { typing=true; Get<TextBox>("Hex").Text=Palette.ToHex(color); typing=false; }
            bool chosen=target==1 ? colors.Text!=null : target==2 && colors.Side!=null;
            var auto=Get<Button>("Auto"); auto.Visibility=target==0 ? Visibility.Collapsed : Visibility.Visible;
            auto.IsEnabled=chosen; auto.Content=chosen ? "Подобрать автоматически" : "Подобран автоматически";
            double contrast=Palette.Contrast(colors.Page,colors.Text ?? Palette.TextFor(colors.Page));
            Get<TextBlock>("Contrast").Text="Контраст текста и фона "+contrast.ToString("0.0")+" : 1 — "+
                (contrast>=7 ? "читается хорошо." : contrast>=4.5 ? "читается нормально." : "читать будет трудно. Измените цвет текста или нажмите «Подобрать автоматически».");
        }
    }
}
