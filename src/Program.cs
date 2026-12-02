using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Markup;

[assembly: AssemblyTitle("Folio")]
[assembly: AssemblyProduct("Folio — Markdown")]
[assembly: AssemblyDescription("Переносимая программа для чтения и редактирования Markdown")]

namespace Folio {
    internal static class Program {
        internal static Stream Asset(string name) {
            var stream = typeof(Program).Assembly.GetManifestResourceStream(name);
            if (stream == null) throw new FileNotFoundException(name);
            return stream;
        }
        internal static string Text(string name) {
            using (var reader = new StreamReader(Asset(name))) return reader.ReadToEnd();
        }
        [STAThread]
        public static void Main(string[] args) {
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
                string name = new AssemblyName(e.Name).Name;
                using (var data = typeof(Program).Assembly.GetManifestResourceStream(name + ".dll")) {
                    if (data == null) return null;
                    using (var bytes = new MemoryStream()) {
                        data.CopyTo(bytes);
                        return Assembly.Load(bytes.ToArray());
                    }
                }
            };
            try { Launch(args); }
            catch (Exception e) { MessageBox.Show(e.GetBaseException().Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Launch(string[] args) {
            if (args.Length > 0 && args[0] == "--uninstall") { Uninstall(Array.IndexOf(args, "/S") > 0); return; }
            var instance = Instance.Start(args);
            if (instance == null) return;
            string exe = typeof(Program).Assembly.Location;
            if (Install.IsInstalledCopy(exe)) {
                Updates.Cleanup(exe);
                try { Install.Refresh(); } catch (Exception e) { if (e is OutOfMemoryException) throw; }
            }
            var app = new Application();
            // Keep the window alive after an unexpected error so unsaved text can still be saved.
            app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) {
                if (e.Exception is OutOfMemoryException) return;
                e.Handled = true;
                MessageBox.Show(app.MainWindow, "Непредвиденная ошибка: " + e.Exception.GetBaseException().Message +
                    "\n\nПрограмма продолжит работу. Сохраните документ, чтобы не потерять изменения.", "Folio", MessageBoxButton.OK, MessageBoxImage.Warning);
            };
            using (var theme = Asset("Theme.xaml")) app.Resources = (ResourceDictionary)XamlReader.Load(theme);
            Window window;
            using (var xaml = Asset("Shell.xaml")) window = (Window)XamlReader.Load(xaml);
            new Workspace(window, args, instance);
            try { app.Run(window); } finally { instance.Dispose(); }
        }
        // "Installed apps → Uninstall" runs the installed Folio.exe with --uninstall (/S: no questions).
        static void Uninstall(bool silent) {
            const string title = "Удаление Folio";
            if (!Install.IsInstalledCopy(typeof(Program).Assembly.Location)) {
                if (!silent) MessageBox.Show("Эта копия Folio не установлена: её можно просто удалить вместе с файлом.", title);
                return;
            }
            if (Instance.Running()) {
                if (!silent) MessageBox.Show("Закройте все окна Folio и повторите удаление.", title, MessageBoxButton.OK, MessageBoxImage.Information);
                Environment.ExitCode = 1; return;
            }
            if (!silent && MessageBox.Show("Удалить Folio с этого компьютера?\n\nДокументы и настройки останутся на месте.", title,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { Environment.ExitCode = 1; return; }
            Install.Remove();
            Install.RemoveFiles(typeof(Program).Assembly.Location);
            if (!silent) MessageBox.Show("Folio удалён.", title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
