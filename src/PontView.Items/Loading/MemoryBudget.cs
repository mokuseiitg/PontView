using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PontView.Items
{
    /// <summary>
    /// 画像のキャッシュに使ってよいメモリ（T21 の D3）。上限は min(設定, 空き実メモリの 1/8)。
    /// 空き実メモリは GlobalMemoryStatusEx で調べ、見直しは 1 秒に 1 回まで（読み込みのたびと、呼ぶ側の 10 秒ごと）。
    /// </summary>
    public sealed class MemoryBudget
    {
        private const double MinIntervalSeconds = 1;
        private readonly Func<int> _settingMegabytes;
        private readonly object _lock = new object();   // 読み込み（背景）と呼ぶ側の 10 秒ごと（UI）から呼ばれる
        private long _lastRefresh;   // Stopwatch の時刻。0 はまだ見ていない

        /// <param name="settingMegabytes">設定の上限（MB）を返す関数（設定画面で変わるので、見直すたびに読む）</param>
        public MemoryBudget(Func<int> settingMegabytes)
        {
            _settingMegabytes = settingMegabytes;
        }

        /// <summary>バイト列のキャッシュの上限（バイト）。Refresh で決め直す。</summary>
        public long ByteCacheLimit { get; private set; }

        /// <summary>最後に見た空き実メモリ（バイト）。</summary>
        public long AvailablePhysical { get; private set; }

        private const long StopPrefetchBelow = 512L * 1024 * 1024;   // これを切ったら先読みそのものをやめる（F59 の D7）
        private const long StopDecodeBelow = 1024L * 1024 * 1024;    // これを切ったらデコードまでの先読みをやめる

        /// <summary>先読みしてよいか（空き実メモリが 512 MB 以上。分からないときは許す）。</summary>
        public bool AllowPrefetch => AvailablePhysical <= 0 || AvailablePhysical >= StopPrefetchBelow;

        /// <summary>デコードまでしてよい枚数（空き実メモリが 1 GB を切ったら 0。分からないときは設定のまま）。</summary>
        public int DecodedAhead(int setting) => AvailablePhysical > 0 && AvailablePhysical < StopDecodeBelow ? 0 : setting;

        /// <summary>
        /// 空き実メモリを見直して上限を決め直す。force でなければ、前から 1 秒たっていないときは何もしない。上限が変わったら true。
        /// </summary>
        public bool Refresh(bool force = false)
        {
            lock (_lock)
            {
                return RefreshLocked(force);
            }
        }

        private bool RefreshLocked(bool force)
        {
            if (!force && _lastRefresh != 0 && Stopwatch.GetElapsedTime(_lastRefresh).TotalSeconds < MinIntervalSeconds)
            {
                return false;
            }
            _lastRefresh = Stopwatch.GetTimestamp();
            long setting = (long)Math.Max(1, _settingMegabytes()) * 1024 * 1024;
            long available = AvailablePhysicalMemory();
            AvailablePhysical = available;
            // 空きが分からないときは設定のまま（キャッシュを止めない）
            long limit = available > 0 ? Math.Min(setting, available / 8) : setting;
            if (limit == ByteCacheLimit)
            {
                return false;
            }
            ByteCacheLimit = limit;
            Debug.WriteLine($"[T21] 上限 {MemoryByteCache.Mb(limit)}（設定 {MemoryByteCache.Mb(setting)}・空き実メモリ {MemoryByteCache.Mb(available)}）");
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

        /// <summary>空いている実メモリ（バイト）。取れないときは 0 で、警告に残す。</summary>
        public static long AvailablePhysicalMemory()
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status))
            {
                Trace.WriteLine($"[MemoryBudget] 空き実メモリを取れません: {Marshal.GetLastWin32Error()}");
                return 0;
            }
            return (long)Math.Min(status.ullAvailPhys, long.MaxValue);
        }
    }
}
