using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// メモリのバイト列キャッシュ（T21。IByteCache の 1 つ目）。使われていない順（LRU）に捨て、守っている印のあるものは捨てない。
    /// 辞書と連結リストで、出し入れは件数によらず一定の時間。ロック 1 つでスレッドセーフ（D8）。
    /// </summary>
    public sealed class MemoryByteCache : IByteCache
    {
        private readonly object _lock = new object();
        private readonly Dictionary<ImageKey, LinkedListNode<ImageBytes>> _map = new Dictionary<ImageKey, LinkedListNode<ImageBytes>>();
        private readonly LinkedList<ImageBytes> _lru = new LinkedList<ImageBytes>();   // 先頭が最近使ったもの
        private HashSet<ImageKey> _protected = new HashSet<ImageKey>();
        private long _budget = 512L * 1024 * 1024;
        private long _used;

        public long Budget
        {
            get { lock (_lock) { return _budget; } }
            set
            {
                lock (_lock)
                {
                    _budget = value;
                    TrimLocked();
                }
            }
        }

        public long Used
        {
            get { lock (_lock) { return _used; } }
        }

        public int Count
        {
            get { lock (_lock) { return _map.Count; } }
        }

        public ValueTask<ImageBytes> TryGetAsync(ImageKey key, CancellationToken token)
        {
            lock (_lock)
            {
                if (!_map.TryGetValue(key, out LinkedListNode<ImageBytes> node))
                {
                    return new ValueTask<ImageBytes>((ImageBytes)null);
                }
                _lru.Remove(node);
                _lru.AddFirst(node);   // 使ったので最近へ
                return new ValueTask<ImageBytes>(node.Value);
            }
        }

        public ValueTask<bool> PutAsync(ImageBytes bytes, CancellationToken token)
        {
            lock (_lock)
            {
                // 大きすぎるものは入れない（大きな RAW・巨大画像で、ほかを全部追い出さないように。D4）
                if (bytes.Length > _budget / 4)
                {
                    Debug.WriteLine($"[T21] 大きすぎて入れない: {bytes.Key} {Mb(bytes.Length)}（上限 {Mb(_budget)} の 1/4 を超える）");
                    return new ValueTask<bool>(false);
                }
                if (_map.TryGetValue(bytes.Key, out LinkedListNode<ImageBytes> old))
                {
                    _lru.Remove(old);
                    _used -= old.Value.Length;
                }
                _map[bytes.Key] = _lru.AddFirst(bytes);
                _used += bytes.Length;
                TrimLocked();
                return new ValueTask<bool>(_map.ContainsKey(bytes.Key));
            }
        }

        public void Protect(IReadOnlyCollection<ImageKey> keys)
        {
            lock (_lock)
            {
                _protected = new HashSet<ImageKey>(keys);
                TrimLocked();
            }
        }

        public void RemoveUnder(string location)
        {
            lock (_lock)
            {
                int removed = 0;
                LinkedListNode<ImageBytes> node = _lru.First;
                while (node != null)
                {
                    LinkedListNode<ImageBytes> next = node.Next;
                    if (node.Value.Key.IsUnder(location))
                    {
                        RemoveLocked(node);
                        removed++;
                    }
                    node = next;
                }
                if (removed > 0)
                {
                    Debug.WriteLine($"[T21] 外での変更で捨てた: {removed} 件（{location}）。使用 {Mb(_used)}・{_map.Count} 件");
                }
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _map.Clear();
                _lru.Clear();
                _used = 0;
            }
        }

        /// <summary>上限を超えている間、古い方から、守っている印の無いものを捨てる。</summary>
        private void TrimLocked()
        {
            LinkedListNode<ImageBytes> node = _lru.Last;
            while (_used > _budget && node != null)
            {
                LinkedListNode<ImageBytes> previous = node.Previous;
                if (!_protected.Contains(node.Value.Key))
                {
                    Debug.WriteLine($"[T21] 追い出し: {node.Value.Key} {Mb(node.Value.Length)}");
                    RemoveLocked(node);
                }
                node = previous;
            }
        }

        private void RemoveLocked(LinkedListNode<ImageBytes> node)
        {
            _lru.Remove(node);
            _map.Remove(node.Value.Key);
            _used -= node.Value.Length;
        }

        internal static string Mb(long bytes) => $"{bytes / 1024.0 / 1024.0:0.0} MB";
    }
}
