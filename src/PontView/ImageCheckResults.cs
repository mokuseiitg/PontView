using System;
using System.Collections.Generic;

namespace PontView
{
    /// <summary>
    /// 破損と分かった画像の覚え（B16・F8 の D14）。パスに、調べたときのサイズと更新日時を添えて覚え、
    /// 引くときに違えば（ファイルが変わった）忘れる。メモリだけで、ファイルには保存しない（F9。パスを平文で残さない）。
    /// UI スレッドだけで使う。
    /// </summary>
    public sealed class ImageCheckResults
    {
        private sealed class Entry
        {
            public long Size;
            public DateTime? Modified;
            public ImageProblem Problem;
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>覚えている件数。</summary>
        public int Count => _entries.Count;

        /// <summary>覚えが変わる（足す・理由やキーが変わる・忘れる）たびに増える。数え直しの判断に使う（F69）。</summary>
        public int Version { get; private set; }

        /// <summary>
        /// 破損を覚える（None なら忘れる）。新しく覚えた・理由が変わったときだけ true（ログを 1 回にするため）。
        /// </summary>
        /// <param name="path">ファイルのパス。書庫の中の画像は、書庫のパスに続く中のパス（閲覧項目の FullPath）</param>
        /// <param name="size">一覧の行のサイズ（書庫の中の画像は目録のサイズ）。分からなければ -1</param>
        /// <param name="modified">一覧の行の更新日時。分からなければ null</param>
        public bool Set(string path, long size, DateTime? modified, ImageProblem problem)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            if (problem == ImageProblem.None)
            {
                if (_entries.Remove(path))
                {
                    Version++;
                }
                return false;
            }
            bool changed = !_entries.TryGetValue(path, out Entry old) || old.Problem != problem || old.Size != size || old.Modified != modified;
            _entries[path] = new Entry { Size = size, Modified = modified, Problem = problem };
            if (changed)
            {
                Version++;
            }
            return changed;
        }

        /// <summary>
        /// 覚えている破損を引く。サイズか更新日時が覚えたときと違えば、ファイルが変わったので忘れて None を返す。
        /// 一覧の行を作るたびに呼ぶので、辞書を 1 回引くだけにする。
        /// </summary>
        public ImageProblem Get(string path, long size, DateTime? modified)
        {
            if (string.IsNullOrEmpty(path) || !_entries.TryGetValue(path, out Entry entry))
            {
                return ImageProblem.None;
            }
            if (entry.Size != size || entry.Modified != modified)
            {
                _entries.Remove(path);
                Version++;
                return ImageProblem.None;
            }
            return entry.Problem;
        }
    }
}
