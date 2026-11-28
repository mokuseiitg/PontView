using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 書庫の中の動画を、メモリに取り出して再生してよいかを決め、取り出す（F18 段階 2、VLC のとき）。一時フォルダには書かない。
    /// 取り出す上限 = min（設定の上限, 空いている実メモリの 1/4）。設定の上限以下でも、この上限を超えたら、再生の操作を待つ。
    /// </summary>
    public static class ArchiveVideoLoader
    {
        /// <summary>再生の操作で取り出すとき、取り出したあとに残す空き実メモリ。</summary>
        private const ulong ReserveBytes = 1UL << 30;

        public enum Decision
        {
            Load,          // すぐ取り出して再生する
            WaitForPlay,   // メモリの空きが少ないので、再生の操作を待つ
            TooLarge       // 設定の上限を超えるので、再生しない
        }

        /// <summary>判定の結果と、取り出しに読む量（ソリッドは前の分を含む）。</summary>
        public readonly struct Plan
        {
            public Plan(Decision decision, long cost) { Decision = decision; Cost = cost; }
            public Decision Decision { get; }
            public long Cost { get; }
        }

        /// <summary>書庫の中の動画の判定をする。目録（覚えてあるもの）を引き、ソリッドの見積もりは背景で行う。</summary>
        public static async Task<Plan> MakePlanAsync(ArchiveEntryItem item)
        {
            ArchiveHelper archive = await item.Archive.GetCatalogAsync(CancellationToken.None).ConfigureAwait(false);
            bool solid = archive.IsSolid;
            long cost = solid ? archive.EstimateExtractCost(item.EntryIndex) : item.Info.Size;
            int limitMB = solid ? AppSettings.Instance.SolidArchiveVideoLimitMB : AppSettings.Instance.ArchiveVideoLimitMB;
            return new Plan(Decide(cost, limitMB * 1024L * 1024, AvailablePhysicalMemory()), cost);
        }

        /// <summary>読む量・設定の上限・空いている実メモリから決める。</summary>
        public static Decision Decide(long cost, long settingLimit, ulong availablePhysical)
        {
            if (cost > settingLimit)
            {
                return Decision.TooLarge;
            }
            long memoryLimit = (long)Math.Min((ulong)settingLimit, availablePhysical / 4);
            return cost > memoryLimit ? Decision.WaitForPlay : Decision.Load;
        }

        /// <summary>再生の操作で取り出してよいか（取り出したあとも、空き実メモリが 1GB 残る）。</summary>
        public static bool CanLoadOnRequest(long cost)
        {
            ulong available = AvailablePhysicalMemory();
            return available > (ulong)cost && available - (ulong)cost >= ReserveBytes;
        }

        /// <summary>動画をメモリに取り出す（背景で）。取り消されたら null。progress には展開の割合が届く（F65）。</summary>
        public static async Task<byte[]> ReadAsync(ArchiveEntryItem item, CancellationToken token, IProgress<ReadProgress> progress = null)
        {
            ArchiveHelper archive = await item.Archive.GetCatalogAsync(token).ConfigureAwait(false);
            return await Task.Run(() => token.IsCancellationRequested ? null : archive.ReadAllBytes(item.EntryIndex, token, progress)).ConfigureAwait(false);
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

        /// <summary>空いている実メモリ（バイト）。取れないときは 0（取り出さない側に倒す）。</summary>
        public static ulong AvailablePhysicalMemory()
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status))
            {
                AppLog.Warn("ArchiveVideoLoader", $"空きメモリを取れません: {Marshal.GetLastWin32Error()}");
                return 0;
            }
            return status.ullAvailPhys;
        }
    }
}
