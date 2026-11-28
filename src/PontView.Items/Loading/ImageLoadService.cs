using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// 画像のバイト列を、キャッシュ → 出どころの順に探して返す（T21）。読んだものはキャッシュへ入れる（大きすぎるものは入れない）。
    /// 読み込み（I/O）は 1 つずつ（HDD。D8）。表示の読み込みを、先読み（F59。ImageLoadService.Prefetch.cs）より先にする。
    /// </summary>
    public sealed partial class ImageLoadService
    {
        private readonly IByteCache _cache;
        private readonly IReadOnlyList<IImageReader> _readers;
        private readonly MemoryBudget _budget;
        private readonly SemaphoreSlim _io = new SemaphoreSlim(1, 1);
        private int _displayWaiting;   // 読み込みを待っている表示の要求の数。0 になるまで先読みは読みに行かない（F59 の D5）

        public ImageLoadService(IByteCache cache, IReadOnlyList<IImageReader> readers, MemoryBudget budget)
        {
            _cache = cache;
            _readers = readers;
            _budget = budget;
            RefreshBudget(true);
        }

        /// <summary>
        /// 画像のバイト列。キャッシュにあればすぐ、無ければ読んでキャッシュへ入れる。取り消されたら null。
        /// 読めないとき（無い・壊れた書庫など）は、出どころの例外をそのまま返す。背景のスレッドで動く。
        /// </summary>
        /// <param name="stats">渡せば、読み込みの内訳を入れる（処理時間の記録。T7）</param>
        public Task<ImageBytes> GetAsync(ImageSource source, IProgress<ReadProgress> progress, CancellationToken token, LoadStats stats = null)
        {
            return Task.Run(async () =>
            {
                ImageBytes bytes = await GetCoreAsync(source, progress, token, false, stats).ConfigureAwait(false);
                if (stats != null)
                {
                    stats.ReadyAt = Stopwatch.GetTimestamp();   // UI のスレッドへ戻るまでの待ちを、記録で見るため（T31）
                }
                return bytes;
            });
        }

        /// <param name="ahead">先読み（表示の要求が待っていれば、それが済むまで読みに行かない。記録は [F59]）</param>
        private async Task<ImageBytes> GetCoreAsync(ImageSource source, IProgress<ReadProgress> progress, CancellationToken token, bool ahead,
            LoadStats stats = null)
        {
            RefreshBudget(false);   // 1 秒に 1 回まで
            IImageReader reader = ReaderOf(source);
            ImageKey key = reader.KeyOf(source);
            ImageBytes hit = await _cache.TryGetAsync(key, token).ConfigureAwait(false);
            if (hit != null)
            {
                Debug.WriteLine($"[{(ahead ? "F59" : "T21")}] 当たり: {key} {MemoryByteCache.Mb(hit.Length)}（使用 {MemoryByteCache.Mb(_cache.Used)}・{_cache.Count} 件）");
                if (stats != null)
                {
                    stats.CacheHit = true;
                    stats.Bytes = hit.Length;
                }
                return hit;
            }

            // 外れ: 出どころから読む（1 つずつ。表示の要求を先に）
            long waitStarted = Stopwatch.GetTimestamp();
            if (!await EnterIoAsync(ahead, token).ConfigureAwait(false))
            {
                return null;   // 待っている間に取り消された
            }
            double waitMs = Stopwatch.GetElapsedTime(waitStarted).TotalMilliseconds;
            byte[] data;
            var watch = Stopwatch.StartNew();
            try
            {
                // 待っている間に、先読み（または表示）が同じものを読み終えていれば、それを使う
                hit = await _cache.TryGetAsync(key, token).ConfigureAwait(false);
                if (hit != null)
                {
                    Debug.WriteLine($"[{(ahead ? "F59" : "T21")}] 当たり（読み込みを待つ間に入った）: {key}");
                    return hit;
                }
                data = await reader.ReadAsync(source, progress, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return null;   // 目録の読み込みの途中で取り消された（失敗ではない）
            }
            finally
            {
                _io.Release();
            }
            if (data == null)
            {
                return null;   // 取り消された
            }
            var bytes = new ImageBytes(key, data);
            if (stats != null)
            {
                stats.WaitMs = waitMs;
                stats.ReadMs = watch.Elapsed.TotalMilliseconds;
                stats.Bytes = data.Length;
            }
            if (PerfProbe.On)
            {
                await RecordReadAsync(source, stats?.Role ?? (ahead ? "ahead" : "show"), watch.Elapsed.TotalMilliseconds, waitMs, data.Length, 1).ConfigureAwait(false);
            }
            bool stored = await _cache.PutAsync(bytes, token).ConfigureAwait(false);   // 取り消されても、読めた中身は入れておく（戻ったときに使える）
            Debug.WriteLine($"[{(ahead ? "F59" : "T21")}] {(ahead ? "先読み" : "外れ")} → 読んだ: {key} {MemoryByteCache.Mb(bytes.Length)} {watch.ElapsedMilliseconds} ms・{(stored ? "入れた" : "入れない")}（使用 {MemoryByteCache.Mb(_cache.Used)}・{_cache.Count} 件）");
            return token.IsCancellationRequested ? null : bytes;
        }

        /// <summary>
        /// 読み込みの番を取る。表示の要求は待っている数を数え、先読みはその数が 0 になるまで待ってから取る（F59 の D5）。
        /// 取れたら true（呼ぶ側が _io を Release する）。取り消されたら false。
        /// </summary>
        private async Task<bool> EnterIoAsync(bool ahead, CancellationToken token)
        {
            try
            {
                if (ahead)
                {
                    await WaitForDisplayAsync(token).ConfigureAwait(false);
                    await _io.WaitAsync(token).ConfigureAwait(false);
                    return true;
                }
                Interlocked.Increment(ref _displayWaiting);
                try
                {
                    await _io.WaitAsync(token).ConfigureAwait(false);
                    return true;
                }
                finally
                {
                    Interlocked.Decrement(ref _displayWaiting);
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        /// <summary>表示の要求が読み込みを待っている間は待つ（先読みの側）。</summary>
        private async Task WaitForDisplayAsync(CancellationToken token)
        {
            while (Volatile.Read(ref _displayWaiting) > 0)
            {
                await Task.Delay(20, token).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 出どころから読んだ 1 件を記録する（T7 の read）。書庫の中なら、書庫の形式・その項目の圧縮の方式なども書く。
        /// 目録は覚えてあるものを使う。記録のための失敗で読み込みを止めない。
        /// </summary>
        internal static async Task RecordReadAsync(ImageSource source, string role, double ms, double waitMs, long bytes, int batch)
        {
            var details = new List<(string, object)> { ("role", role), ("bytes", bytes), ("wait", waitMs), ("batch", batch) };
            try
            {
                if (source.Entry != null)
                {
                    ArchiveHelper catalog = await source.Entry.Archive.GetCatalogAsync(CancellationToken.None).ConfigureAwait(false);
                    details.AddRange(PerfProbe.EntryDetails(catalog, source.Entry.EntryIndex));
                    details.Add(("nested", source.Entry.Archive.Outer != null));
                }
                else
                {
                    details.Add(("arc", "file"));
                }
            }
            catch (Exception ex)
            {
                details.Add(("note", ex.GetType().Name));
            }
            PerfProbe.Record("read", source.Path, ms, PerfProbe.Details(details.ToArray()));
        }

        private IImageReader ReaderOf(ImageSource source)
        {
            foreach (IImageReader reader in _readers)
            {
                if (reader.CanRead(source))
                {
                    return reader;
                }
            }
            throw new InvalidOperationException($"読み込めない場所です: {source.Path}");
        }


        /// <summary>場所（フォルダか書庫ファイル）が外で変わった。その中のものを捨てる（D6）。</summary>
        public void Forget(string location)
        {
            _cache.RemoveUnder(location);
        }

        /// <summary>空き実メモリ・設定から上限を決め直し、下がったらすぐ捨てる（D3）。force でなければ 1 秒に 1 回まで。</summary>
        public void RefreshBudget(bool force)
        {
            if (_budget.Refresh(force))
            {
                _cache.Budget = _budget.ByteCacheLimit;
            }
        }
    }
}
