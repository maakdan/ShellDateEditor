using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ShellDateEditor {
    public enum StampKind { Created, Modified }

    internal static class Names {
        internal const string CreatedClsid = "{F72AEF52-9C6C-4B26-907F-9D74E6D1E41B}";
        internal const string ModifiedClsid = "{0BD84239-1F75-4D55-88F1-99C492AE7B5B}";
        internal const string Title = "날짜 수정 도구";
        internal static string Verb(StampKind kind) {
            return kind == StampKind.Created ? "만든 날짜 수정" : "수정된 날짜 수정";
        }
        internal static Guid ClassId(StampKind kind) {
            return new Guid(kind == StampKind.Created ? CreatedClsid : ModifiedClsid);
        }
        internal static StampKind ParseKind(string arg) {
            if (String.Equals(arg,"created",StringComparison.OrdinalIgnoreCase)) return StampKind.Created;
            if (String.Equals(arg,"modified",StringComparison.OrdinalIgnoreCase)) return StampKind.Modified;
            throw new ArgumentException("Expected created or modified.");
        }
    }

    internal static class Preferences {
        private const string KeyPath = @"Software\ShellDateEditor";
        internal static int LoadYear() {
            try {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath)) {
                    if (key != null) {
                        object value = key.GetValue("LastYear");
                        if (value is int && (int)value >= 1601 && (int)value <= 9999) return (int)value;
                    }
                }
            } catch { /* A missing or inaccessible preference must not prevent editing. */ }
            return DateTime.Now.Year;
        }
        internal static void SaveYear(int year) {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath)) {
                if (key == null) throw new InvalidOperationException("Cannot save LastYear.");
                key.SetValue("LastYear", year, RegistryValueKind.DWord);
            }
        }
    }

    internal sealed class ItemStamp {
        internal readonly string Path;
        internal readonly long Original;
        internal readonly DateTime Local;
        internal ItemStamp(string path, StampKind kind) {
            Path = path;
            Original = NativeFile.Read(path, kind);
            Local = DateTime.FromFileTimeUtc(Original).ToLocalTime();
        }
        internal ItemStamp(string path, long value) {
            Path=path; Original=value; Local=DateTime.FromFileTimeUtc(value).ToLocalTime();
        }
    }

    internal sealed class FileMetadata {
        internal long Created, Modified;
        internal ulong Size;
        internal bool IsDirectory;
        internal long Stamp(StampKind kind) { return kind==StampKind.Created ? Created : Modified; }
        internal void SetStamp(StampKind kind,long value) {
            if (kind==StampKind.Created) Created=value; else Modified=value;
        }
    }

    internal static class DateRules {
        internal static bool TryNumber(string text, int min, int max, out int value) {
            value = 0;
            if (String.IsNullOrEmpty(text)) return false;
            foreach (char c in text) if (c < '0' || c > '9') return false;
            return Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
        }
        internal static long Compose(int year, int month, int day, int hour, int minute, int second, ItemStamp item, bool preserveTime) {
            DateTime old = item.Local;
            if (preserveTime) { hour = old.Hour; minute = old.Minute; second = old.Second; }
            DateTime local = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
            if (preserveTime || (old.Hour == hour && old.Minute == minute && old.Second == second))
                local = local.AddTicks(old.Ticks % TimeSpan.TicksPerSecond);
            TimeZoneInfo zone = TimeZoneInfo.Local;
            if (zone.IsInvalidTime(local))
                throw new ArgumentException("해당 시각은 일광 절약 시간 전환으로 존재하지 않습니다.");
            if (zone.IsAmbiguousTime(local)) {
                TimeSpan oldOffset = zone.GetUtcOffset(DateTime.FromFileTimeUtc(item.Original));
                foreach (TimeSpan offset in zone.GetAmbiguousTimeOffsets(local)) {
                    if (offset == oldOffset) return ValidFileTime(new DateTimeOffset(local, offset).UtcDateTime.ToFileTimeUtc());
                }
            }
            return ValidFileTime(TimeZoneInfo.ConvertTimeToUtc(local, zone).ToFileTimeUtc());
        }
        private static long ValidFileTime(long value) {
            if (value==0) throw new ArgumentException("Windows treats an all-zero FILETIME as no change.");
            return value;
        }
    }

    internal static class NativeFile {
        private const uint ReadAttributes = 0x80, WriteAttributes = 0x100;
        private const uint ShareAll = 1 | 2 | 4, OpenExisting = 3;
        private const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true, ExactSpelling=true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [StructLayout(LayoutKind.Sequential)]
        private struct HandleInfo {
            internal uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh,
                ModifiedLow, ModifiedHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle h,out HandleInfo info);
        [DllImport("kernel32.dll", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileTime(SafeFileHandle h, out long created, out long accessed, out long modified);
        [DllImport("kernel32.dll", EntryPoint="SetFileTime", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCreated(SafeFileHandle h, ref long created, IntPtr accessed, IntPtr modified);
        [DllImport("kernel32.dll", EntryPoint="SetFileTime", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetModified(SafeFileHandle h, IntPtr created, IntPtr accessed, ref long modified);
        [DllImport("kernel32.dll", EntryPoint="SetFileTime", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetAllForTest(SafeFileHandle h, ref long created, ref long accessed, ref long modified);
        [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
        private static extern void SHChangeNotify(uint ev, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string a, IntPtr b);
        internal static string ExtendedPath(string path) {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\.\", StringComparison.Ordinal)) throw new ArgumentException("Device paths are not supported.");
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
            if (path.Length >= 3 && path[1] == ':' && path[2] == '\\') return @"\\?\" + path;
            return ExtendedPath(System.IO.Path.GetFullPath(path));
        }
        private static SafeFileHandle Open(string path, uint access) {
            SafeFileHandle h = CreateFileW(ExtendedPath(path), access, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
            if (h.IsInvalid) {
                int error = Marshal.GetLastWin32Error(); h.Dispose(); throw new Win32Exception(error);
            }
            return h;
        }
        private static long JoinTime(uint high,uint low) { return unchecked((long)(((ulong)high<<32)|low)); }
        internal static FileMetadata ReadMetadata(string path) {
            using (SafeFileHandle h=Open(path,ReadAttributes)) {
                HandleInfo info;
                if (!GetFileInformationByHandle(h,out info)) throw new Win32Exception(Marshal.GetLastWin32Error());
                return new FileMetadata { Created=JoinTime(info.CreatedHigh,info.CreatedLow),
                    Modified=JoinTime(info.ModifiedHigh,info.ModifiedLow),
                    Size=((ulong)info.SizeHigh<<32)|info.SizeLow, IsDirectory=(info.Attributes&0x10)!=0 };
            }
        }
        internal static long[] ReadAll(string path) {
            using (SafeFileHandle h = Open(path, ReadAttributes)) {
                long c, a, m;
                if (!GetFileTime(h, out c, out a, out m)) throw new Win32Exception(Marshal.GetLastWin32Error());
                return new long[] {c, a, m};
            }
        }
        internal static long Read(string path, StampKind kind) {
            return ReadAll(path)[kind == StampKind.Created ? 0 : 2];
        }
        internal static void Write(string path, StampKind kind, long fileTime) {
            using (SafeFileHandle h = Open(path, WriteAttributes)) {
                bool ok = kind == StampKind.Created ? SetCreated(h, ref fileTime, IntPtr.Zero, IntPtr.Zero) : SetModified(h, IntPtr.Zero, IntPtr.Zero, ref fileTime);
                if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        internal static void Notify(string path) {
            // SHCNE_UPDATEITEM, SHCNF_PATHW. Do not let a refresh error invalidate a successful write.
            try { SHChangeNotify(0x00002000, 0x0005, path, IntPtr.Zero); } catch { }
        }
        internal static void SeedForTest(string path, long c, long a, long m) {
            using (SafeFileHandle h = Open(path, WriteAttributes)) {
                if (!SetAllForTest(h, ref c, ref a, ref m)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
    }
}
