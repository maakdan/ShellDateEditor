using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: ComVisible(false)]
[assembly: System.Reflection.AssemblyTitle("Shell Date Editor")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]

namespace ShellDateEditor {
    internal static class Program {
        [STAThread]
        private static int Main(string[] args) {
            bool serverMode=Array.Exists(args,delegate(string a) { return String.Equals(a,"--server",StringComparison.OrdinalIgnoreCase) || String.Equals(a,"-Embedding",StringComparison.OrdinalIgnoreCase) || String.Equals(a,"/Embedding",StringComparison.OrdinalIgnoreCase); });
            bool testMode=args.Length>=2 && (args[0]=="--com-test" || args[0]=="--self-test");
            if (serverMode) ActivationTrace.Server("Starting COM host; PID="+System.Diagnostics.Process.GetCurrentProcess().Id+"; bitness="+(IntPtr.Size*8));
            try {
                if (serverMode || testMode) Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.OleRequired();
                if (serverMode) {
                    ActivationTrace.Server("OLE initialized; registering both class factories.");
                    Application.Run(new ServerContext()); return 0;
                }
                if (args.Length>=2 && args[0]=="--self-test") return SelfTest.Run(args[1]);
                if (args.Length>=2 && args[0]=="--com-test") return ComTest.Run(args[1]);
                if (args.Length>=3 && args[0]=="--edit") {
                    string[] paths=new string[args.Length-2]; Array.Copy(args,2,paths,0,paths.Length);
                    Application.Run(new EditorForm(Names.ParseKind(args[1]),paths)); return 0;
                }
                MessageBox.Show("파일 또는 폴더를 우클릭하여 사용하세요.",Names.Title,MessageBoxButtons.OK,MessageBoxIcon.Information);
                return 0;
            } catch (Exception ex) {
                if (serverMode) ActivationTrace.Server("FATAL: "+ex.ToString());
                else if (testMode) ActivationTrace.Write(args[1],"FATAL: "+ex.ToString());
                else ShowError(ex.Message);
                return 1;
            }
        }
        internal static void ShowError(string message) {
            using (Form owner=new Form()) {
                owner.TopMost=true; owner.ShowInTaskbar=false; owner.FormBorderStyle=FormBorderStyle.None;
                owner.StartPosition=FormStartPosition.CenterScreen; owner.Size=new System.Drawing.Size(1,1); owner.Opacity=0;
                owner.Show();
                MessageBox.Show(owner,message,Names.Title,MessageBoxButtons.OK,MessageBoxIcon.Error);
            }
        }
    }


