using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;

namespace Folio {
    // "About Folio": the author's copyright up front. The licences of the bundled
    // libraries (Markdig: BSD-2-Clause, .NET packages: MIT) must travel with the
    // program, so they stay one click away rather than on the first screen.
    internal static class About {
        internal const string Copyright = "© 2026 Talulah (Raiscom)";
        internal const string Home = "https://github.com/Raiscom/Folio";
        const string Layout = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
 Title='О программе Folio' Width='520' SizeToContent='Height' ResizeMode='NoResize' WindowStartupLocation='CenterOwner' ShowInTaskbar='False'
 Background='#FAF9F5' FontFamily='Segoe UI' FontSize='14' Foreground='#253732' UseLayoutRounding='True' TextOptions.TextFormattingMode='Display'>
 <StackPanel Margin='34,30,34,26'>
  <StackPanel Orientation='Horizontal'>
   <Border Background='#DCE9CC' Width='52' Height='52' CornerRadius='13'>
    <Viewbox Margin='11'><Path Fill='#264A3E' Data='M1,3 C5,2 9,3 12,6 L12,22 C9,19 5,18 1,19 Z M14,6 C17,3 21,2 25,3 L25,19 C21,18 17,19 14,22 Z'/></Viewbox>
   </Border>
   <StackPanel Margin='16,0,0,0' VerticalAlignment='Center'>
    <TextBlock Text='Folio' FontFamily='Georgia' FontSize='32' Foreground='#203E35'/>
    <TextBlock x:Name='Version' Foreground='#6E7B73' FontSize='13'/>
   </StackPanel>
  </StackPanel>
  <TextBlock Margin='0,20,0,0' TextWrapping='Wrap' Foreground='#344941'
   Text='Переносимая программа для чтения, правки и печати Markdown. Один файл, без установки.'/>
  <Border Margin='0,20,0,0' Background='#EDF1E7' CornerRadius='8' Padding='16,13'>
   <StackPanel>
    <TextBlock x:Name='Owner' FontSize='16' FontWeight='SemiBold' Foreground='#203E35'/>
    <TextBlock Margin='0,4,0,0' Foreground='#53695B' FontSize='13' Text='Распространяется по лицензии MIT.'/>
    <TextBlock Margin='0,8,0,0'><Hyperlink x:Name='HomeLink' Foreground='#286341'><Run x:Name='HomeText'/></Hyperlink></TextBlock>
   </StackPanel>
  </Border>
  <DockPanel Margin='0,22,0,0'>
   <Button x:Name='Close' DockPanel.Dock='Right' Content='Закрыть' IsDefault='True' IsCancel='True' Background='#D9E8CB' Foreground='#244435' FontWeight='SemiBold'/>
   <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
    <TextBlock><Hyperlink x:Name='OwnLicense' Foreground='#53695B'>Лицензия Folio</Hyperlink></TextBlock>
    <TextBlock Text='  ·  ' Foreground='#9AA79D'/>
    <TextBlock><Hyperlink x:Name='Components' Foreground='#53695B'>Лицензии компонентов</Hyperlink></TextBlock>
   </StackPanel>
  </DockPanel>
  <TextBox x:Name='Text' Visibility='Collapsed' Margin='0,16,0,0' Height='260' IsReadOnly='True' TextWrapping='Wrap'
   VerticalScrollBarVisibility='Auto' FontFamily='Consolas' FontSize='12' Padding='10' Background='#FFFFFF' BorderBrush='#DDE3D8'/>
 </StackPanel>
</Window>";

        internal static void Show(Window owner) {
            var window = (Window)XamlReader.Parse(Layout);
            window.Owner = owner; window.Icon = owner.Icon;
            Func<string,object> get = window.FindName;
            ((TextBlock)get("Version")).Text = "Версия " + Install.VersionText +
                (Install.IsInstalledCopy(typeof(About).Assembly.Location) ? " · установлена" : " · переносимая");
            ((TextBlock)get("Owner")).Text = Copyright;
            ((Run)get("HomeText")).Text = Home.Replace("https://", "");
            ((Hyperlink)get("HomeLink")).Click += delegate {
                try { Process.Start(new ProcessStartInfo(Home) { UseShellExecute = true }); } catch (Exception e) { if (e is OutOfMemoryException) throw; }
            };
            var text = (TextBox)get("Text");
            Action<string> show = delegate(string content) {
                bool same = text.Visibility == Visibility.Visible && text.Text == content;
                text.Text = content; text.Visibility = same ? Visibility.Collapsed : Visibility.Visible; text.ScrollToHome();
            };
            ((Hyperlink)get("OwnLicense")).Click += delegate { show(Program.Text("Folio-LICENSE.txt")); };
            ((Hyperlink)get("Components")).Click += delegate {
                show("Markdig 1.6.0\r\n" + Program.Text("Markdig-LICENSE.txt") + "\r\n\r\n" + Program.Text("System-LICENSE.txt"));
            };
            ((Button)get("Close")).Click += delegate { window.Close(); };
            window.ShowDialog();
        }
    }
}
