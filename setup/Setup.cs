using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("Установка Folio")]
[assembly: AssemblyProduct("Folio — Markdown")]
[assembly: AssemblyDescription("Установщик Folio")]

namespace Folio {
    // Folio-Setup.exe: installs the Folio.exe embedded in it for the current user.
    // /S installs without questions (/desktop adds a desktop shortcut, /noassoc skips .md).
    internal static class Setup {
        const string Layout = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
 Title='Установка Folio' Width='540' SizeToContent='Height' ResizeMode='NoResize' WindowStartupLocation='CenterScreen'
 Background='#FAF9F5' FontFamily='Segoe UI' FontSize='14' Foreground='#253732' UseLayoutRounding='True' TextOptions.TextFormattingMode='Display'>
 <StackPanel Margin='34,30,34,26'>
  <StackPanel Orientation='Horizontal'>
   <Border Background='#DCE9CC' Width='52' Height='52' CornerRadius='13'>
    <Viewbox Margin='11'><Path Fill='#264A3E' Data='M1,3 C5,2 9,3 12,6 L12,22 C9,19 5,18 1,19 Z M14,6 C17,3 21,2 25,3 L25,19 C21,18 17,19 14,22 Z'/></Viewbox>
   </Border>
   <StackPanel Margin='16,0,0,0' VerticalAlignment='Center'>
    <TextBlock Text='Установка Folio' FontFamily='Georgia' FontSize='28' Foreground='#203E35'/>
    <TextBlock x:Name='Version' Foreground='#6E7B73' FontSize='13'/>
   </StackPanel>
  </StackPanel>
  <StackPanel x:Name='Choices' Margin='0,22,0,0'>
   <TextBlock TextWrapping='Wrap' Foreground='#344941' Text='Folio установится для вашей учётной записи, права администратора не нужны. Новые версии программа будет предлагать сама.'/>
   <TextBlock x:Name='Target' Margin='0,8,0,0' TextWrapping='Wrap' Foreground='#6E7B73' FontSize='12'/>
   <Border Margin='0,18,0,0' Background='#EDF1E7' CornerRadius='8' Padding='16,13'>
    <StackPanel>
     <CheckBox x:Name='Associate' IsChecked='True' Foreground='#203E35'>
      <TextBlock TextWrapping='Wrap'>Открывать файлы Markdown (.md) через Folio</TextBlock></CheckBox>
     <CheckBox x:Name='Desktop' Margin='0,10,0,0' Foreground='#203E35'>Ярлык на рабочем столе</CheckBox>
    </StackPanel>
   </Border>
  </StackPanel>
  <TextBlock x:Name='Message' Margin='0,18,0,0' TextWrapping='Wrap' Visibility='Collapsed' Foreground='#344941'/>
  <StackPanel Margin='0,24,0,0' Orientation='Horizontal' HorizontalAlignment='Right'>
   <Button x:Name='Defaults' Content='Выбрать Folio для .md' Padding='14,6' Margin='0,0,8,0' Visibility='Collapsed'/>
   <Button x:Name='Primary' Padding='18,6' IsDefault='True' Background='#D9E8CB' Foreground='#244435' FontWeight='SemiBold'/>
   <Button x:Name='Cancel' Content='Отмена' Padding='14,6' Margin='8,0,0,0' IsCancel='True'/>
  </StackPanel>
 </StackPanel>
</Window>";

        [STAThread]
        static int Main(string[] args) {
            bool silent = args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase));
            bool desktop = args.Any(a => a.Equals("/desktop", StringComparison.OrdinalIgnoreCase));
            bool associate = !args.Any(a => a.Equals("/noassoc", StringComparison.OrdinalIgnoreCase));
            try {
                if (silent) { Run(desktop, associate); return 0; }
                return Show();
            } catch (Exception e) {
                if (!silent) MessageBox.Show(e.GetBaseException().Message, "Установка Folio", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
        static byte[] Payload() {
            using (var stream = typeof(Setup).Assembly.GetManifestResourceStream("Folio.exe"))
            using (var bytes = new MemoryStream()) { stream.CopyTo(bytes); return bytes.ToArray(); }
        }
        static void Run(bool desktop, bool associate) {
            if (Install.InstalledRunning()) throw new IOException("Folio сейчас открыт. Закройте его и повторите установку.");
            Install.Put(Payload());
            Install.Register(desktop, associate);
        }
        static int Show() {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var window = (Window)XamlReader.Parse(Layout);
            using (var icon = typeof(Setup).Assembly.GetManifestResourceStream("folio.ico"))
                window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Func<string, object> get = window.FindName;
            var primary = (Button)get("Primary");
            var message = (TextBlock)get("Message");
            var associate = (CheckBox)get("Associate");
            var desktop = (CheckBox)get("Desktop");
            string installed = Install.InstalledVersion(), version = Install.VersionText;
            ((TextBlock)get("Version")).Text = "Версия " + version + (installed == null ? "" : installed == version ? " · уже установлена" : " · установлена " + installed);
            ((TextBlock)get("Target")).Text = "Папка: " + Install.Folder;
            if (installed != null) associate.IsChecked = Install.Associated();
            primary.Content = installed == null ? "Установить" : installed == version ? "Переустановить" : "Обновить";
            bool done = false;
            Action<string> say = delegate(string text) { message.Text = text; message.Visibility = Visibility.Visible; };
            ((Button)get("Defaults")).Click += delegate { Install.OpenDefaultApps(); };
            ((Button)get("Cancel")).Click += delegate { window.Close(); };
            primary.Click += delegate {
                if (done) {
                    Process.Start(new ProcessStartInfo(Install.Exe) { UseShellExecute = false }).Dispose();
                    window.Close(); return;
                }
                try {
                    Run(desktop.IsChecked == true, associate.IsChecked == true);
                } catch (Exception e) {
                    if (e is OutOfMemoryException) throw;
                    say(e is IOException || e is UnauthorizedAccessException ? e.Message : "Не удалось установить Folio: " + e.GetBaseException().Message);
                    return;
                }
                done = true;
                ((StackPanel)get("Choices")).Visibility = Visibility.Collapsed;
                primary.Content = "Запустить Folio";
                ((Button)get("Cancel")).Content = "Закрыть";
                string text = "Folio " + version + " установлен. Он есть в меню «Пуск»" + (desktop.IsChecked == true ? " и на рабочем столе." : ".");
                if (associate.IsChecked == true && !Install.IsDefault()) {
                    // Windows keeps this choice for the user alone: open the page where it is one click.
                    text += "\n\nОстался один шаг: Windows разрешает выбрать программу для .md только вам. " +
                        "В открывшихся параметрах «Приложения по умолчанию» нажмите «Установить по умолчанию» у Folio.";
                    ((Button)get("Defaults")).Visibility = Visibility.Visible;
                    Install.OpenDefaultApps();
                }
                say(text);
            };
            app.Run(window);
            return done ? 0 : 1;
        }
    }
}