    internal static class ActivationTrace {
        internal static string ServerPath {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShellDateEditor", "server-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".log"); }
        }
        internal static string HResult(int hr) { return "0x" + unchecked((uint)hr).ToString("X8"); }
        internal static void Write(string path, string message) {
            try {
                string directory=Path.GetDirectoryName(Path.GetFullPath(path));
                Directory.CreateDirectory(directory);
                // Diagnostic files are local; do not record the selected file names.
                using (FileStream f=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite))
                using (StreamWriter w=new StreamWriter(f,new System.Text.UTF8Encoding(false))) {
                    w.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture)+" "+message);
                }
            } catch { /* Logging must never prevent COM activation. */ }
        }
        internal static void Server(string message) { Write(ServerPath,message); }
        internal static void Check(int hr,string operation) {
            Server(operation+" -> "+HResult(hr));
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    internal static class ComTest {
        private static void Step(string logPath,string message) { ActivationTrace.Write(logPath,message); }
        private static void Check(string logPath,int hr,string operation) { Step(logPath,operation+" -> "+ActivationTrace.HResult(hr)); Marshal.ThrowExceptionForHR(hr); }
        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid clsid,IntPtr outer,uint context,ref Guid iid,out IntPtr result);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        private static extern int SHParseDisplayName([MarshalAs(UnmanagedType.LPWStr)] string path,IntPtr bindContext,out IntPtr pidl,uint flags,out uint attributes);
        [DllImport("shell32.dll")]
        private static extern int SHCreateShellItemArrayFromIDLists(uint count,[MarshalAs(UnmanagedType.LPArray,SizeParamIndex=0)] IntPtr[] pidls,[MarshalAs(UnmanagedType.Interface)] out IShellItemArray items);
        internal static int Run(string logPath) {
            string root=null; int result=1;
            Step(logPath,"COM test started; PID="+System.Diagnostics.Process.GetCurrentProcess().Id+"; bitness="+(IntPtr.Size*8));
            IntPtr[] pidls=new IntPtr[2]; IShellItemArray items=null;
            try {
                root=Path.Combine(Path.GetTempPath(),"ShellDateEditor-comtest-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                string file=Path.Combine(root,"sample.txt"),folder=Path.Combine(root,"folder");
                File.WriteAllText(file,"sample"); Directory.CreateDirectory(folder);
                string[] paths={file,folder};
                for (int i=0;i<2;i++) { uint attr; Check(logPath,SHParseDisplayName(paths[i],IntPtr.Zero,out pidls[i],0,out attr),"SHParseDisplayName item "+i); }
                Check(logPath,SHCreateShellItemArrayFromIDLists(2,pidls,out items),"SHCreateShellItemArrayFromIDLists");
                foreach (StampKind kind in new StampKind[]{StampKind.Created,StampKind.Modified}) {
                    Guid clsid=Names.ClassId(kind), iid=new Guid("00000000-0000-0000-C000-000000000046"); // IUnknown first: distinguish launch/registration from interface marshaling.
                    IntPtr ptr=IntPtr.Zero; object obj=null;
                    try {
                        Step(logPath,"BEGIN CoCreateInstance "+kind+" "+clsid);
                        Check(logPath,CoCreateInstance(ref clsid,IntPtr.Zero,4,ref iid,out ptr),"CoCreateInstance IUnknown "+kind);
                        obj=Marshal.GetObjectForIUnknown(ptr);
                        Step(logPath,"BEGIN QueryInterface IExecuteCommand");
                        IExecuteCommand cmd=(IExecuteCommand)obj;
                        Step(logPath,"PASS QueryInterface IExecuteCommand");
                        Step(logPath,"BEGIN QueryInterface IObjectWithSelection");
                        IObjectWithSelection selection=(IObjectWithSelection)obj;
                        Step(logPath,"PASS QueryInterface IObjectWithSelection");
                        Step(logPath,"BEGIN SetSelection");
                        Check(logPath,selection.SetSelection(items),"SetSelection");
                        Guid selId=typeof(IShellItemArray).GUID; IntPtr received=IntPtr.Zero;
                        try {
                            Step(logPath,"BEGIN GetSelection");
                            Check(logPath,selection.GetSelection(ref selId,out received),"GetSelection");
                            IShellItemArray selected=(IShellItemArray)Marshal.GetObjectForIUnknown(received);
                            string[] actual=ShellPaths.Read(selected);
                            if (actual.Length!=2 || !Array.Exists(actual,delegate(string p) { return String.Equals(Path.GetFileName(p),"sample.txt",StringComparison.OrdinalIgnoreCase); }) || !Array.Exists(actual,delegate(string p) { return String.Equals(Path.GetFileName(p),"folder",StringComparison.OrdinalIgnoreCase); })) throw new Exception("Wrong COM selection.");
                        } finally { if (received!=IntPtr.Zero) Marshal.Release(received); }
                        Check(logPath,cmd.SetNoShowUI(true),"SetNoShowUI");
                        Step(logPath,"BEGIN Execute (no UI)");
                        int executeHr=cmd.Execute();
                        Step(logPath,"Execute -> "+ActivationTrace.HResult(executeHr));
                        if (executeHr!=unchecked((int)0x80004004)) throw new Exception("No-UI execution did not cancel safely.");
                        Step(logPath,"PASS: "+kind+" COM activation, IExecuteCommand, two-item selection, safe no-UI cancellation");
                    } finally {
                        if (obj!=null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
                        if (ptr!=IntPtr.Zero) Marshal.Release(ptr);
                    }
                }
                Step(logPath,"COM TESTS PASSED"); result=0;
            } catch (Exception ex) { Step(logPath,"FAIL: "+ActivationTrace.HResult(Marshal.GetHRForException(ex))+" "+ex.ToString()); }
            finally {
                if (items!=null && Marshal.IsComObject(items)) Marshal.ReleaseComObject(items);
                foreach (IntPtr p in pidls) if (p!=IntPtr.Zero) Marshal.FreeCoTaskMem(p);
                if (root!=null) try { Directory.Delete(root,true); } catch { }
            }
            return result;
        }
    }

    internal static class SelfTest {
        private static void Check(bool condition,string name,List<string> report) {
            if (!condition) throw new Exception("FAIL: "+name);
            report.Add("PASS: "+name);
        }
        internal static int Run(string logPath) {
            List<string> report=new List<string>(); string root=null; int result=1;
            try {
                int n;
                Check(DateRules.TryNumber("1",1,12,out n)&&n==1,"one-digit month",report);
                Check(DateRules.TryNumber("01",1,12,out n)&&n==1,"zero-padded month",report);
                Check(!DateRules.TryNumber("13",1,12,out n),"reject month 13",report);
                Check(!DateRules.TryNumber("",1,31,out n),"reject empty day",report);
                Check(!DateRules.TryNumber("1a",1,31,out n),"reject non-digit",report);
                Check(DateTime.DaysInMonth(2024,2)==29 && DateTime.DaysInMonth(2025,2)==28,"leap-year day limits",report);
                Check(Navigation.Target(0,Keys.Left,false)==Navigation.None && Navigation.Target(0,Keys.Right,false)==1,"year horizontal arrows",report);
                Check(Navigation.Target(0,Keys.Enter,false)==1 && Navigation.Target(1,Keys.Enter,false)==2 && Navigation.Target(2,Keys.Enter,false)==Navigation.Apply,"date Enter rules",report);
                Check(Navigation.Target(2,Keys.Right,false)==3 && Navigation.Target(2,Keys.Tab,false)==3 && Navigation.Target(3,Keys.Left,false)==2,"day/hour boundary",report);
                for (int i=0;i<3;i++) Check(Navigation.Target(i,Keys.Down,false)==i+3 && Navigation.Target(i+3,Keys.Up,false)==i,"vertical column "+i,report);
                Check(Navigation.Target(5,Keys.Enter,false)==Navigation.None,"second Enter cannot submit",report);
                using (TimeSpin spin=new TimeSpin(23,4)) {
                    Check(spin.Text=="04","time zero-padding",report);
                    spin.UpButton(); Check(spin.Text=="05","spin increment",report);
                    spin.DownButton(); Check(spin.Text=="04","spin decrement",report);
                }
                SelectionState state=new SelectionState(4);
                Check(!state.Active && !state.Previous() && state.Pending().Count==4,"initial batch selection state",report);
                state.Start(); state.Confirm(0); Check(state.Next() && state.Current==1,"first individual write advances",report);
                state.Confirm(1); state.Next(); state.Previous();
                Check(state.Current==1 && state.IsConfirmed(1) && state.Pending().Count==2 && state.Pending()[0]==2,"previous retains confirmed status",report);
                state.Confirm(1); state.Next(); state.Confirm(2);
                Check(state.Pending().Count==1 && state.Pending()[0]==3,"bulk remaining excludes confirmed items",report);
                state.Confirm(3); Check(!state.Next() && state.Pending().Count==0,"all confirmed closes sequence",report);
                SelectionState partial=new SelectionState(4); partial.Confirm(0); partial.Confirm(2); partial.Start();
                Check(partial.Current==1 && partial.Pending().Count==2 && partial.Pending()[1]==3,"partial bulk failure retains only pending entries",report);
                root=Path.Combine(Path.GetTempPath(),"ShellDateEditor-test-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                string file=Path.Combine(root,"sample.txt"), folder=Path.Combine(root,"folder");
                File.WriteAllText(file,"sample"); Directory.CreateDirectory(folder);
                long c=new DateTime(2020,4,10,15,16,18,DateTimeKind.Utc).ToFileTimeUtc();
                long a=new DateTime(2021,5,12,16,18,20,DateTimeKind.Utc).ToFileTimeUtc();
                long m=new DateTime(2022,6,14,17,20,22,DateTimeKind.Utc).ToFileTimeUtc();
                long t=new DateTime(2023,7,16,18,22,24,DateTimeKind.Utc).ToFileTimeUtc();
                foreach (string path in new string[]{file,folder}) {
                    NativeFile.SeedForTest(path,c,a,m);
                    long[] before=NativeFile.ReadAll(path);
                    ItemStamp old=new ItemStamp(path,StampKind.Modified);
                    long composed=DateRules.Compose(2024,2,29,0,0,0,old,true);
                    DateTime local=DateTime.FromFileTimeUtc(composed).ToLocalTime();
                    Check(local.Year==2024&&local.Month==2&&local.Day==29&&local.TimeOfDay==old.Local.TimeOfDay,"keep local time: "+Path.GetFileName(path),report);
                    NativeFile.Write(path,StampKind.Created,t);
                    long[] after=NativeFile.ReadAll(path);
                    Check(after[0]==t&&after[1]==before[1]&&after[2]==before[2],"only creation changed: "+Path.GetFileName(path),report);
                    NativeFile.Write(path,StampKind.Modified,c);
                    long[] end=NativeFile.ReadAll(path);
                    Check(end[2]==c&&end[0]==after[0]&&end[1]==after[1],"only modification changed: "+Path.GetFileName(path),report);
                }
                FileMetadata fileInfo=NativeFile.ReadMetadata(file), folderInfo=NativeFile.ReadMetadata(folder);
                Check(!fileInfo.IsDirectory && fileInfo.Size==(ulong)new FileInfo(file).Length && folderInfo.IsDirectory,"native size and directory metadata",report);
                Check(fileInfo.Created==t && fileInfo.Modified==c,"native metadata creation/modified values",report);
                using (EditorForm editor=new EditorForm(StampKind.Modified,new string[]{file,folder})) {
                    editor.VerifyWorkflowForTest();
                    report.Add("PASS: editor construction, original-year prefix, individual state, previous saved date/time, immutable original labels, pending table, safe warning default, draft restore");
                }
                report.Add("ALL TESTS PASSED"); result=0;
            } catch (Exception ex) { report.Add(ex.ToString()); }
            finally {
                if (root!=null) try { Directory.Delete(root,true); } catch (Exception ex) { report.Add("Cleanup: "+ex.Message); }
                File.WriteAllLines(logPath,report.ToArray(),new System.Text.UTF8Encoding(true));
            }
            return result;
        }
    }
}
