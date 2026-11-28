using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// 書庫の中の項目の出どころ（T21）。目録（覚えてあるもの）の番号で 1 つ取り出す（今までと同じ。書庫は取り出したら閉じる）。
    /// 先読み（F59）では、非ソリッドの書庫の数枚を 1 回開いてまとめて取り出す。
    /// ソリッドの書庫も今の取り出し方のまま（B52 で別に扱う）。7z.dll は ArchiveHelper のロックで 1 つずつ（B21）。
    /// </summary>
    public sealed class ArchiveEntryReader : IImageReader
    {
        public bool CanRead(ImageSource source) => source.Entry != null;

        public ImageKey KeyOf(ImageSource source) => ImageKey.ForEntry(source.Entry);

        public async Task<byte[]> ReadAsync(ImageSource source, IProgress<ReadProgress> progress, CancellationToken token)
        {
            ArchiveEntryItem entry = source.Entry;
            ArchiveHelper archive = await entry.Archive.GetCatalogAsync(token).ConfigureAwait(false);
            return await Task.Run(() => token.IsCancellationRequested ? null : archive.ReadAllBytes(entry.EntryIndex, token, progress)).ConfigureAwait(false);
        }

        /// <summary>ソリッドの書庫の中か（先読みしない。F59 の D3。B52 で扱う）。目録は覚えてあるものを使う。</summary>
        public async Task<bool> IsSolidAsync(ArchiveEntryItem entry, CancellationToken token)
        {
            ArchiveHelper archive = await entry.Archive.GetCatalogAsync(token).ConfigureAwait(false);
            return archive.IsSolid;
        }

        /// <summary>
        /// 同じ書庫の中の数枚を、書庫を 1 回開いてまとめて取り出す（先読み。F59 の D3）。取り出せた分だけを返す。
        /// entries はすべて同じ書庫（同じ ArchiveItem）の中のもの。
        /// </summary>
        /// <param name="timings">渡せば、項目の番号ごとの取り出しの時間（ms）を入れる（T7）</param>
        /// <param name="received">渡せば、1 件取り出すごとに（項目, 中身）で呼ぶ（背景のスレッド。T33）</param>
        public async Task<Dictionary<ArchiveEntryItem, byte[]>> ReadManyAsync(IReadOnlyList<ArchiveEntryItem> entries, CancellationToken token,
            IDictionary<int, double> timings = null, Action<ArchiveEntryItem, byte[]> received = null)
        {
            ArchiveHelper archive = await entries[0].Archive.GetCatalogAsync(token).ConfigureAwait(false);
            Dictionary<int, ArchiveEntryItem> entryOf = received == null ? null : entries.GroupBy(e => e.EntryIndex).ToDictionary(g => g.Key, g => g.First());
            Action<int, byte[]> onEach = received == null ? null : (index, data) => received(entryOf[index], data);
            Dictionary<int, byte[]> byIndex = await Task.Run(() => archive.ReadManyBytes(entries.Select(e => e.EntryIndex).ToList(), token, timings, onEach)).ConfigureAwait(false);
            var result = new Dictionary<ArchiveEntryItem, byte[]>();
            foreach (ArchiveEntryItem entry in entries)
            {
                if (byIndex.TryGetValue(entry.EntryIndex, out byte[] data))
                {
                    result[entry] = data;
                }
            }
            return result;
        }
    }
}
