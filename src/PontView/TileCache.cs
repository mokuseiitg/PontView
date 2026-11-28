using System;
using System.Collections.Generic;
using System.Drawing;

namespace PontView
{
    /// <summary>
    /// タイル表示（F90）の縮めた絵のメモリのキャッシュ。上限を超えたら使われていない順に捨てる。ディスクには置かない（F9）。
    /// キーには元のファイルの更新日時とサイズ、マスの大きさを含めるので、外で書き換えられたものや大きさの違うものは当たらない。
    /// 絵の持ち主はこのキャッシュ。取り出すときは写しを返す（表示中に捨てても、マスの絵は消えない）。
    /// </summary>
    internal sealed class TileCache
    {
        private sealed class Entry
        {
            public string Key;
            public Bitmap Bitmap;
            public TileMark Mark;
            public Size Original;
            public long Bytes;
        }

        private readonly long _limitBytes;
        private readonly LinkedList<Entry> _order = new LinkedList<Entry>();   // 先頭ほど新しい
        private readonly Dictionary<string, LinkedListNode<Entry>> _map = new Dictionary<string, LinkedListNode<Entry>>(StringComparer.OrdinalIgnoreCase);
        private long _bytes;

        public TileCache(long limitBytes)
        {
            _limitBytes = limitBytes;
        }

        /// <summary>キャッシュのキー。場所・更新日時・サイズ・マスの大きさ。</summary>
        public static string KeyOf(string path, DateTime? modified, long size, Size cell)
        {
            return $"{path}|{modified?.Ticks ?? 0}|{size}|{cell.Width}x{cell.Height}";
        }

        /// <summary>あれば写しを返し、使った印に先頭へ移す。無ければ null。</summary>
        public Bitmap TryGetCopy(string key, out TileMark mark, out Size original)
        {
            mark = TileMark.None;
            original = Size.Empty;
            if (!_map.TryGetValue(key, out LinkedListNode<Entry> node))
            {
                return null;
            }
            _order.Remove(node);
            _order.AddFirst(node);
            mark = node.Value.Mark;
            original = node.Value.Original;
            return new Bitmap(node.Value.Bitmap);
        }

        /// <summary>写しを覚える（渡した絵の持ち主は呼び出し側のまま）。上限を超えたら古い順に捨てる。</summary>
        public void Add(string key, Bitmap bitmap, TileMark mark, Size original)
        {
            Remove(key);
            var entry = new Entry { Key = key, Bitmap = new Bitmap(bitmap), Mark = mark, Original = original, Bytes = (long)bitmap.Width * bitmap.Height * 4 };
            _map[key] = _order.AddFirst(entry);
            _bytes += entry.Bytes;
            while (_bytes > _limitBytes && _order.Count > 1)
            {
                Remove(_order.Last.Value.Key);
            }
        }

        /// <summary>全部捨てる。</summary>
        public void Clear()
        {
            foreach (Entry entry in _order)
            {
                entry.Bitmap.Dispose();
            }
            _order.Clear();
            _map.Clear();
            _bytes = 0;
        }

        private void Remove(string key)
        {
            if (_map.TryGetValue(key, out LinkedListNode<Entry> node))
            {
                _order.Remove(node);
                _map.Remove(key);
                _bytes -= node.Value.Bytes;
                node.Value.Bitmap.Dispose();
            }
        }
    }
}
