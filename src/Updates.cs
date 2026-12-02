using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Folio {
    internal sealed class Release {
        internal Version Version;
        internal string Page, Exe;
    }

    // New versions come from the latest GitHub release. Only the installed copy replaces itself;
    // the portable one just says a new version is out.
    internal static class Updates {
        // Folio's own self-signed code-signing certificate. Windows does not trust it, so a valid
        // signature alone proves nothing: an update is accepted only when signed with this one.
        internal const string Thumbprint="8316B91E6074431B3D7E304C499BE87B50394D33";
        const string Latest="https://api.github.com/repos/Raiscom/Folio/releases/latest";
        internal const string Releases=Install.Home+"/releases/latest";

        static Version Normalize(Version v) { return new Version(v.Major,v.Minor,Math.Max(v.Build,0)); }
        internal static Version Current {
            get {
                // Tests pretend to be an older version.
                Version custom;
                if (Version.TryParse(Environment.GetEnvironmentVariable("FOLIO_VERSION") ?? "",out custom)) return Normalize(custom);
                return Normalize(typeof(Updates).Assembly.GetName().Version);
            }
        }
        internal static string Text(Version v) { return v.Build>0 ? v.ToString(3) : v.ToString(2); }
        static string Source {
            get { var custom=Environment.GetEnvironmentVariable("FOLIO_UPDATE_URL"); return String.IsNullOrEmpty(custom) ? Latest : custom; }
        }

        static WebClient Client() {
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var web=new WebClient { Encoding=System.Text.Encoding.UTF8 };
            web.Headers[HttpRequestHeader.UserAgent]="Folio/"+Text(Current);
            web.Headers[HttpRequestHeader.Accept]="application/vnd.github+json";
            return web;
        }
        static bool IsFile(string url) { return url.StartsWith("file:",StringComparison.OrdinalIgnoreCase); }

        internal static Release Check() {
            string url=Source, json;
            if (IsFile(url)) json=File.ReadAllText(new Uri(url).LocalPath);
            else using (var web=Client()) json=web.DownloadString(url);
            var data=new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string,object>;
            object value;
            string tag=data!=null && data.TryGetValue("tag_name",out value) ? value as string : null;
            Version version;
            if (tag==null || !Version.TryParse(tag.TrimStart('v','V'),out version)) throw new InvalidDataException("GitHub вернул непонятный номер версии.");
            var release=new Release { Version=Normalize(version),Page=Releases };
            if (data.TryGetValue("html_url",out value) && Trusted(value as string)) release.Page=(string)value;
            object[] assets=data.TryGetValue("assets",out value) ? value as object[] : null;
            if (assets!=null) foreach (var item in assets) {
                var asset=item as Dictionary<string,object>;
                if (asset==null || !asset.TryGetValue("name",out value) || !"Folio.exe".Equals(value as string,StringComparison.OrdinalIgnoreCase)) continue;
                if (asset.TryGetValue("browser_download_url",out value) && Trusted(value as string)) release.Exe=(string)value;
            }
            return release;
        }
        static bool Trusted(string url) {
            if (url==null) return false;
            if (url.StartsWith(Install.Home+"/",StringComparison.OrdinalIgnoreCase)) return true;
            return Source!=Latest && IsFile(url);
        }

        internal static async Task Download(Release release,string target,Action<int> progress) {
            if (release.Exe==null) throw new InvalidDataException("В релизе нет файла Folio.exe.");
            if (File.Exists(target)) File.Delete(target);
            if (IsFile(release.Exe)) { File.Copy(new Uri(release.Exe).LocalPath,target); progress(100); return; }
            using (var web=Client()) {
                web.DownloadProgressChanged+=delegate(object s,DownloadProgressChangedEventArgs e) { progress(e.ProgressPercentage); };
                await web.DownloadFileTaskAsync(new Uri(release.Exe),target);
            }
        }
        // The downloaded file must be intact, signed by Folio's certificate and really newer.
        internal static string Verify(string path) {
            if (!Signed(path)) return "Файл обновления не подписан сертификатом Folio.";
            Version version;
            var info=FileVersionInfo.GetVersionInfo(path);
            if (!Version.TryParse(info.FileVersion ?? "",out version) || Normalize(version)<=Current) return "Файл обновления не новее установленной версии.";
            return null;
        }
        internal static bool Signed(string path) {
            int trust=Trust(path);
            if (trust!=0 && trust!=UntrustedRoot) return false;
            try {
                using (var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                    return String.Equals(cert.Thumbprint,Thumbprint,StringComparison.OrdinalIgnoreCase);
            } catch (System.Security.Cryptography.CryptographicException) { return false; }
        }
        // Puts the new file in place of the running one. Windows allows renaming a running
        // program, not overwriting it; the old copy is removed on the next start.
        internal static void Replace(string exe,string fresh) {
            string old=Path.ChangeExtension(exe,".old");
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe,old);
            try { File.Move(fresh,exe); }
            catch { File.Move(old,exe); throw; }
        }
        internal static void Cleanup(string exe) {
            Delete(Path.ChangeExtension(exe,".new"));
            string old=Path.ChangeExtension(exe,".old");
            if (Delete(old)) return;
            // Right after an update the previous version may still be closing: try for a few seconds.
            Task.Run(async delegate { for (int i=0;i<20 && !Delete(old);i++) await Task.Delay(500); });
        }
        static bool Delete(string path) {
            try { if (File.Exists(path)) File.Delete(path); return true; }
            catch (Exception e) { if (e is OutOfMemoryException) throw; return false; }
        }

        const int UntrustedRoot=unchecked((int)0x800B0109);
        static readonly Guid VerifyV2=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct TrustFile { public int Size; public string Path; public IntPtr Handle; public IntPtr Subject; }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData {
            public int Size; public IntPtr Policy, Sip; public int Ui, Revocation, Choice; public IntPtr File;
            public int StateAction; public IntPtr State, Url; public int ProviderFlags, UiContext; public IntPtr Settings;
        }
        [DllImport("wintrust.dll",CharSet=CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
        static int Trust(string path) {
            var file=new TrustFile { Size=Marshal.SizeOf(typeof(TrustFile)),Path=path };
            IntPtr filePtr=Marshal.AllocHGlobal(file.Size);
            try {
                Marshal.StructureToPtr(file,filePtr,false);
                var data=new TrustData {
                    Size=Marshal.SizeOf(typeof(TrustData)),Ui=2 /*no UI*/,Revocation=0,Choice=1 /*file*/,File=filePtr,
                    StateAction=1 /*verify*/,ProviderFlags=0x10|0x1000 /*no revocation, no network*/
                };
                var action=VerifyV2;
                int result=WinVerifyTrust(new IntPtr(-1),ref action,ref data);
                data.StateAction=2; /*close*/ WinVerifyTrust(new IntPtr(-1),ref action,ref data);
                return result;
            } finally {
                Marshal.DestroyStructure(filePtr,typeof(TrustFile));
                Marshal.FreeHGlobal(filePtr);
            }
        }
    }
}
