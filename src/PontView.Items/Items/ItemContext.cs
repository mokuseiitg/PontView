using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PontView.Items
{
    /// <summary>
    /// 閲覧項目が共有する設定と部品。アプリに 1 つ作り、項目を作るときに渡す。
    /// 書庫の拡張子の判定・書庫の目録の覚え・シェルの作業スレッド（ふだん用とネットワーク用）を持つ。
    /// </summary>
    public sealed class ItemContext : IDisposable
    {
        private volatile HashSet<string> _archiveExtensions;

        /// <param name="archiveExtensions">書庫として扱う拡張子（".zip" の形。大文字・小文字は区別しない）</param>
        public ItemContext(IEnumerable<string> archiveExtensions)
        {
            SetArchiveExtensions(archiveExtensions);
            Catalogs = new ArchiveCatalogCache();
            Shell = new ShellWorker("ShellWorker");
            NetworkShell = new ShellWorker("ShellWorker.Network");
            Network = new NetworkDiscovery();
        }

        /// <summary>書庫の目録の覚え（直近 3 書庫）。</summary>
        public ArchiveCatalogCache Catalogs { get; }

        /// <summary>シェルの呼び出しを行う背景の STA スレッド（最上位・仮想フォルダ・アイコン）。</summary>
        public ShellWorker Shell { get; }

        /// <summary>
        /// ネットワーク（「ネットワーク」の列挙・サーバーの共有の列挙）用の背景の STA スレッド。
        /// コンピュータの探索は数十秒かかることがあるので、ふだんのシェルの仕事を待たせないよう分ける。
        /// </summary>
        public ShellWorker NetworkShell { get; }

        /// <summary>「ネットワーク」の列挙（コンピュータの探索）。専用のスレッドで行い、途中の頼みは相乗りさせる（T20）。</summary>
        internal NetworkDiscovery Network { get; }

        /// <summary>書庫の拡張子を差し替える（設定の変更）。</summary>
        public void SetArchiveExtensions(IEnumerable<string> extensions)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string e in extensions ?? Enumerable.Empty<string>())
            {
                if (!string.IsNullOrWhiteSpace(e))
                {
                    set.Add(e.StartsWith(".") ? e : "." + e);
                }
            }
            _archiveExtensions = set;
        }

        /// <summary>名前（またはパス）の拡張子が書庫か。シェルには問い合わせない。</summary>
        public bool IsArchiveName(string name)
        {
            string ext = Path.GetExtension(name);
            return ext.Length > 0 && _archiveExtensions.Contains(ext);
        }

        public void Dispose()
        {
            Shell.Dispose();
            NetworkShell.Dispose();
            Network.Close();
        }
    }
}
