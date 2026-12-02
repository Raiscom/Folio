using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Folio {
    // A few view preferences in %APPDATA%\Folio\settings.ini, one "key=value" per line.
    // Folio.exe stays portable: a missing or unwritable file just means defaults.
    internal sealed class Settings {
        readonly string path;
        readonly Dictionary<string,string> values = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);

        internal Settings(string path) {
            this.path = path;
            try {
                if (path != null && File.Exists(path))
                    foreach (var line in File.ReadAllLines(path, Encoding.UTF8)) {
                        int eq = line.IndexOf('=');
                        if (eq > 0) values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
            } catch (Exception e) { if (e is OutOfMemoryException) throw; }
        }
        internal static string DefaultPath() {
            // Tests point this elsewhere so they never change the user's preferences.
            var custom = Environment.GetEnvironmentVariable("FOLIO_SETTINGS");
            if (!String.IsNullOrEmpty(custom)) return custom;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return String.IsNullOrEmpty(appData) ? null : Path.Combine(appData, "Folio", "settings.ini");
        }
        internal string Get(string key, string fallback) {
            string value; return values.TryGetValue(key, out value) ? value : fallback;
        }
        internal void Set(string key, string value) {
            values[key] = value;
            if (path == null) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path, values.Select(v => v.Key + "=" + v.Value), new UTF8Encoding(false));
            } catch (Exception e) { if (e is OutOfMemoryException) throw; }
        }
    }
}
