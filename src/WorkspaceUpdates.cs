using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Folio {
    // A second launch handing over its file, and the update bar above the page.
    internal sealed partial class Workspace {
        readonly Instance instance;
        bool leaving, updating;
        Release offer;
        string downloaded;

        static string ExePath { get { return typeof(Program).Assembly.Location; } }
        static bool Installed { get { return Install.IsInstalledCopy(ExePath); } }
        bool AutoUpdates { get { return settings.Get("updates","on")!="off"; } }
        void ToggleUpdateCheck() { settings.Set("updates",AutoUpdates ? "off" : "on"); }

        void Receive(string[] paths) {
            if (window.WindowState==WindowState.Minimized) window.WindowState=WindowState.Normal;
            window.Activate();
            if (paths.Length>0) Guard(delegate { OpenArgument(paths[0]); });
        }

        void StartUpdates() {
            Get<Button>("UpdateAction").Click+=delegate { Guard(UpdateAction); };
            Get<Button>("UpdateNotes").Click+=delegate { Guard(delegate { Browse(offer!=null ? offer.Page : Updates.Releases); }); };
            Get<Button>("UpdateClose").Click+=delegate { if (!updating) Get<Border>("UpdateBar").Visibility=Visibility.Collapsed; };
            if (!AutoUpdates) return;
            // Up to date: ask GitHub again tomorrow. A found update is offered at every start.
            DateTime last;
            if (DateTime.TryParse(settings.Get("updates.checked",""),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out last)
                && DateTime.UtcNow-last<TimeSpan.FromHours(20)) return;
            var delay=new DispatcherTimer { Interval=TimeSpan.FromSeconds(2) };
            delay.Tick+=delegate { delay.Stop(); CheckUpdates(false); };
            delay.Start();
        }
        async void CheckUpdates(bool manual) {
            Release release;
            try { release=await Task.Run(() => Updates.Check()); }
            catch (Exception e) {
                if (e is OutOfMemoryException) throw;
                if (manual) MessageBox.Show(window,"Не удалось проверить обновления: "+e.GetBaseException().Message,"Folio",MessageBoxButton.OK,MessageBoxImage.Warning);
                return;
            }
            if (release.Version<=Updates.Current) {
                settings.Set("updates.checked",DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture));
                if (manual) MessageBox.Show(window,"У вас последняя версия Folio — "+Updates.Text(Updates.Current)+".","Folio",MessageBoxButton.OK,MessageBoxImage.Information);
                return;
            }
            Offer(release);
        }
        void Offer(Release release) {
            if (updating) return;
            if (offer==null || offer.Version!=release.Version) downloaded=null;
            offer=release;
            bool install=Installed && release.Exe!=null;
            Bar("Вышла новая версия: Folio "+Updates.Text(release.Version)+"."+(install ? "" : " Скачайте её со страницы выпуска."),install ? "Обновить" : "Скачать");
        }
        void Bar(string text,string action) {
            Get<TextBlock>("UpdateText").Text=text;
            var button=Get<Button>("UpdateAction");
            button.Content=action; button.IsEnabled=true;
            button.Visibility=action==null ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("UpdateBar").Visibility=Visibility.Visible;
        }
        void UpdateAction() {
            if (offer==null || updating) return;
            if (!Installed || offer.Exe==null) { Browse(offer.Page); return; }
            if (downloaded!=null && File.Exists(downloaded)) Restart(); else Download();
        }
        async void Download() {
            updating=true; downloaded=null;
            Get<Button>("UpdateAction").IsEnabled=false;
            string name="Folio "+Updates.Text(offer.Version), target=Path.ChangeExtension(ExePath,".new");
            var text=Get<TextBlock>("UpdateText");
            try {
                text.Text="Загрузка "+name+"…";
                await Updates.Download(offer,target,delegate(int percent) { text.Text="Загрузка "+name+"… "+percent+" %"; });
                text.Text="Проверка подписи…";
                string problem=await Task.Run(() => Updates.Verify(target));
                updating=false;
                if (problem!=null) { Remove(target); Bar(problem+" Обновление не установлено.",null); return; }
                downloaded=target;
                Bar(name+" загружен. Перезапустите Folio, чтобы закончить обновление.","Перезапустить");
                Restart();
            } catch (Exception e) {
                if (e is OutOfMemoryException) throw;
                updating=false; Remove(target);
                Bar("Не удалось загрузить обновление: "+e.GetBaseException().Message,"Повторить");
            }
        }
        // Asks to save as on closing, swaps Folio.exe and starts the new version with the same document.
        void Restart() {
            if (!CanLeave()) return;
            string exe=ExePath, reopen=doc!=null && doc.PathName!=null ? doc.PathName : folder;
            Updates.Replace(exe,downloaded); downloaded=null;
            // Free the single-window lock first, or the new Folio would hand its file back to this one.
            instance.Dispose();
            var start=new ProcessStartInfo(exe) { UseShellExecute=false };
            if (reopen!=null) start.Arguments="\""+(reopen.EndsWith("\\") ? reopen+"\\" : reopen)+"\"";
            Process.Start(start).Dispose();
            leaving=true; window.Close();
        }
        static void Remove(string path) {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception e) { if (e is OutOfMemoryException) throw; }
        }
        void Browse(string url) {
            var browser=Process.Start(new ProcessStartInfo(url) { UseShellExecute=true });
            if (browser!=null) browser.Dispose();
        }
    }
}
