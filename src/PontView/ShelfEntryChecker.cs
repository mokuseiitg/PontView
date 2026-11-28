using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PontView
{
    /// <summary>本棚の登録項目の存在確認の結果（F32）。</summary>
    public enum ShelfEntryState
    {
        /// <summary>まだ確かめていない。</summary>
        Unknown,
        /// <summary>フォルダ・ファイルが有る。</summary>
        Exists,
        /// <summary>ドライブ・共有は有るが、フォルダ・ファイルが無い（整理で外す）。</summary>
        Missing,
        /// <summary>ドライブが無い・ネットワークが応答しないため、確かめられない（整理でも外さない）。</summary>
        Unavailable
    }

    /// <summary>
    /// 本棚の登録項目が存在するかを確かめる（背景スレッドから呼ぶ。UI に依存しない）。
    /// ネットワークの場所は制限時間つきで確かめ、応答しなかったドライブ・共有の残りの項目は、待たずに「確かめられない」にする。
    /// </summary>
    public static class ShelfEntryChecker
    {
        /// <summary>ネットワークの場所 1 件の応答を待つ時間。</summary>
        public static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(5);

        /// <summary>パスを順に確かめ、同じ順の結果を返す。キャンセルされたら、残りは Unknown のまま返す。</summary>
        public static ShelfEntryState[] CheckAll(IReadOnlyList<string> paths, CancellationToken token)
        {
            var results = new ShelfEntryState[paths.Count];
            var unavailableRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // 無い・応答しなかったドライブ・共有
            for (int i = 0; i < paths.Count && !token.IsCancellationRequested; i++)
            {
                string path = paths[i];
                string root = GetRoot(path);
                if (root.Length > 0 && unavailableRoots.Contains(root))
                {
                    results[i] = ShelfEntryState.Unavailable;
                    continue;
                }
                results[i] = IsNetwork(path) ? Check(path, NetworkTimeout) : CheckLocal(path, root);
                if (results[i] == ShelfEntryState.Unavailable && root.Length > 0)
                {
                    unavailableRoots.Add(root);
                }
            }
            return results;
        }

        /// <summary>共有（UNC）・ネットワークドライブか。</summary>
        public static bool IsNetwork(string path)
        {
            return SlowLocation.IsNetworkNamespace(path) || SlowLocation.IsNetworkDrivePath(path);
        }

        /// <summary>
        /// 1 件を確かめる。ブロックする確認を別のスレッドで行い、制限時間で待つのをやめる（残った呼び出しの結果は捨てる）。
        /// 背景スレッドから呼ぶ。
        /// </summary>
        public static ShelfEntryState Check(string path, TimeSpan timeout)
        {
            Task<ShelfEntryState> work = Task.Run(() => CheckLocal(path, GetRoot(path)));
            return work.Wait(timeout) ? work.Result : ShelfEntryState.Unavailable;
        }

        private static ShelfEntryState CheckLocal(string path, string root)
        {
            try
            {
                if (Directory.Exists(path) || File.Exists(path))
                {
                    return ShelfEntryState.Exists;
                }
                // ドライブ・共有そのものが無ければ、「無い」とは言えない（外した USB・切れたネットワーク）
                return root.Length == 0 || Directory.Exists(root) ? ShelfEntryState.Missing : ShelfEntryState.Unavailable;
            }
            catch (Exception ex)
            {
                AppLog.Warn("ShelfEntryChecker", $"本棚の項目を確かめられません: {path}", ex);
                return ShelfEntryState.Unavailable;
            }
        }

        /// <summary>ドライブ（"D:\"）または共有（"\\server\share"）。求められないときは空。</summary>
        private static string GetRoot(string path)
        {
            try
            {
                return Path.GetPathRoot(path) ?? "";
            }
            catch (ArgumentException)
            {
                return "";
            }
        }
    }
}
