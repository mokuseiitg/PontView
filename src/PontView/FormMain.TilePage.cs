using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// タイル表示（F90）の 1 ページを並べて作る（T30）。バイト列は先頭のマスから 1 つずつ読み（今と同じく I/O は 1 本）、
    /// 読めたマスからすぐ、優先度を下げた専用のスレッド（TileDecodeWorkers）でデコードと縮小をする。
    /// 出来たマスは、先頭から順に描く（後のマスが先に出来ても、前のマスが出るまで待つ）。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>原寸に読む今の道（CMYK・GIF・BMP・TIFF・AVIF・アニメ・読み直し）を、同時に 1 本までにする関門（D7）。</summary>
        private static readonly SemaphoreSlim s_tileFullGate = new SemaphoreSlim(1, 1);

        /// <summary>空き実メモリがこれより少なければ、全部の仕事を 1 本ずつにする（D7。T29・F59 と同じ境目）。</summary>
        private const ulong TileLowMemoryBytes = 1UL << 30;

        /// <summary>1 マスの結果（仕事のスレッドで作り、UI のスレッドでマスに入れる）。</summary>
        private sealed class TileCellResult
        {
            public Bitmap Thumb;
            public TileMark Mark;
            public Size Original;
            public bool Failed;
            public string Outcome = "shown";   // 記録の result（shown・cached・failed）
            public Exception Error;            // 読めなかった理由（ログに残す）
            public Exception FastError;        // 縮めながら読めず、今の道で読み直した理由（T28 の D6）
            public string Decoder;
            public double QueueMs = -1;        // 仕事を入れてから始まるまで
            public double DecodeMs = -1;
            public double ShrinkMs = -1;       // 今の道だけ（縮めながら読むときは decode に込み）
        }

        /// <summary>
        /// 1 ページの画像のマスを作って描く。動画は印だけを付けて後回しにし、画像のあとで 1 コマを取り出す（F90 の D6）。
        /// 全部済んだら、次のページのバイト列を先読みする（F90 の D8）。
        /// </summary>
        private async Task LoadTileCellsAsync(List<ListRow> rows, TileCell[] cells, Size cellSize, CancellationToken token)
        {
            long started = Stopwatch.GetTimestamp();
            var videos = new List<int>();
            _tileCacheHits = 0;

            // マスごとの受け口を先に作る（動画・パスの無いマスは null）
            var slots = new TaskCompletionSource<TileCellResult>[rows.Count];
            var timings = new ShowTiming[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                string path = PathOfTag(rows[i].Tag);
                if (path == null)
                {
                    continue;
                }
                if (AppSettings.Instance.IsVideo(path))
                {
                    cells[i].Mark = TileMark.Video;   // 動画の 1 コマは、画像を読み終えたあとで取り出す（FormMain.TileVideo.cs）
                    cells[i].Loading = false;
                    pictureBox1.InvalidateTile(i);
                    videos.Add(i);
                    continue;
                }
                slots[i] = new TaskCompletionSource<TileCellResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            Task reading = ReadTileCellsAsync(rows, slots, timings, cellSize, token);
            bool completed;
            try
            {
                completed = await ShowTileResultsAsync(rows, cells, slots, timings, cellSize, token);
                await reading;
            }
            finally
            {
                // 画像のマスが出そろった: 表示が済むまで次へ送らないモードなら同期で描いてから、送りを受け付ける。動画のマスは
                // 印を出したところで済んだとし、1 コマの取り出しは待たない（F91 の D1・D3）。取りやめ・例外でも、このページの分は消す
                EndTileWaiting(token);
            }
            if (!completed || token.IsCancellationRequested)
            {
                return;
            }
            Debug.WriteLine($"[F90] {rows.Count} 枚を並べた（{TileDecodeWorkers.Count} 本）: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
            await LoadTileVideosAsync(rows, cells, videos, cellSize, token);
            if (!token.IsCancellationRequested)
            {
                RecordTilePage(rows, videos.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);   // 処理時間の記録（T7）
            }
            await PrefetchNextTilePageAsync(token);
        }

        /// <summary>
        /// 先頭のマスから順に縮めた絵のキャッシュを見て、無いマスのバイト列をまとめて読み（同じ書庫なら 1 回開いて続けて取り出す。T33）、
        /// 1 件届くごとにデコードの仕事に入れる（D4）。結果は slots に入れる。取り消されたら、残りの受け口を「取り消し」にして終わる。
        /// </summary>
        private async Task ReadTileCellsAsync(List<ListRow> rows, TaskCompletionSource<TileCellResult>[] slots, ShowTiming[] timings, Size cellSize, CancellationToken token)
        {
            bool lowMemory = IsTileMemoryLow();
            List<int> pending = StartTileCells(rows, slots, timings, cellSize, token);
            if (pending.Count == 0)
            {
                return;
            }

            // バイト列をまとめて読む（I/O は今と同じく 1 本。届くのは背景のスレッドから。T33）
            var sources = new List<ImageSource>();
            var names = new string[pending.Count];
            var stats = new List<LoadStats>();
            for (int k = 0; k < pending.Count; k++)
            {
                ListRow row = rows[pending[k]];
                string path = PathOfTag(row.Tag);
                sources.Add(row.Tag is ArchiveEntryItem entry ? ImageSource.FromEntry(entry) : ImageSource.FromFile(path));
                names[k] = row.Tag is ArchiveEntryItem named ? named.Name : path;   // 拡張子で読み方を決める（B25）
                stats.Add(timings[pending[k]]?.Bytes);
            }
            var delivered = new bool[pending.Count];
            try
            {
                await _imageLoad.GetManyAsync(sources, (k, bytes, error) =>
                {
                    delivered[k] = true;
                    TaskCompletionSource<TileCellResult> slot = slots[pending[k]];
                    if (error != null)
                    {
                        slot.TrySetResult(new TileCellResult { Failed = true, Outcome = "failed", Error = error });
                        return;
                    }
                    byte[] data = bytes.Data;
                    string name = names[k];
                    timings[pending[k]]?.BeginDecode(data, false);
                    long enqueued = Stopwatch.GetTimestamp();
                    Task<TileCellResult> job = TileDecodeWorkers.Run(() => DecodeTileJob(data, name, cellSize, lowMemory, enqueued), token);
                    _ = job.ContinueWith(t => CompleteTileSlot(slot, t), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }, token, "tile", stats);
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.TileLoad", "タイルのバイト列をまとめて読めない", ex);   // 下で、届かなかったマスを取り消しにする
            }

            // 届かなかったマス（取り消された・読む前に止まった）は「取り消し」にする
            for (int k = 0; k < pending.Count; k++)
            {
                if (!delivered[k])
                {
                    slots[pending[k]].TrySetCanceled();
                }
            }
        }

        /// <summary>
        /// 先頭のマスから順に、記録を始め、縮めた絵のキャッシュに当たったマスは結果にする（読み込みもデコードもしない）。
        /// バイト列を読むマスの番号を返す。取り消されていたら、受け口を「取り消し」にする。
        /// </summary>
        private List<int> StartTileCells(List<ListRow> rows, TaskCompletionSource<TileCellResult>[] slots, ShowTiming[] timings, Size cellSize, CancellationToken token)
        {
            var pending = new List<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                TaskCompletionSource<TileCellResult> slot = slots[i];
                if (slot == null)
                {
                    continue;
                }
                if (token.IsCancellationRequested)
                {
                    slot.TrySetCanceled();
                    continue;
                }
                ListRow row = rows[i];
                string path = PathOfTag(row.Tag);
                ShowTiming timing = ShowTiming.Begin(path, row.Tag, Stopwatch.GetTimestamp());   // 1 マスの内訳（処理時間の記録。T7 の tile-cell）
                timings[i] = timing;
                timing?.Note("cell", $"{cellSize.Width}x{cellSize.Height}");
                if (timing != null)
                {
                    timing.Bytes.Role = "tile";
                }

                // 縮めた絵のキャッシュに当たれば、読み込みもデコードもしない
                Bitmap cached = _tileCache.TryGetCopy(TileCache.KeyOf(path, row.Modified, row.Size, cellSize), out TileMark cachedMark, out Size cachedOriginal);
                if (cached != null)
                {
                    _tileCacheHits++;
                    slot.TrySetResult(new TileCellResult { Thumb = cached, Mark = cachedMark, Original = cachedOriginal, Outcome = "cached" });
                    continue;
                }
                pending.Add(i);
            }
            return pending;
        }

        /// <summary>仕事の結果を受け口へ渡す（取り消されたら「取り消し」）。</summary>
        private static void CompleteTileSlot(TaskCompletionSource<TileCellResult> slot, Task<TileCellResult> job)
        {
            if (job.IsCanceled)
            {
                slot.TrySetCanceled();
            }
            else if (job.IsFaulted)
            {
                slot.TrySetResult(new TileCellResult { Failed = true, Outcome = "failed", Error = job.Exception?.GetBaseException() });
            }
            else
            {
                slot.TrySetResult(job.Result);
            }
        }

        /// <summary>
        /// マスの結果を先頭から順に待ち、マスに入れて描く（D5）。全部描けたら true。
        /// 取り消されたら、まだ描いていないマスの絵は、出来たときに捨てる。
        /// </summary>
        private async Task<bool> ShowTileResultsAsync(List<ListRow> rows, TileCell[] cells, TaskCompletionSource<TileCellResult>[] slots, ShowTiming[] timings, Size cellSize, CancellationToken token)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null)
                {
                    continue;
                }
                TileCellResult result;
                try
                {
                    result = await slots[i].Task;
                }
                catch (OperationCanceledException)
                {
                    result = null;
                }
                if (result == null || token.IsCancellationRequested || IsDisposed)
                {
                    DiscardTileResults(slots, timings, i, result);
                    return false;
                }
                ApplyTileResult(i, rows[i], cells[i], result, timings[i], cellSize);
            }
            return true;
        }

        /// <summary>マス i の結果をマスに入れ、縮めた絵のキャッシュに覚え、描き直す。ログと記録も書く。</summary>
        private void ApplyTileResult(int i, ListRow row, TileCell cell, TileCellResult result, ShowTiming timing, Size cellSize)
        {
            string path = PathOfTag(row.Tag);
            if (result.Error != null)
            {
                AppLog.Warn("FormMain.TileLoad", $"タイルの画像を読めません: {path}", result.Error);
            }
            else if (result.FastError != null && result.Thumb != null)
            {
                AppLog.Warn("FormMain.TileLoad", $"[T28] タイルのマスを縮めながら読めないので、原寸から作った: {path}", result.FastError);
            }
            if (result.Thumb != null && result.Outcome == "shown")
            {
                _tileCache.Add(TileCache.KeyOf(path, row.Modified, row.Size, cellSize), result.Thumb, result.Mark, result.Original);
            }
            if (result.Thumb != null || result.Failed)
            {
                cell.Thumb?.Dispose();   // 大きさを変えたときに残しておいた前の絵
                cell.Thumb = result.Thumb;
            }
            cell.Mark = result.Mark;
            cell.Original = result.Original;
            cell.Failed = result.Failed;
            cell.Loading = false;
            pictureBox1.InvalidateTile(i);
            NoteTileTiming(timing, result);
            _ = timing?.FinishAsync(result.Outcome, "tile-cell");
        }

        /// <summary>1 マスの内訳を記録に書く（T7 の tile-cell。T30 で queue・workers を足した）。</summary>
        private static void NoteTileTiming(ShowTiming timing, TileCellResult result)
        {
            if (timing == null || result.Outcome == "cached")
            {
                return;
            }
            if (result.QueueMs >= 0)
            {
                timing.Note("queue", result.QueueMs);
                timing.Note("workers", TileDecodeWorkers.Count);
            }
            if (result.DecodeMs >= 0)
            {
                timing.Note("decode", result.DecodeMs);
                timing.Note("decoder", result.Decoder);
            }
            if (result.ShrinkMs >= 0)
            {
                timing.Note("shrink", result.ShrinkMs);
            }
            if (result.Original != Size.Empty)
            {
                timing.Note("px", $"{result.Original.Width}x{result.Original.Height}");
            }
        }

        /// <summary>取りやめたページの、まだ描いていないマスの絵を捨てる（出来上がってくるものは、出来たときに）。記録は「取り消し」。</summary>
        private static void DiscardTileResults(TaskCompletionSource<TileCellResult>[] slots, ShowTiming[] timings, int from, TileCellResult current)
        {
            current?.Thumb?.Dispose();
            _ = timings[from]?.FinishAsync("cancel", "tile-cell");
            for (int j = from + 1; j < slots.Length; j++)
            {
                if (slots[j] == null)
                {
                    continue;
                }
                ShowTiming timing = timings[j];
                slots[j].Task.ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion)
                    {
                        t.Result.Thumb?.Dispose();
                    }
                    _ = timing?.FinishAsync("cancel", "tile-cell");
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        /// <summary>
        /// 1 マスを作る仕事（タイルのスレッドで動く）。JPEG・PNG・WebP は縮めながら読み（T28）、対象外か読めなければ、
        /// 原寸に読んでから縮める（今の道。同時に 1 本まで）。lowMemory なら仕事全体を 1 本ずつにする。例外は結果に入れて返す。
        /// </summary>
        private static TileCellResult DecodeTileJob(byte[] data, string name, Size cellSize, bool lowMemory, long enqueued)
        {
            var result = new TileCellResult { QueueMs = Stopwatch.GetElapsedTime(enqueued).TotalMilliseconds };
            if (lowMemory)
            {
                s_tileFullGate.Wait();
            }
            try
            {
                long started = Stopwatch.GetTimestamp();
                (Bitmap thumb, Size original, string decoder, Exception error) = DecodeTileFast(data, cellSize);
                if (thumb != null)
                {
                    result.Thumb = thumb;
                    result.Original = original;
                    result.Decoder = decoder;
                    result.DecodeMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    return result;
                }
                result.FastError = error;
                if (!lowMemory)
                {
                    s_tileFullGate.Wait();
                }
                try
                {
                    DecodeTileFull(result, data, name, cellSize);
                }
                finally
                {
                    if (!lowMemory)
                    {
                        s_tileFullGate.Release();
                    }
                }
                return result;
            }
            catch (Exception ex)
            {
                result.Thumb?.Dispose();
                return new TileCellResult { Failed = true, Outcome = "failed", Error = ex, QueueMs = result.QueueMs };
            }
            finally
            {
                if (lowMemory)
                {
                    s_tileFullGate.Release();
                }
            }
        }

        /// <summary>今の道: 原寸に読んで縮める。アニメ画像は 1 枚目を使い、印を付ける。表示するものが無ければ失敗にする。</summary>
        private static void DecodeTileFull(TileCellResult result, byte[] data, string name, Size cellSize)
        {
            long started = Stopwatch.GetTimestamp();
            using (LoadedPicture picture = PictureLoader.Decode(data, name))
            {
                result.DecodeMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                string decoder = picture.Decoder;
                if (result.FastError != null && decoder != null && !decoder.EndsWith("-retry", StringComparison.Ordinal))
                {
                    decoder += "-retry";   // 縮めながら読めず、読み直した（T28 の D9）
                }
                result.Decoder = decoder;
                Image image = picture.Animation?.CurrentFrame ?? picture.Image;
                if (image == null)
                {
                    result.Failed = true;   // 知らせだけのもの（コーデックが無いなど）
                    result.Outcome = "failed";
                    return;
                }
                result.Mark = picture.Animation != null ? TileMark.Animation : TileMark.None;
                long shrinkStarted = Stopwatch.GetTimestamp();
                result.Thumb = ShrinkToCell(image, cellSize);
                result.ShrinkMs = Stopwatch.GetElapsedTime(shrinkStarted).TotalMilliseconds;
                result.Original = image.Size;
            }
        }

        /// <summary>空き実メモリが 1 GB を切っているか（取れなければ false）。</summary>
        private static bool IsTileMemoryLow()
        {
            ulong available = ArchiveVideoLoader.AvailablePhysicalMemory();
            return available > 0 && available < TileLowMemoryBytes;
        }
    }
}
