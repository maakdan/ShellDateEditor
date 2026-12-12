using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ShellDateEditor {
    // Vtable order and native types match the Windows SDK interfaces.
    [ComVisible(true), StructLayout(LayoutKind.Sequential)]
    public struct NativePoint { public int X, Y; }

    [ComImport, ComVisible(true), Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IClassFactory {
        [PreserveSig] int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr instance);
        [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool locked);
    }
    [ComImport, ComVisible(true), Guid("7F9185B0-CB92-43C5-80A9-92277A4F7B54"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IExecuteCommand {
        [PreserveSig] int SetKeyState(uint keyState);
        [PreserveSig] int SetParameters([MarshalAs(UnmanagedType.LPWStr)] string parameters);
        [PreserveSig] int SetPosition(NativePoint point);
        [PreserveSig] int SetShowWindow(int show);
        [PreserveSig] int SetNoShowUI([MarshalAs(UnmanagedType.Bool)] bool noShowUI);
        [PreserveSig] int SetDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        [PreserveSig] int Execute();
    }
    [ComImport, ComVisible(true), Guid("1C9CD5BB-98E9-4491-A60F-31AACC72B83C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IObjectWithSelection {
        [PreserveSig] int SetSelection([MarshalAs(UnmanagedType.Interface)] IShellItemArray selection);
        [PreserveSig] int GetSelection(ref Guid iid, out IntPtr selection);
    }
    [ComImport, ComVisible(true), Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemArray {
        [PreserveSig] int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, out IntPtr result);
        [PreserveSig] int GetPropertyStore(int flags, ref Guid iid, out IntPtr result);
        [PreserveSig] int GetPropertyDescriptionList(IntPtr key, ref Guid iid, out IntPtr result);
        [PreserveSig] int GetAttributes(uint flags, uint mask, out uint attributes);
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemAt(uint index, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
        [PreserveSig] int EnumItems(out IntPtr enumerator);
    }
    [ComImport, ComVisible(true), Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem {
        [PreserveSig] int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, out IntPtr result);
        [PreserveSig] int GetParent([MarshalAs(UnmanagedType.Interface)] out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare([MarshalAs(UnmanagedType.Interface)] IShellItem other, uint hint, out int order);
    }

    internal static class ShellPaths {
        internal static string[] Read(IShellItemArray selection) {
            if (selection == null) throw new InvalidOperationException("No Explorer selection was supplied.");
            uint count;
            Marshal.ThrowExceptionForHR(selection.GetCount(out count));
            List<string> paths = new List<string>();
            // Do not silently drop virtual/non-file-system items from a mixed selection.
            for (uint i=0; i<count; ++i) {
                IShellItem item;
                Marshal.ThrowExceptionForHR(selection.GetItemAt(i, out item));
                IntPtr ptr = IntPtr.Zero;
                try {
                    int hr = item.GetDisplayName(0x80058000u, out ptr); // SIGDN_FILESYSPATH
                    if (hr < 0 || ptr == IntPtr.Zero) throw new InvalidOperationException("Item " + (i+1) + " is not a file-system object.");
                    string path = Marshal.PtrToStringUni(ptr);
                    if (String.IsNullOrEmpty(path)) throw new InvalidOperationException("Empty file-system path.");
                    paths.Add(path);
                } finally { if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr); }
            }
            if (paths.Count == 0) throw new InvalidOperationException("No file-system items were selected.");
            return paths.ToArray();
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class VerbHandler : IExecuteCommand, IObjectWithSelection {
        private readonly ServerContext server;
        private readonly StampKind kind;
        private IShellItemArray selected;
        private string[] paths;
        private bool noShow;
        internal VerbHandler(ServerContext server,StampKind kind) { this.server = server; this.kind=kind; }
        public int SetKeyState(uint value) { server.Touch(); return 0; }
        public int SetParameters(string value) { return 0; }
        public int SetPosition(NativePoint value) { return 0; }
        public int SetShowWindow(int value) { return 0; }
        public int SetNoShowUI(bool value) { noShow = value; return 0; }
        public int SetDirectory(string value) { return 0; }
        public int SetSelection(IShellItemArray value) {
            server.Touch();
            selected=null; paths=null;
            if (value==null) return unchecked((int)0x80070057);
            try {
                // Resolve on the server now, while the caller's selection is still available.
                paths=ShellPaths.Read(value); selected=value;
                ActivationTrace.Server("SetSelection "+kind+": "+paths.Length+" file-system items");
                return 0;
            } catch (Exception ex) {
                int hr=Marshal.GetHRForException(ex);
                ActivationTrace.Server("SetSelection failed: "+ActivationTrace.HResult(hr)); return hr;
            }
        }
        public int GetSelection(ref Guid iid, out IntPtr result) {
            result = IntPtr.Zero;
            server.Touch();
            if (selected == null) return unchecked((int)0x80004005);
            IntPtr unk = IntPtr.Zero;
            try {
                unk = Marshal.GetIUnknownForObject(selected);
                return Marshal.QueryInterface(unk, ref iid, out result);
            } catch (Exception ex) { return Marshal.GetHRForException(ex); }
            finally { if (unk != IntPtr.Zero) Marshal.Release(unk); }
        }
        public int Execute() {
            server.Attempt();
            if (paths == null) return unchecked((int)0x80070057);
            if (noShow) { ActivationTrace.Server("Execute "+kind+": no-UI cancellation"); return unchecked((int)0x80004004); }
            string[] snapshot = (string[])paths.Clone();
            try {
                // Capture selection and post work to the UI pump; Explorer's caller is not blocked by the editor.
                server.Enqueue(kind,snapshot);
                return 0;
            } catch (Exception ex) { return Marshal.GetHRForException(ex); }
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class VerbFactory : IClassFactory {
        private readonly ServerContext server;
        private readonly StampKind kind;
        internal VerbFactory(ServerContext server,StampKind kind) { this.server=server; this.kind=kind; }
        public int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr instance) {
            instance=IntPtr.Zero;
            if (outer != IntPtr.Zero) return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
            IntPtr unknown=IntPtr.Zero;
            try {
                server.Touch();
                ActivationTrace.Server("CreateInstance "+kind+" IID="+iid);
                VerbHandler handler=new VerbHandler(server,kind);
                unknown=Marshal.GetIUnknownForObject(handler);
                int hr=Marshal.QueryInterface(unknown,ref iid,out instance);
                ActivationTrace.Server("CreateInstance QI -> "+ActivationTrace.HResult(hr));
                return hr;
            } catch (Exception ex) { return Marshal.GetHRForException(ex); }
            finally { if (unknown!=IntPtr.Zero) Marshal.Release(unknown); }
        }
        public int LockServer(bool locked) { server.SetLock(locked); return 0; }
    }

    internal sealed class ServerContext : ApplicationContext {
        [DllImport("ole32.dll")] private static extern int CoRegisterClassObject(ref Guid clsid, IntPtr factory, uint context, uint flags, out uint cookie);
        [DllImport("ole32.dll")] private static extern int CoRevokeClassObject(uint cookie);
        [DllImport("ole32.dll")] private static extern int CoResumeClassObjects();
        [DllImport("ole32.dll")] private static extern int CoSuspendClassObjects();
        private readonly Control dispatcher = new Control();
        private readonly System.Windows.Forms.Timer idle = new System.Windows.Forms.Timer();
        private readonly List<uint> cookies = new List<uint>();
        private readonly List<VerbFactory> factories = new List<VerbFactory>();
        private int pending, locks, open;
        private long lastActivity;
        private volatile bool invoked;
        private bool revoked;
        internal ServerContext() {
            try {
                ActivationTrace.Server("Creating dispatch HWND.");
                IntPtr window=dispatcher.Handle;
                Touch();
                // A single local server hosts both verbs. Publish both factories together.
                foreach (StampKind kind in new StampKind[]{StampKind.Created,StampKind.Modified}) {
                    VerbFactory factory=new VerbFactory(this,kind);
                    factories.Add(factory);
                    Guid clsid=Names.ClassId(kind);
                    // Use the canonical IUnknown identity of the CCW, as CoRegisterClassObject requires.
                    ActivationTrace.Server("Preparing class factory "+kind+" "+clsid);
                    IntPtr pointer=Marshal.GetIUnknownForObject(factory);
                    try {
                        Guid iid=typeof(IClassFactory).GUID;
                        IntPtr classFactory=IntPtr.Zero;
                        try { ActivationTrace.Check(Marshal.QueryInterface(pointer,ref iid,out classFactory),"Factory QI IClassFactory "+kind); }
                        finally { if (classFactory!=IntPtr.Zero) Marshal.Release(classFactory); }
                        uint cookie;
                        ActivationTrace.Server("BEGIN CoRegisterClassObject "+kind);
                        int hr=CoRegisterClassObject(ref clsid,pointer,4,1|4,out cookie); // LOCAL_SERVER, MULTIPLEUSE | SUSPENDED
                        ActivationTrace.Check(hr,"CoRegisterClassObject "+kind+" "+clsid);
                        cookies.Add(cookie);
                    } finally { Marshal.Release(pointer); }
                }
                ActivationTrace.Server("BEGIN CoResumeClassObjects");
                ActivationTrace.Check(CoResumeClassObjects(),"CoResumeClassObjects");
                idle.Interval=1000;
                idle.Tick += delegate {
                    if (open!=0 || VolatileRead(ref pending)!=0 || VolatileRead(ref locks)>0) return;
                    double elapsed=(DateTime.UtcNow.Ticks-Interlocked.Read(ref lastActivity))/(double)TimeSpan.TicksPerSecond;
                    // Give clients time to query interfaces, pass a selection, and release their proxy.
                    if (elapsed >= (invoked ? 30 : 120)) ExitThread();
                };
                idle.Start();
                ActivationTrace.Server("Class factories ready; entering STA message loop.");
            } catch {
                Revoke();
                dispatcher.Dispose(); idle.Dispose();
                throw;
            }
        }
        private static int VolatileRead(ref int value) { return Interlocked.CompareExchange(ref value,0,0); }
        internal void Touch() { Interlocked.Exchange(ref lastActivity, DateTime.UtcNow.Ticks); }
        internal void Attempt() { invoked=true; Touch(); }
        internal void SetLock(bool locked) { if (locked) Interlocked.Increment(ref locks); else Interlocked.Decrement(ref locks); Touch(); }
        internal void Enqueue(StampKind kind,string[] paths) {
            Interlocked.Increment(ref pending);
            try {
                dispatcher.BeginInvoke((MethodInvoker)delegate {
                    invoked=true;
                    try { ShowEditor(kind,paths); }
                    catch (Exception ex) { ActivationTrace.Server("Editor error: "+ActivationTrace.HResult(Marshal.GetHRForException(ex))); Program.ShowError(ex.Message); }
                    finally { Interlocked.Decrement(ref pending); Touch(); }
                });
            } catch { Interlocked.Decrement(ref pending); throw; }
        }
        private void ShowEditor(StampKind kind,string[] paths) {
            EditorForm form = new EditorForm(kind,paths);
            open++;
            form.FormClosed += delegate { open--; Touch(); form.Dispose(); };
            try { form.Show(); }
            catch { open--; form.Dispose(); throw; }
        }
        private void Revoke() {
            if (revoked) return;
            revoked=true;
            if (cookies.Count>0) {
                ActivationTrace.Server("Suspending class factories: "+ActivationTrace.HResult(CoSuspendClassObjects()));
                foreach (uint cookie in cookies) ActivationTrace.Server("CoRevokeClassObject: "+ActivationTrace.HResult(CoRevokeClassObject(cookie)));
                cookies.Clear();
            }
            GC.KeepAlive(factories);
        }
        protected override void ExitThreadCore() {
            idle.Stop();
            Revoke();
            dispatcher.Dispose();
            idle.Dispose();
            base.ExitThreadCore();
        }
    }
}
