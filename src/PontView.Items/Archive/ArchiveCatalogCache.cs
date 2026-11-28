using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// 書庫の目録（ArchiveHelper）を、直近の数書庫まで覚える（LRU）。
    /// 使う前に書庫ファイルの更新日時・サイズを確かめ、変わっていれば読み直す（B36）。
    /// 書庫の中の書庫は、取り出した中身をメモリに持つので、この上限がメモリの上限にもなる。スレッドセーフ。
    /// </summary>
    public sealed class ArchiveCatalogCache
    {
        private sealed class Entry
        {
            public ArchiveHelper Catalog;
            public DateTime Stamp;     // ディスク上の書庫ファイルの更新日時（UTC）
            public long Length;        // 同じくサイズ
        }

        private readonly object _lock = new object();
        private readonly int _capacity;
        private readonly LinkedList<string> _order = new LinkedList<string>();   // 先頭が最近
        private readonly Dictionary<string, (Entry Entry, LinkedListNode<string> Node)> _map =
            new Dictionary<string, (Entry, LinkedListNode<string>)>(StringComparer.OrdinalIgnoreCase);

        public ArchiveCatalogCache(int capacity = 3)
        {
            _capacity = Math.Max(1, capacity);
        }

        /// <summary>
        /// 書庫の目録を得る。覚えていて書庫ファイルが変わっていなければそれを、でなければ読む（呼んだスレッドで読む）。
        /// 読めないとき（壊れた書庫・未対応の形式・無いファイル）は例外を投げる。
        /// </summary>
        public ArchiveHelper Get(ArchiveItem archive, CancellationToken token)
        {
            var file = new FileInfo(archive.DiskPath);
            if (!file.Exists)
            {
                throw new FileNotFoundException("書庫ファイルが見つかりません。", archive.DiskPath);
            }
            DateTime stamp = file.LastWriteTimeUtc;
            long length = file.Length;
            Entry cached = Find(archive.FullPath, stamp, length);
            if (cached != null)
            {
                return cached.Catalog;
            }

            // 目録を読む（7z.dll は ArchiveHelper の中で 1 つずつに絞られる）。ロックの外で読み、ほかの書庫を待たせない
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            ArchiveHelper catalog;
            if (archive.Outer == null)
            {
                catalog = new ArchiveHelper(archive.FullPath);
            }
            else
            {
                ArchiveHelper outer = Get(archive.Outer, token);
                byte[] data = outer.ReadAllBytes(archive.OuterIndex, token);
                token.ThrowIfCancellationRequested();
                catalog = new ArchiveHelper(data, archive.FullPath);
            }
            catalog.OpenFile(archive.FullPath);
            token.ThrowIfCancellationRequested();
            if (PerfProbe.On)
            {
                // 目録の読み込みの時間（T7 の catalog）。書庫の中の書庫は、外の書庫からの取り出しを含む
                var details = new List<(string, object)>(PerfProbe.CatalogDetails(catalog)) { ("bytes", length), ("nested", archive.Outer != null) };
                PerfProbe.Record("catalog", archive.FullPath, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, PerfProbe.Details(details.ToArray()));
            }
            Store(archive.FullPath, new Entry { Catalog = catalog, Stamp = stamp, Length = length });
            return catalog;
        }

        /// <summary>覚えている目録のうち、書庫ファイルの状態が同じものを返し、最近に移す。違えば捨てる。</summary>
        private Entry Find(string key, DateTime stamp, long length)
        {
            lock (_lock)
            {
                if (!_map.TryGetValue(key, out var hit))
                {
                    return null;
                }
                if (hit.Entry.Stamp != stamp || hit.Entry.Length != length)
                {
                    _order.Remove(hit.Node);
                    _map.Remove(key);
                    return null;
                }
                _order.Remove(hit.Node);
                _order.AddFirst(hit.Node);
                return hit.Entry;
            }
        }

        private void Store(string key, Entry entry)
        {
            lock (_lock)
            {
                if (_map.TryGetValue(key, out var old))
                {
                    _order.Remove(old.Node);
                }
                var node = _order.AddFirst(key);
                _map[key] = (entry, node);
                // 上限を超えた分を、古いものから捨てる
                while (_order.Count > _capacity)
                {
                    string last = _order.Last.Value;
                    _order.RemoveLast();
                    _map.Remove(last);
                }
            }
        }

        /// <summary>覚えている目録を全部捨てる（設定の変更・利用者の「最新の情報に更新」）。</summary>
        public void Clear()
        {
            lock (_lock)
            {
                _order.Clear();
                _map.Clear();
            }
        }
    }
}
