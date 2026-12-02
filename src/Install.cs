using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace Folio {
    // Per-user installation shared by Folio-Setup.exe and the installed Folio.exe:
    // %LOCALAPPDATA%\Programs\Folio, HKEY_CURRENT_USER only, no administrator rights.
    // Tests redirect both the folder (FOLIO_INSTALL_ROOT) and the registry (FOLIO_REGISTRY_ROOT).
    internal static class Install {
        internal const string ProgId="Folio.Markdown";
        internal const string Publisher="Talulah (Raiscom)";
        internal const string Home="https://github.com/Raiscom/Folio";
        internal static readonly string[] Extensions={".md",".markdown",".mdown",".mkd",".mkdn"};
        const string UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Folio";
        const string Capabilities=@"Software\Folio\Capabilities";
        const string Previous=@"Software\Folio\Previous";

        static string SandboxFolder { get { return Environment.GetEnvironmentVariable("FOLIO_INSTALL_ROOT"); } }
        static string SandboxRegistry { get { return Environment.GetEnvironmentVariable("FOLIO_REGISTRY_ROOT"); } }
        internal static bool Sandboxed {
            get {
                bool folder=!String.IsNullOrEmpty(SandboxFolder), registry=!String.IsNullOrEmpty(SandboxRegistry);
                if (folder!=registry) throw new InvalidOperationException("FOLIO_INSTALL_ROOT и FOLIO_REGISTRY_ROOT задаются только вместе.");
                return folder;
            }
        }
        internal static string Folder {
            get {
                return Sandboxed ? Path.Combine(SandboxFolder,"Programs","Folio")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Folio");
            }
        }
        internal static string Exe { get { return Path.Combine(Folder,"Folio.exe"); } }
        static string StartShortcut {
            get { return Path.Combine(Sandboxed ? Path.Combine(SandboxFolder,"Start Menu") : Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Folio.lnk"); }
        }
        static string DesktopShortcut {
            get { return Path.Combine(Sandboxed ? Path.Combine(SandboxFolder,"Desktop") : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Folio.lnk"); }
        }
        internal static string VersionText {
            get { var v=typeof(Install).Assembly.GetName().Version; return v.Build>0 ? v.ToString(3) : v.ToString(2); }
        }

        static string KeyPath(string path) { return Sandboxed ? SandboxRegistry.TrimEnd('\\')+"\\"+path : path; }
        static RegistryKey Create(string path) { return Registry.CurrentUser.CreateSubKey(KeyPath(path)); }
        static RegistryKey Open(string path,bool write=false) { return Registry.CurrentUser.OpenSubKey(KeyPath(path),write); }
        static void Delete(string path) { Registry.CurrentUser.DeleteSubKeyTree(KeyPath(path),false); }

        internal static bool IsInstalledCopy(string exe) {
            try { return String.Equals(Path.GetFullPath(exe),Path.GetFullPath(Exe),StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) { if (e is OutOfMemoryException) throw; return false; }
        }
        internal static string InstalledVersion() {
            using (var key=Open(UninstallKey)) return key==null ? null : key.GetValue("DisplayVersion") as string;
        }
        // A Folio window started from the installed folder keeps Folio.exe locked.
        internal static bool InstalledRunning() {
            foreach (var process in Process.GetProcessesByName("Folio")) {
                try { if (String.Equals(process.MainModule.FileName,Exe,StringComparison.OrdinalIgnoreCase)) return true; }
                catch (Exception e) { if (e is OutOfMemoryException) throw; }
                finally { process.Dispose(); }
            }
            return false;
        }

        internal static void Put(byte[] exe) {
            Directory.CreateDirectory(Folder);
            string fresh=Exe+".new";
            File.WriteAllBytes(fresh,exe);
            try {
                if (File.Exists(Exe)) File.Delete(Exe);
                File.Move(fresh,Exe);
            } catch { File.Delete(fresh); throw; }
        }
        internal static void Register(bool desktop,bool associate) {
            string exe=Exe, quoted="\""+exe+"\"";
            using (var key=Create(UninstallKey)) {
                key.SetValue("DisplayName","Folio");
                key.SetValue("DisplayVersion",VersionText);
                key.SetValue("Publisher",Publisher);
                key.SetValue("DisplayIcon",exe+",0");
                key.SetValue("InstallLocation",Folder);
                key.SetValue("InstallDate",DateTime.Now.ToString("yyyyMMdd"));
                key.SetValue("UninstallString",quoted+" --uninstall");
                key.SetValue("QuietUninstallString",quoted+" --uninstall /S");
                key.SetValue("URLInfoAbout",Home);
                key.SetValue("NoModify",1,RegistryValueKind.DWord);
                key.SetValue("NoRepair",1,RegistryValueKind.DWord);
                key.SetValue("EstimatedSize",(int)(new FileInfo(exe).Length/1024),RegistryValueKind.DWord);
            }
            Shortcut(StartShortcut,exe);
            if (desktop) Shortcut(DesktopShortcut,exe); else RemoveShortcut(DesktopShortcut);
            if (associate) Associate(); else Dissociate();
            Notify();
        }
        // After a self-update the entry in "Installed apps" must show the new version.
        internal static void Refresh() {
            using (var key=Open(UninstallKey,true)) {
                if (key==null || VersionText.Equals(key.GetValue("DisplayVersion") as string)) return;
                key.SetValue("DisplayVersion",VersionText);
                key.SetValue("EstimatedSize",(int)(new FileInfo(Exe).Length/1024),RegistryValueKind.DWord);
            }
        }
        internal static bool Associated() {
            using (var key=Open(@"Software\Classes\"+ProgId)) return key!=null;
        }
        static void Associate() {
            string exe=Exe, open="\""+exe+"\" \"%1\"";
            using (var key=Create(@"Software\Classes\"+ProgId)) {
                key.SetValue("","Документ Markdown");
                key.SetValue("FriendlyTypeName","Документ Markdown");
                using (var icon=key.CreateSubKey("DefaultIcon")) icon.SetValue("",exe+",0");
                using (var command=key.CreateSubKey(@"shell\open\command")) command.SetValue("",open);
            }
            using (var key=Create(@"Software\Classes\Applications\Folio.exe")) {
                key.SetValue("FriendlyAppName","Folio");
                using (var command=key.CreateSubKey(@"shell\open\command")) command.SetValue("",open);
                using (var types=key.CreateSubKey("SupportedTypes")) foreach (var ext in Extensions) types.SetValue(ext,"");
            }
            using (var key=Create(Capabilities)) {
                key.SetValue("ApplicationName","Folio");
                key.SetValue("ApplicationDescription","Чтение, правка и печать Markdown");
                key.SetValue("ApplicationIcon",exe+",0");
                using (var files=key.CreateSubKey("FileAssociations")) foreach (var ext in Extensions) files.SetValue(ext,ProgId);
            }
            using (var key=Create(@"Software\RegisteredApplications")) key.SetValue("Folio",KeyPath(Capabilities));
            foreach (var ext in Extensions) {
                using (var key=Create(@"Software\Classes\"+ext)) {
                    using (var list=key.CreateSubKey("OpenWithProgids")) list.SetValue(ProgId,new byte[0],RegistryValueKind.None);
                    // Without the user's own choice in Windows, this value decides who opens the file.
                    var current=key.GetValue("") as string;
                    if (current==ProgId) continue;
                    if (!String.IsNullOrEmpty(current)) using (var saved=Create(Previous)) saved.SetValue(ext,current);
                    key.SetValue("",ProgId);
                }
            }
        }
        static void Dissociate() {
            foreach (var ext in Extensions) {
                using (var key=Open(@"Software\Classes\"+ext,true)) {
                    if (key==null) continue;
                    using (var list=key.OpenSubKey("OpenWithProgids",true)) if (list!=null) list.DeleteValue(ProgId,false);
                    if (!ProgId.Equals(key.GetValue("") as string)) continue;
                    string before=null;
                    using (var saved=Open(Previous)) if (saved!=null) before=saved.GetValue(ext) as string;
                    if (String.IsNullOrEmpty(before)) key.DeleteValue("",false); else key.SetValue("",before);
                }
            }
            Delete(@"Software\Classes\"+ProgId);
            Delete(@"Software\Classes\Applications\Folio.exe");
            Delete(Capabilities); Delete(Previous);
            using (var key=Open(@"Software\RegisteredApplications",true)) if (key!=null) key.DeleteValue("Folio",false);
        }
        internal static void Remove() {
            Dissociate();
            RemoveShortcut(StartShortcut); RemoveShortcut(DesktopShortcut);
            Delete(UninstallKey); Delete(@"Software\Folio");
            Notify();
        }
        // A running program can be moved but not deleted. Folio moves itself into the temporary
        // folder, which Windows clears, and removes the then empty program folder. No helper
        // process deletes it later: antivirus software rightly treats that as malware behaviour.
        internal static void RemoveFiles(string running) {
            string folder=Folder;
            foreach (var name in new[]{"Folio.old","Folio.new","Folio.exe.new"}) {
                try { File.Delete(Path.Combine(folder,name)); } catch (Exception e) { if (e is OutOfMemoryException) throw; }
            }
            try { File.Move(running,Path.Combine(Path.GetTempPath(),"Folio-removed-"+Guid.NewGuid().ToString("N")+".exe")); }
            catch (Exception e) { if (e is OutOfMemoryException) throw; }
            try { Directory.Delete(folder,false); } catch (Exception e) { if (e is OutOfMemoryException) throw; }
        }

        [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)]
        static extern int AssocQueryString(int flags,int what,string assoc,string extra,StringBuilder output,ref int size);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId,int flags,IntPtr item1,IntPtr item2);
        // The program Windows really uses for .md, the user's own choice included.
        internal static bool IsDefault() {
            if (Sandboxed) return Associated();
            var output=new StringBuilder(1024); int size=output.Capacity;
            if (AssocQueryString(0,2,".md","open",output,ref size)!=0) return false;
            return String.Equals(output.ToString(),Exe,StringComparison.OrdinalIgnoreCase);
        }
        // Windows lets only the user make an app the default; this opens the page where they do it.
        internal static void OpenDefaultApps() {
            if (Sandboxed) return;
            try { Process.Start("ms-settings:defaultapps?registeredAppUser=Folio"); }
            catch (Exception e) { if (e is OutOfMemoryException) throw; Process.Start("ms-settings:defaultapps"); }
        }
        static void Notify() { if (!Sandboxed) SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero); }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,int max,IntPtr data,int flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name,int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir,int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args,int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int max,out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,int reserved);
            void Resolve(IntPtr window,int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
        static void Shortcut(string path,string target) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var link=(IShellLinkW)new ShellLink();
            try {
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetIconLocation(target,0);
                link.SetDescription("Чтение, правка и печать Markdown");
                ((IPersistFile)link).Save(path,true);
            } finally { Marshal.FinalReleaseComObject(link); }
        }
        internal static string ShortcutTarget(string path) {
            if (!File.Exists(path)) return null;
            var link=(IShellLinkW)new ShellLink();
            try {
                ((IPersistFile)link).Load(path,0);
                var target=new StringBuilder(1024); link.GetPath(target,target.Capacity,IntPtr.Zero,0x4);
                return target.ToString();
            } finally { Marshal.FinalReleaseComObject(link); }
        }
        // Only our own shortcut: a "Folio.lnk" the user made to another copy stays.
        static void RemoveShortcut(string path) {
            try {
                var target=ShortcutTarget(path);
                if (target!=null && String.Equals(target,Exe,StringComparison.OrdinalIgnoreCase)) File.Delete(path);
            } catch (Exception e) { if (e is OutOfMemoryException) throw; }
        }
    }
}
