using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 処理時間の記録（T7）の環境の情報（D5）と、ドライブの種類（D6）。PC の名前・利用者の名前・パスは書かない。
    /// </summary>
    internal static class PerfEnvironment
    {
        private static readonly ConcurrentDictionary<string, string> _driveKinds = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>env の行の詳細（版・OS・CPU・メモリ・リモートデスクトップか・画面・関係する設定）。</summary>
        public static string Describe()
        {
            Screen primary = Screen.PrimaryScreen;
            return PerfProbe.Details(
                ("ver", Application.ProductVersion),
                ("os", RuntimeInformation.OSDescription),
                ("cpu", Safe(CpuName)),
                ("cores", Environment.ProcessorCount),
                ("memMB", GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024)),
                ("rdp", SystemInformation.TerminalServerSession),
                ("screen", $"{primary?.Bounds.Width}x{primary?.Bounds.Height}"),
                ("dpi", Safe(SystemDpi))) + ";" + Settings();
        }

        /// <summary>env の行の、関係する設定の部分（途中で変わったら env を書き直すために比べる。T31 の D4）。</summary>
        public static string Settings()
        {
            var st = AppSettings.Instance;
            return PerfProbe.Details(
                ("loadMode", st.PictureLoadMode),
                ("prefetch", st.PrefetchEnabled), ("ahead", st.PrefetchAhead), ("behind", st.PrefetchBehind), ("decodeAhead", st.PrefetchDecode),
                ("cacheMB", st.ByteCacheLimitMB), ("vlc", st.UseVlc), ("noEnlarge", st.ViewNoEnlarge),
                ("tile", st.TileMode), ("tileCount", st.TileCount));
        }

        /// <summary>
        /// パスのドライブ（文字）と種類（hdd・ssd・fixed〔判定できない固定ディスク〕・net・removable・cd・other）。例「D:hdd」「net」。
        /// 固定ディスクは OS にシークの遅れの有無を聞いて HDD か SSD かを決める。ドライブごとに 1 回だけ聞いて覚える。
        /// </summary>
        public static string DriveOf(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return "?";
            }
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return "net";
            }
            string root;
            try
            {
                root = Path.GetPathRoot(path);
            }
            catch (ArgumentException)
            {
                return "?";
            }
            if (string.IsNullOrEmpty(root))
            {
                return "?";
            }
            return _driveKinds.GetOrAdd(root, r => $"{r.TrimEnd('\\')}{KindOf(r)}");
        }

        private static string KindOf(string root)
        {
            try
            {
                switch (new DriveInfo(root).DriveType)
                {
                    case DriveType.Network: return "net";
                    case DriveType.Removable: return "removable";
                    case DriveType.CDRom: return "cd";
                    case DriveType.Fixed: return SeekPenalty(root) switch { true => "hdd", false => "ssd", _ => "fixed" };
                    default: return "other";
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                AppLog.Warn("PerfEnvironment", $"ドライブの種類を調べられません: {root}", ex);
                return "?";
            }
        }

        private static string CpuName()
        {
            using RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "?";
        }

        private static string SystemDpi()
        {
            using Graphics g = Graphics.FromHwnd(IntPtr.Zero);
            return g.DpiX.ToString("0");
        }

        /// <summary>調べるのに失敗しても、記録は続ける（理由の名前を値にする）。</summary>
        private static string Safe(Func<string> value)
        {
            try
            {
                return value();
            }
            catch (Exception ex)
            {
                return "?" + ex.GetType().Name;
            }
        }

        // ---- シークの遅れ（IOCTL_STORAGE_QUERY_PROPERTY・StorageDeviceSeekPenaltyProperty） ----

        private const uint IoctlStorageQueryProperty = 0x002D1400;

        [StructLayout(LayoutKind.Sequential)]
        private struct StoragePropertyQuery
        {
            public int PropertyId;   // 7 = StorageDeviceSeekPenaltyProperty
            public int QueryType;    // 0 = PropertyStandardQuery
            public byte Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SeekPenaltyDescriptor
        {
            public uint Version;
            public uint Size;
            [MarshalAs(UnmanagedType.U1)] public bool IncursSeekPenalty;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref StoragePropertyQuery input, int inputSize,
            out SeekPenaltyDescriptor output, int outputSize, out int returned, IntPtr overlapped);

        /// <summary>ドライブがシークで遅れるか（true は HDD）。聞けなければ null。管理者の権限は要らない（読み書きの権限なしで開く）。</summary>
        private static bool? SeekPenalty(string root)
        {
            string volume = @"\\.\" + root.TrimEnd('\\');
            using SafeFileHandle handle = CreateFileW(volume, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);   // 共有は読み書き、OPEN_EXISTING
            if (handle.IsInvalid)
            {
                return null;
            }
            var query = new StoragePropertyQuery { PropertyId = 7, QueryType = 0 };
            bool ok = DeviceIoControl(handle, IoctlStorageQueryProperty, ref query, Marshal.SizeOf<StoragePropertyQuery>(),
                out SeekPenaltyDescriptor result, Marshal.SizeOf<SeekPenaltyDescriptor>(), out _, IntPtr.Zero);
            return ok ? result.IncursSeekPenalty : null;
        }
    }
}
