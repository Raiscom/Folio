using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Markup;

[assembly: AssemblyTitle("Folio")]
[assembly: AssemblyProduct("Folio — Markdown")]
[assembly: AssemblyDescription("Переносимая программа для чтения и редактирования Markdown")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyCopyright("© 2026 Talulah (Raiscom)")]
[assembly: AssemblyCompany("Raiscom")]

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
            new Workspace(window, args);
            app.Run(window);
        }
    }
}
