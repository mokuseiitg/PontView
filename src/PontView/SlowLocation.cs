using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PontView
{
    /// <summary>
    /// 存在確認の結果。
    /// </summary>
    public enum ProbeResult
    {
        /// <summary>存在し、一覧できる。</summary>
        Reachable,
        /// <summary>存在しない、または一覧できない。</summary>
        Unreachable,
        /// <summary>制限時間内に応答が無かった。</summary>
        TimedOut,
        /// <summary>キャンセルされた。</summary>
        Canceled
    }

    /// <summary>
    /// 応答が遅くなりうる場所（ネットワーク）の判定と、背景での存在確認（B19）。
    /// 画面は UI スレッドで動くシェルを使うため、ネットワークへの最初の接続待ちを先にここで確認し、
    /// キャンセルできるようにする。UI には依存しない。
    /// </summary>
    public static class SlowLocation
    {
        /// <summary>シェルの「ネットワーク」ノードの解析名の先頭。</summary>
        private const string NetworkNodePrefix = "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}";

        /// <summary>
        /// シェルの「ネットワーク」の名前空間か。「ネットワーク」ノード（配下を含む）または共有（UNC）。
        /// 「ネットワーク」ノードそのものは、コンピュータの探索が UI スレッドを止めるため、起動時には復元しない（B19）。
        /// 共有は、T14 で「ネットワーク」を列挙せずに開けるので、背景で確かめてから復元する（IsUncPath で区別する）。
        /// </summary>
        public static bool IsNetworkNamespace(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            return path.StartsWith(NetworkNodePrefix, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("\\\\", StringComparison.Ordinal);   // \\サーバー\共有、\\?\UNC\…
        }

        /// <summary>共有（UNC: \\サーバー\共有…）か。「ネットワーク」ノード（GUID の解析名）は含まない。</summary>
        public static bool IsUncPath(string path)
        {
            return !string.IsNullOrEmpty(path) && path.StartsWith("\\\\", StringComparison.Ordinal);
        }

        /// <summary>
        /// ネットワークドライブ（マップしたドライブ）か。「ネットワーク」ノードを経由しないので、
        /// 背景で応答を確認してから移動できる。
        /// </summary>
        public static bool IsNetworkDrivePath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length < 2 || path[1] != ':' || !char.IsLetter(path[0]))
            {
                return false;
            }
            try
            {
                // ドライブの種類だけを調べる（共有への接続待ちは起きない）
                return new DriveInfo(path.Substring(0, 1)).DriveType == DriveType.Network;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 場所が存在し一覧できるかを、背景スレッドで確認する。キャンセルまたは制限時間で待つのをやめる。
        /// ブロックする呼び出し自体は中断できないため、待つ側を打ち切る（残った呼び出しの結果は捨てる）。
        /// </summary>
        public static async Task<ProbeResult> ProbeAsync(string path, TimeSpan timeout, CancellationToken token)
        {
            Task<bool> work = Task.Run(() => CanEnumerate(path));
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeoutCts.CancelAfter(timeout);
                Task wait = Task.Delay(Timeout.InfiniteTimeSpan, timeoutCts.Token);
                Task done = await Task.WhenAny(work, wait);
                if (done == work)
                {
                    return await work ? ProbeResult.Reachable : ProbeResult.Unreachable;
                }
                return token.IsCancellationRequested ? ProbeResult.Canceled : ProbeResult.TimedOut;
            }
        }

        /// <summary>
        /// 場所が有るか。フォルダは一覧できるか、ファイル（書庫）は有るかを見る。書庫の中のパス（書庫.zip\フォルダ）は、
        /// パスをさかのぼって書庫ファイルが有れば、有ると見なす（中身は書庫を開くまで分からない。T14）。
        /// </summary>
        private static bool CanEnumerate(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    return true;   // 書庫ファイル（共有・ネットワークドライブの上の zip など）
                }
                if (!Directory.Exists(path))
                {
                    return IsUnderExistingFile(path);
                }
                using (var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator())
                {
                    entries.MoveNext();   // 一覧できるか（中身が空でもよい）
                }
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("SlowLocation", $"場所を確かめられない: {path}", ex);   // 理由を残し、見つからないとして扱う
                return false;
            }
        }

        /// <summary>パスの親をさかのぼり、最初に有るものがファイル（書庫）か。有るのがフォルダなら、その下に無いので false。</summary>
        private static bool IsUnderExistingFile(string path)
        {
            for (string parent = Path.GetDirectoryName(path); !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent))
            {
                if (File.Exists(parent))
                {
                    return true;
                }
                if (Directory.Exists(parent))
                {
                    return false;
                }
            }
            return false;
        }
    }
}
