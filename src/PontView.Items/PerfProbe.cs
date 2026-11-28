using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// 部品の中の処理時間の記録の口（T7）。本体が記録を ON にしたときだけ Sink をつなぐ。部品は本体に依存しない。
    /// Sink の引数: 出来事・ID のもとにするパス（本体が伏せる。無ければ null）・時間（ms）・詳細（「名前=値」を「;」でつないだもの）。
    /// </summary>
    public static class PerfProbe
    {
        private static volatile Action<string, string, double, string> _sink;

        /// <summary>記録の受け取り先。null なら記録しない（測りもしない）。</summary>
        public static Action<string, string, double, string> Sink
        {
            get => _sink;
            set => _sink = value;
        }

        /// <summary>記録しているか。測る前にこれを見て、OFF なら何もしない。</summary>
        public static bool On => _sink != null;

        /// <summary>1 行を記録する（OFF なら何もしない）。</summary>
        public static void Record(string eventName, string path, double ms, string details)
        {
            _sink?.Invoke(eventName, path, ms, details);
        }

        /// <summary>詳細の文字列を組み立てる。値の中の区切り（; = タブ 改行）は取り除く。</summary>
        public static string Details(params (string Name, object Value)[] items)
        {
            var sb = new StringBuilder();
            foreach ((string name, object value) in items)
            {
                if (value == null)
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(';');
                }
                sb.Append(name).Append('=').Append(Clean(value));
            }
            return sb.ToString();
        }

        private static string Clean(object value)
        {
            string text = value switch
            {
                bool b => b ? "1" : "0",
                double d => d.ToString("0.#", CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString()
            };
            return new string(text.Where(c => c != ';' && c != '=' && c != '\t' && c != '\r' && c != '\n').ToArray());
        }

        /// <summary>書庫の中の 1 項目の、書庫の形式と圧縮の方式など（T7 の D7）。</summary>
        public static (string Name, object Value)[] EntryDetails(ArchiveHelper catalog, int index)
        {
            ArchiveInfo info = catalog.GetInfo(index);
            return new (string, object)[]
            {
                ("arc", catalog.Format), ("solid", catalog.IsSolid),
                ("method", info?.Method), ("enc", info?.Encrypted), ("size", info?.Size)
            };
        }

        /// <summary>書庫全体の形式・ソリッドか・項目の数・中身の合計・圧縮の方式ごとの項目の数（例 Store:46,Deflate:2）。</summary>
        public static (string Name, object Value)[] CatalogDetails(ArchiveHelper catalog)
        {
            List<ArchiveInfo> files = catalog.GetNonfolders();
            string methods = string.Join(",", files.GroupBy(f => string.IsNullOrEmpty(f.Method) ? "?" : f.Method)
                .OrderByDescending(g => g.Count()).Select(g => $"{g.Key}:{g.Count()}"));
            return new (string, object)[]
            {
                ("arc", catalog.Format), ("solid", catalog.IsSolid), ("files", files.Count),
                ("folders", catalog.GetFolders().Count), ("unpacked", files.Sum(f => (long)f.Size)),
                ("enc", files.Any(f => f.Encrypted)), ("methods", methods)
            };
        }
    }

    /// <summary>1 回のバイト列の読み込みの内訳（T7 の記録用。ImageLoadService が入れる）。</summary>
    public sealed class LoadStats
    {
        public bool CacheHit;      // キャッシュに当たった
        public double WaitMs;      // 読み込みの番（1 つずつ）を待った時間
        public double ReadMs;      // 出どころから読んだ時間（書庫なら取り出し）
        public long Bytes;         // バイト数
        public string Role;        // 記録の read の role（null なら show か ahead。タイル表示は tile・tile-ahead）
        public long ReadyAt;       // バイト列が手に入った時刻（Stopwatch の値。背景のスレッド。T31 の tBytes）
    }
}
