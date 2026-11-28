using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace PontView
{
    /// <summary>Everything への問い合わせの結果の状態（F38）。</summary>
    public enum EverythingStatus
    {
        /// <summary>問い合わせできた。</summary>
        Ok,

        /// <summary>Everything64.dll が無い・読めない。</summary>
        DllMissing,

        /// <summary>Everything が起動していない（見つからない）。</summary>
        NotRunning,

        /// <summary>Everything が索引を作っている途中。</summary>
        DatabaseLoading,

        /// <summary>そのほかの失敗。</summary>
        Failed,

        /// <summary>取り消された（結果は使わない）。</summary>
        Canceled
    }

    /// <summary>問い合わせの結果（F38）。</summary>
    public sealed class EverythingResult
    {
        public EverythingStatus Status;
        public string Message = "";
        public SearchHit[] Hits = Array.Empty<SearchHit>();

        /// <summary>上限で切る前の全件数。</summary>
        public long Total;

        public TimeSpan Elapsed;
    }

    /// <summary>
    /// Everything（voidtools）の SDK の Everything64.dll を P/Invoke で呼ぶ（F38）。DLL は exe の隣から読む。
    /// SDK は検索の条件と結果を DLL の中の 1 か所に持つので、問い合わせは 1 つずつ行う。呼び出しは重くないが、
    /// Everything が応答しないと戻らないので、UI スレッドからは呼ばない（背景で呼ぶ）。
    /// </summary>
    public static class EverythingClient
    {
        private const string DllName = "Everything64.dll";

        // SDK の定数（Everything.h）
        private const uint ErrorIpc = 2;
        private const uint RequestFileName = 0x00000001;
        private const uint RequestPath = 0x00000002;
        private const uint RequestSize = 0x00000010;
        private const uint RequestDateCreated = 0x00000020;
        private const uint RequestDateModified = 0x00000040;
        private const uint SortPathAscending = 3;

        private static readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);   // 問い合わせを 1 つずつにする

        static EverythingClient()
        {
            // 作業フォルダに左右されないよう、exe のフォルダの DLL を読む（B41 の教訓）
            NativeLibrary.SetDllImportResolver(typeof(EverythingClient).Assembly, ResolveDll);
        }

        private static IntPtr ResolveDll(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (!string.Equals(libraryName, DllName, StringComparison.OrdinalIgnoreCase))
            {
                return IntPtr.Zero;   // ほかの DLL（user32 など）は既定の探し方
            }
            string path = Path.Combine(AppContext.BaseDirectory, DllName);
            return NativeLibrary.TryLoad(path, out IntPtr handle) ? handle : IntPtr.Zero;
        }

        /// <summary>
        /// 検索する。結果はパスの昇順で上位 max 件。作成日時は求めない（Everything が索引に持たない値は、求めると 20 倍ほど遅くなるため）。
        /// 背景のスレッドで呼ぶ。待っている間に取り消されたら Canceled を返す。
        /// </summary>
        public static EverythingResult Search(string query, int max, IReadOnlyCollection<string> archiveExtensions, CancellationToken token)
        {
            var result = new EverythingResult();
            if (!Enter(token, result))
            {
                return result;
            }
            var watch = Stopwatch.StartNew();
            try
            {
                if (!Query(query, max, RequestFileName | RequestPath | RequestSize | RequestDateModified, result))
                {
                    return result;
                }
                uint count = Everything_GetNumResults();
                result.Total = Everything_GetTotResults();
                if (count == 0 && !Everything_IsDBLoaded())
                {
                    result.Status = EverythingStatus.DatabaseLoading;
                    result.Message = "Everything が索引を作っています。しばらく待ってから検索してください";
                    return result;
                }
                result.Hits = ReadHits(count, archiveExtensions);
                result.Status = EverythingStatus.Ok;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException)
            {
                AppLog.Warn("EverythingClient", "Everything64.dll を読めません", ex);
                result.Status = EverythingStatus.DllMissing;
                result.Message = $"{DllName} が見つからないか、読めません（exe の隣に置いてください）";
            }
            finally
            {
                result.Elapsed = watch.Elapsed;
                _gate.Release();
            }
            return result;
        }

        /// <summary>
        /// 同じ検索で、作成日時だけを求める（フルパス → 作成日時）。一覧を出したあとに背景で呼び、列を埋める。
        /// 失敗・取り消しのときは null。
        /// </summary>
        public static Dictionary<string, DateTime> SearchCreated(string query, int max, CancellationToken token)
        {
            var result = new EverythingResult();
            if (!Enter(token, result))
            {
                return null;
            }
            try
            {
                if (!Query(query, max, RequestFileName | RequestPath | RequestDateCreated, result))
                {
                    return null;
                }
                uint count = Everything_GetNumResults();
                var map = new Dictionary<string, DateTime>((int)count, StringComparer.OrdinalIgnoreCase);
                for (uint i = 0; i < count && !token.IsCancellationRequested; i++)
                {
                    if (Everything_GetResultDateCreated(i, out long fileTime) && fileTime > 0)
                    {
                        map[FullPathOf(i)] = DateTime.FromFileTime(fileTime);
                    }
                }
                return token.IsCancellationRequested ? null : map;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException)
            {
                AppLog.Warn("EverythingClient", "Everything64.dll を読めません", ex);
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>問い合わせの順番を待つ。取り消されたら false（result は Canceled）。</summary>
        private static bool Enter(CancellationToken token, EverythingResult result)
        {
            try
            {
                _gate.Wait(token);
                if (!token.IsCancellationRequested)
                {
                    return true;
                }
                _gate.Release();
            }
            catch (OperationCanceledException)
            {
            }
            result.Status = EverythingStatus.Canceled;
            return false;
        }

        /// <summary>条件を設定して問い合わせる（応答を待つ）。失敗したら result に理由を入れて false。</summary>
        private static bool Query(string query, int max, uint flags, EverythingResult result)
        {
            Everything_SetSearchW(query);
            Everything_SetMatchPath(false);
            Everything_SetMatchCase(false);
            Everything_SetMatchWholeWord(false);
            Everything_SetRegex(false);
            Everything_SetOffset(0);
            Everything_SetMax((uint)max);
            Everything_SetSort(SortPathAscending);
            Everything_SetRequestFlags(flags);
            if (Everything_QueryW(true))
            {
                return true;
            }
            uint error = Everything_GetLastError();
            AppLog.Warn("EverythingClient", $"Everything の問い合わせに失敗: エラー {error}");
            if (error == ErrorIpc)
            {
                result.Status = EverythingStatus.NotRunning;
                result.Message = "Everything が起動していません";
            }
            else
            {
                result.Status = EverythingStatus.Failed;
                result.Message = $"Everything に問い合わせできません（エラー {error}）";
            }
            return false;
        }

        /// <summary>結果を管理された配列へ写す（SDK の結果は、次の問い合わせで消える）。</summary>
        private static SearchHit[] ReadHits(uint count, IReadOnlyCollection<string> archiveExtensions)
        {
            var hits = new SearchHit[count];
            for (uint i = 0; i < count; i++)
            {
                string name = Marshal.PtrToStringUni(Everything_GetResultFileNameW(i)) ?? "";
                string directory = Marshal.PtrToStringUni(Everything_GetResultPathW(i)) ?? "";
                bool isFolder = Everything_IsFolderResult(i) || Everything_IsVolumeResult(i);
                long size = !isFolder && Everything_GetResultSize(i, out long s) ? s : -1;
                DateTime modified = Everything_GetResultDateModified(i, out long fileTime) && fileTime > 0
                    ? DateTime.FromFileTime(fileTime)
                    : DateTime.MinValue;
                bool isArchive = !isFolder && Contains(archiveExtensions, Path.GetExtension(name).ToLowerInvariant());
                hits[i] = new SearchHit(directory, name, isFolder, size, modified, isArchive);
            }
            return hits;
        }

        private static bool Contains(IReadOnlyCollection<string> list, string value)
        {
            foreach (string item in list)
            {
                if (item == value)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>結果のフルパス。呼び出し側のバッファを使う API（260 文字の制限が付きやすい）は使わず、場所と名前から作る。</summary>
        private static string FullPathOf(uint index)
        {
            string name = Marshal.PtrToStringUni(Everything_GetResultFileNameW(index)) ?? "";
            string directory = Marshal.PtrToStringUni(Everything_GetResultPathW(index)) ?? "";
            return Path.Combine(directory, name);
        }

        // ---- SDK の関数（W 版だけ。文字列は UTF-16） ----

        [DllImport(DllName, CharSet = CharSet.Unicode)] private static extern void Everything_SetSearchW(string search);
        [DllImport(DllName)] private static extern void Everything_SetMatchPath([MarshalAs(UnmanagedType.Bool)] bool enable);
        [DllImport(DllName)] private static extern void Everything_SetMatchCase([MarshalAs(UnmanagedType.Bool)] bool enable);
        [DllImport(DllName)] private static extern void Everything_SetMatchWholeWord([MarshalAs(UnmanagedType.Bool)] bool enable);
        [DllImport(DllName)] private static extern void Everything_SetRegex([MarshalAs(UnmanagedType.Bool)] bool enable);
        [DllImport(DllName)] private static extern void Everything_SetMax(uint max);
        [DllImport(DllName)] private static extern void Everything_SetOffset(uint offset);
        [DllImport(DllName)] private static extern void Everything_SetSort(uint sort);
        [DllImport(DllName)] private static extern void Everything_SetRequestFlags(uint flags);
        [DllImport(DllName)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Everything_QueryW([MarshalAs(UnmanagedType.Bool)] bool wait);
        [DllImport(DllName)] private static extern uint Everything_GetLastError();
        [DllImport(DllName)] private static extern uint Everything_GetNumResults();
        [DllImport(DllName)] private static extern uint Everything_GetTotResults();
        [DllImport(DllName)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Everything_IsDBLoaded();
        [DllImport(DllName)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Everything_IsFolderResult(uint index);
        [DllImport(DllName)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Everything_IsVolumeResult(uint index);
        [DllImport(DllName)] private static extern IntPtr Everything_GetResultFileNameW(uint index);
        [DllImport(DllName)] private static extern IntPtr Everything_GetResultPathW(uint index);
        [DllImport(DllName)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Everything_GetResultSize(uint index, out long size);
        [DllImport(DllName)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Everything_GetResultDateModified(uint index, out long fileTime);
        [DllImport(DllName)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Everything_GetResultDateCreated(uint index, out long fileTime);
    }
}
