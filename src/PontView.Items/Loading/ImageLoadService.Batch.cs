using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// 数件をまとめて読む（タイルの 1 ページ。T33）。同じ非ソリッドの書庫の項目は、書庫を 1 回開いて続けて取り出し、
    /// 1 件取り出すごとにすぐ知らせる（最初のマスを、全部を取り出し終えるまで待たせない）。読み込みの番は表示の側で取る。
    /// </summary>
    public sealed partial class ImageLoadService
    {
        /// <summary>読む 1 件（sources の番号・出どころ・キャッシュのキー）。</summary>
        private readonly struct BatchItem
        {
            public BatchItem(int index, ImageSource source, ImageKey key)
            {
                Index = index;
                Source = source;
                Key = key;
            }

            public int Index { get; }
            public ImageSource Source { get; }
            public ImageKey Key { get; }
        }

        /// <summary>
        /// sources の順にバイト列を読み、1 件ごとに received(番号, バイト列, null) で知らせる。キャッシュにあるものはすぐ知らせ、
        /// 無いもののうち同じ非ソリッドの書庫の項目はまとめて取り出す。書庫の外のファイル・ソリッドの書庫は 1 件ずつ読む。
        /// 読めなかったものは received(番号, null, 例外)。取り消されたら、残りは知らせずに終える。
        /// received は背景のスレッド（書庫の取り出しの中を含む）から呼ぶので、短く済ませる。読んだものはキャッシュへ入れる。
        /// </summary>
        /// <param name="role">処理時間の記録の read の role（tile・tile-ahead）</param>
        /// <param name="stats">渡せば、番号ごとに読み込みの内訳を入れる（要素が null のものは入れない。T7）</param>
        public Task GetManyAsync(IReadOnlyList<ImageSource> sources, Action<int, ImageBytes, Exception> received, CancellationToken token,
            string role, IReadOnlyList<LoadStats> stats = null)
        {
            return Task.Run(async () =>
            {
                try
                {
                    await GetManyCoreAsync(sources, received, token, role, stats).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // 取り消された（キャッシュ・目録を見る途中で）。残りは知らせない
                }
            });
        }

        private async Task GetManyCoreAsync(IReadOnlyList<ImageSource> sources, Action<int, ImageBytes, Exception> received, CancellationToken token,
            string role, IReadOnlyList<LoadStats> stats)
        {
            RefreshBudget(false);
            ArchiveEntryReader archiveReader = _readers.OfType<ArchiveEntryReader>().FirstOrDefault();

            // キャッシュに当たったものはすぐ知らせ、残りを「同じ書庫のまとまり」と「1 件ずつ」に分ける（並びは最初の番号の順）
            var units = new List<List<BatchItem>>();
            var groupOf = new Dictionary<ArchiveItem, List<BatchItem>>();
            for (int i = 0; i < sources.Count; i++)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
                ImageSource source = sources[i];
                ImageKey key = ReaderOf(source).KeyOf(source);
                ImageBytes hit = await _cache.TryGetAsync(key, token).ConfigureAwait(false);
                if (hit != null)
                {
                    LoadStats hitStats = StatsAt(stats, i);
                    if (hitStats != null)
                    {
                        hitStats.CacheHit = true;
                        hitStats.Bytes = hit.Length;
                    }
                    received(i, hit, null);
                    continue;
                }
                var item = new BatchItem(i, source, key);
                if (source.Entry != null && archiveReader != null && !await archiveReader.IsSolidAsync(source.Entry, token).ConfigureAwait(false))
                {
                    if (!groupOf.TryGetValue(source.Entry.Archive, out List<BatchItem> group))
                    {
                        group = new List<BatchItem>();
                        groupOf[source.Entry.Archive] = group;
                        units.Add(group);
                    }
                    group.Add(item);
                }
                else
                {
                    units.Add(new List<BatchItem> { item });
                }
            }

            // まとまりごとに読む（2 件以上の書庫はまとめて、ほかは 1 件ずつ）
            foreach (List<BatchItem> unit in units)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
                if (unit.Count >= 2)
                {
                    await ReadArchiveBatchAsync(archiveReader, unit, received, token, role, stats).ConfigureAwait(false);
                }
                else
                {
                    await ReadOneAsync(unit[0], received, token, role, stats).ConfigureAwait(false);
                }
            }
        }

        /// <summary>1 件を今までと同じ道（GetCoreAsync）で読んで知らせる。</summary>
        private async Task ReadOneAsync(BatchItem item, Action<int, ImageBytes, Exception> received, CancellationToken token, string role,
            IReadOnlyList<LoadStats> stats)
        {
            try
            {
                ImageBytes bytes = await GetCoreAsync(item.Source, null, token, false, StatsAt(stats, item.Index) ?? new LoadStats { Role = role }).ConfigureAwait(false);
                if (bytes != null)
                {
                    received(item.Index, bytes, null);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // 取り消された（知らせない）
            }
            catch (Exception ex)
            {
                received(item.Index, null, ex);
            }
        }

        /// <summary>
        /// 同じ書庫の数件を、読み込みの番を 1 回取って、書庫を 1 回開いて続けて取り出す。1 件ごとに知らせ、終わったらキャッシュへ入れる。
        /// 取り出せなかったもの（無い・大きすぎる・失敗）は、1 件ずつ読み直して理由を知らせる。
        /// </summary>
        private async Task ReadArchiveBatchAsync(ArchiveEntryReader reader, List<BatchItem> items, Action<int, ImageBytes, Exception> received,
            CancellationToken token, string role, IReadOnlyList<LoadStats> stats)
        {
            long waitStarted = Stopwatch.GetTimestamp();
            if (!await EnterIoAsync(false, token).ConfigureAwait(false))
            {
                return;   // 番を待つ間に取り消された
            }
            double waitMs = Stopwatch.GetElapsedTime(waitStarted).TotalMilliseconds;
            var timings = new Dictionary<int, double>();
            var itemOf = items.ToDictionary(x => x.Source.Entry.EntryIndex);
            var got = new List<(BatchItem Item, ImageBytes Bytes)>();
            try
            {
                await reader.ReadManyAsync(items.Select(x => x.Source.Entry).ToList(), token, timings, (entry, data) =>
                {
                    BatchItem item = itemOf[entry.EntryIndex];
                    var bytes = new ImageBytes(item.Key, data);
                    lock (got)
                    {
                        got.Add((item, bytes));
                    }
                    LoadStats itemStats = StatsAt(stats, item.Index);
                    if (itemStats != null)
                    {
                        itemStats.WaitMs = waitMs;
                        itemStats.ReadMs = timings.TryGetValue(entry.EntryIndex, out double ms) ? ms : 0;
                        itemStats.Bytes = data.Length;
                        itemStats.ReadyAt = Stopwatch.GetTimestamp();
                    }
                    received(item.Index, bytes, null);
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // 取り消された: 取り出せた分だけキャッシュへ入れる
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[T33] まとめて取り出せない（1 件ずつ読み直す）: {items[0].Source.Entry.Archive.Name} {ex.GetType().Name}");
            }
            finally
            {
                _io.Release();
            }

            // キャッシュへ入れ、1 件ごとに記録する（T7 の read。batch はまとめた件数）
            foreach ((BatchItem item, ImageBytes bytes) in got)
            {
                await _cache.PutAsync(bytes, CancellationToken.None).ConfigureAwait(false);
                if (PerfProbe.On)
                {
                    double ms = timings.TryGetValue(item.Source.Entry.EntryIndex, out double t) ? t : 0;
                    await RecordReadAsync(item.Source, role, ms, waitMs, bytes.Length, items.Count).ConfigureAwait(false);
                }
            }
            Debug.WriteLine($"[T33] 書庫をまとめて取り出した: {got.Count} / {items.Count} 件（{items[0].Source.Entry.Archive.Name}・{role}）");

            // 取り出せなかったものは 1 件ずつ読み直して、理由を知らせる（取り消されたら知らせない）
            var done = new HashSet<int>(got.Select(g => g.Item.Index));
            foreach (BatchItem item in items)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
                if (!done.Contains(item.Index))
                {
                    await ReadOneAsync(item, received, token, role, stats).ConfigureAwait(false);
                }
            }
        }

        private static LoadStats StatsAt(IReadOnlyList<LoadStats> stats, int index)
        {
            return stats != null && index < stats.Count ? stats[index] : null;
        }
    }
}
