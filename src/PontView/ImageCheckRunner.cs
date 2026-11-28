using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PontView
{
    /// <summary>まとめてのチェック（F8）の 1 枚。キー（Path・Size・Modified）は一覧の行と同じ値にする（D14）。</summary>
    public sealed class ImageCheckTarget
    {
        public string Path;                        // 閲覧項目の FullPath（覚えのキー）
        public string Name;                        // ダイアログに出す名前（書庫の中は中のパス）
        public object Item;                        // 今の一覧の行の Tag（ダブルクリックで選ぶ）。一覧に無ければ null
        public long Size;
        public DateTime? Modified;
        public Func<CancellationToken, byte[]> Read;   // バイト列を読む（背景で呼ぶ）。取り消されたら null
    }

    /// <summary>まとめてのチェックで見つかった破損。</summary>
    public sealed class ImageCheckFinding
    {
        public ImageCheckTarget Target;
        public ImageProblem Problem;
    }

    /// <summary>まとめてのチェックの結果。</summary>
    public sealed class ImageCheckSummary
    {
        public int Checked;          // 調べた枚数
        public int Total;            // 対象の枚数
        public int Unchecked;        // 調べられなかった枚数（読めない・OS のコーデックが無い）
        public bool Cancelled;
        public TimeSpan Elapsed;
        public readonly List<ImageCheckFinding> Findings = new List<ImageCheckFinding>();
    }

    /// <summary>
    /// 画像をまとめて調べる（F8）。HDD を前提に、1 枚ずつ順に読み、途切れの判定（ImageIntegrity）と、
    /// 表示と同じ経路でのデコードを試す（D10。デコードした画像はすぐ捨てる）。ループは UI スレッドで回し、
    /// 読み込みとデコードは背景で行う。表示中の画像を読み込んでいる間は待つ（D11）。
    /// </summary>
    public static class ImageCheckRunner
    {
        private const int WaitPollMs = 50;

        /// <summary>
        /// 対象を順に調べる。取り消されたら、そこまでの結果を返す（Cancelled = true）。
        /// </summary>
        /// <param name="mustWait">true の間は次の 1 枚に進まない（表示中の画像の読み込み中）</param>
        /// <param name="progress">調べ終えた枚数と、今の対象（UI スレッドで呼ぶ）</param>
        /// <param name="found">破損を見つけたとき（UI スレッドで呼ぶ）</param>
        public static async Task<ImageCheckSummary> RunAsync(IReadOnlyList<ImageCheckTarget> targets, Func<bool> mustWait,
            Action<int, ImageCheckTarget> progress, Action<ImageCheckFinding> found, CancellationToken token)
        {
            var summary = new ImageCheckSummary { Total = targets.Count };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                foreach (ImageCheckTarget target in targets)
                {
                    while (mustWait())
                    {
                        await Task.Delay(WaitPollMs, token);
                    }
                    progress(summary.Checked, target);
                    ImageProblem? problem = await Task.Run(() => CheckOne(target, token), token);
                    token.ThrowIfCancellationRequested();
                    summary.Checked++;
                    if (problem == null)
                    {
                        summary.Unchecked++;
                    }
                    else if (problem != ImageProblem.None)
                    {
                        var finding = new ImageCheckFinding { Target = target, Problem = problem.Value };
                        summary.Findings.Add(finding);
                        found(finding);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                summary.Cancelled = true;
            }
            summary.Elapsed = watch.Elapsed;
            return summary;
        }

        /// <summary>
        /// 1 枚を読んで調べる。調べられなかった（読めない・OS のコーデックが無い）ときは null。
        /// 途中で切れていて、しかもデコードできないときは、分かりやすい「途中で切れている」にする。
        /// </summary>
        private static ImageProblem? CheckOne(ImageCheckTarget target, CancellationToken token)
        {
            byte[] bytes;
            try
            {
                bytes = target.Read(token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 読めない（ファイルが無い・ロック・書庫の取り出しの失敗・大きすぎる）は、破損とは言えないので「調べられなかった」にする
                AppLog.Warn("ImageCheckRunner", $"破損のチェックで読めません: {target.Path}", ex);
                return null;
            }
            token.ThrowIfCancellationRequested();
            if (bytes == null)
            {
                throw new OperationCanceledException(token);   // 読み込み関数が取り消しで null を返した
            }

            ImageProblem truncated = ImageIntegrity.Check(bytes);
            try
            {
                using (LoadedPicture picture = PictureLoader.Decode(bytes, target.Name))
                {
                    if (picture?.Message != null)
                    {
                        return truncated == ImageProblem.None ? null : truncated;   // OS のコーデックが無い（WIC の形式）
                    }
                }
            }
            catch (Exception ex)
            {
                // GDI+ は壊れた画像を OutOfMemoryException・ArgumentException で知らせるので、例外はすべて「デコードできない」にする
                System.Diagnostics.Debug.WriteLine($"[F8] デコードできない: {target.Name}（{ex.GetType().Name}: {ex.Message}）");
                return truncated == ImageProblem.None ? ImageProblem.Undecodable : truncated;
            }
            return truncated;
        }
    }
}
