using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Folio {
    // One Folio window per user session. A second launch (a double-clicked .md, the Start menu)
    // hands its file to the running window through a named pipe and exits.
    internal sealed class Instance : IDisposable {
        readonly Mutex mutex;
        readonly string pipe;
        NamedPipeServerStream server;
        Action<string[]> receive;
        volatile bool closed;

        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetNamedPipeServerProcessId(IntPtr pipe,out uint process);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint process);

        Instance(Mutex mutex,string pipe) { this.mutex=mutex; this.pipe=pipe; }

        static string Name {
            get {
                // Tests run their own isolated copies next to the user's Folio.
                var suffix=Environment.GetEnvironmentVariable("FOLIO_INSTANCE");
                return "Folio-"+WindowsIdentity.GetCurrent().User.Value+(String.IsNullOrEmpty(suffix) ? "" : "-"+suffix);
            }
        }
        internal static bool Running() {
            Mutex existing;
            if (!Mutex.TryOpenExisting(@"Local\"+Name,out existing)) return false;
            existing.Dispose(); return true;
        }
        // Null means a running window took the arguments and this process should exit.
        internal static Instance Start(string[] args) {
            string name=Name; bool created;
            var mutex=new Mutex(false,@"Local\"+name,out created);
            if (created) return new Instance(mutex,name);
            mutex.Dispose();
            if (Send(name,args)) return null;
            // The other window does not answer: open a separate one rather than nothing.
            return new Instance(null,name);
        }
        static string Full(string path) {
            try { return Path.GetFullPath(path); } catch (Exception e) { if (e is OutOfMemoryException) throw; return path; }
        }
        static bool Send(string name,string[] args) {
            try {
                using (var client=new NamedPipeClientStream(".",name,PipeDirection.Out)) {
                    client.Connect(3000);
                    uint process;
                    if (GetNamedPipeServerProcessId(client.SafePipeHandle.DangerousGetHandle(),out process)) AllowSetForegroundWindow(process);
                    var bytes=Encoding.UTF8.GetBytes(String.Join("\n",args.Select(Full)));
                    client.Write(bytes,0,bytes.Length); client.Flush(); client.WaitForPipeDrain();
                }
                return true;
            } catch (Exception e) { if (e is OutOfMemoryException) throw; return false; }
        }
        // The handler runs on a worker thread; the caller moves it to the window.
        internal void Listen(Action<string[]> handler) {
            if (mutex==null) return;
            receive=handler; Accept();
        }
        void Accept() {
            if (closed) return;
            try {
                var security=new PipeSecurity();
                security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
                security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
                var next=new NamedPipeServerStream(pipe,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,security);
                server=next;
                next.BeginWaitForConnection(Connected,next);
            } catch (Exception e) { if (e is OutOfMemoryException) throw; }
        }
        void Connected(IAsyncResult result) {
            var stream=(NamedPipeServerStream)result.AsyncState;
            try {
                stream.EndWaitForConnection(result);
                string text;
                using (var reader=new StreamReader(stream,Encoding.UTF8)) text=reader.ReadToEnd();
                var paths=text.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
                if (!closed && receive!=null) receive(paths);
            } catch (Exception e) {
                if (e is OutOfMemoryException) throw;
                stream.Dispose();
            }
            Accept();
        }
        public void Dispose() {
            closed=true;
            var current=server; if (current!=null) current.Dispose();
            if (mutex!=null) mutex.Dispose();
        }
    }
}
