using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Folio {
    // The Explorer-style folder dialog (IFileOpenDialog with FOS_PICKFOLDERS).
    // .NET Framework's FolderBrowserDialog shows the old tree-only dialog instead.
    internal static class FolderPicker {
        const uint PickFolders = 0x20, ForceFileSystem = 0x40, PathMustExist = 0x800;
        const uint FileSystemPath = 0x80058000;
        const int Cancelled = unchecked((int)0x800704C7);

        internal static string Show(Window owner, string title, string initialFolder) {
            var dialog = (IFileDialog)new FileOpenDialog();
            try {
                uint options; dialog.GetOptions(out options);
                dialog.SetOptions(options | PickFolders | ForceFileSystem | PathMustExist);
                dialog.SetTitle(title);
                dialog.SetOkButtonLabel("Выбрать папку");
                if (!String.IsNullOrEmpty(initialFolder) && System.IO.Directory.Exists(initialFolder)) {
                    IShellItem start;
                    var shellItem = typeof(IShellItem).GUID;
                    if (SHCreateItemFromParsingName(initialFolder, IntPtr.Zero, ref shellItem, out start) == 0) {
                        dialog.SetFolder(start); Marshal.ReleaseComObject(start);
                    }
                }
                int result = dialog.Show(owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle);
                if (result == Cancelled) return null;
                Marshal.ThrowExceptionForHR(result);
                IShellItem item; dialog.GetResult(out item);
                try {
                    IntPtr name; item.GetDisplayName(FileSystemPath, out name);
                    try { return Marshal.PtrToStringUni(name); } finally { Marshal.FreeCoTaskMem(name); }
                } finally { Marshal.ReleaseComObject(item); }
            } finally { Marshal.ReleaseComObject(dialog); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialog { }

        // Methods are declared in vtable order: IModalWindow.Show, then IFileDialog.
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr filters);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
            void AddPlace(IShellItem item, int place);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
            void Close(int result);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem {
            void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint form, out IntPtr name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem other, uint hint, out int order);
        }
    }
}
