using System.Diagnostics;
using System.IO;
using System.Linq;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 名前で検索する（F72）。本棚の登録項目（見つからなくなった項目の今の場所を探す）・フォルダの一覧の項目・ツリーのノード（F77）から、検索（F38）へ渡す。
    /// メニューは FormMain.ShelfMenu.cs（本棚のツリー）・FormMain.ShelfList.cs（本棚の一覧）・FormMain.ListMenu.cs（フォルダの一覧）・FormMain.TreeMenu.cs（フォルダのツリー）。
    /// </summary>
    public partial class FormMain
    {
        private bool _settingShelfSearch;   // 検索の条件を入れている最中（条件の変更による自動検索をしない）

        /// <summary>本棚の登録項目の名前で検索する。有るか分からないので、書庫の拡張子なら書庫、ほかはフォルダとして扱う。</summary>
        private void CmdSearchShelfEntry(ShelfEntry entry)
        {
            if (entry == null)
            {
                return;
            }
            string name = ShelfEntry.DefaultName(entry.Path ?? "");
            bool archive = _items.IsArchiveName(name);
            Debug.WriteLine($"[F72] 本棚の項目を名前で検索: {entry.Path}");
            SearchByName(SearchNameOf(name, archive), archive ? ViewItemKind.Archive : ViewItemKind.Folder);
        }

        /// <summary>フォルダの一覧で 1 つ選んでいる項目の名前で検索する（F72 の追記）。ファイル（画像・書庫）は拡張子を除く。</summary>
        private void CmdSearchListItem()
        {
            ViewItem item = SearchableListItem();
            if (item == null)
            {
                return;
            }
            Debug.WriteLine($"[F72] 一覧の項目を名前で検索: {item.FullPath}");
            SearchByName(SearchNameOf(item.Name, item.Kind != ViewItemKind.Folder), item.Kind);
        }

        /// <summary>ツリーのノード（フォルダのツリー・本棚のツリーの下の階層）の名前で検索する（F77）。書庫は拡張子を除く。</summary>
        private void CmdSearchTreeItem(ViewItem item)
        {
            string name = TreeSearchName(item);
            if (name == null)
            {
                return;
            }
            Debug.WriteLine($"[F77] ツリーの項目を名前で検索: {item.FullPath}");
            SearchByName(SearchNameOf(name, item.Kind == ViewItemKind.Archive), item.Kind);
        }

        /// <summary>
        /// ツリーのノードの、ディスクの上の名前（表示名ではない。「デスクトップ」は "Desktop"）。
        /// 名前で探せないノード（書庫の中・シェルの最上位・ドライブや共有の根）は null。
        /// </summary>
        internal static string TreeSearchName(ViewItem item)
        {
            if (item == null || item.IsInArchive || (item.Kind != ViewItemKind.Folder && item.Kind != ViewItemKind.Archive))
            {
                return null;
            }
            string path = (item.FullPath ?? "").TrimEnd('\\', '/');
            string root = (Path.GetPathRoot(path) ?? "").TrimEnd('\\', '/');
            if (path.Length == 0 || string.Equals(path, root, System.StringComparison.OrdinalIgnoreCase))
            {
                return null;   // "D:\"・"\\server\share" など
            }
            string name = Path.GetFileName(path);
            return name.Length > 0 ? name : null;
        }

        /// <summary>名前で検索できる、一覧で 1 つだけ選んでいる項目（フォルダ・書庫・ファイル。書庫の中・シェルの最上位は除く）。無ければ null。</summary>
        private ViewItem SearchableListItem()
        {
            var selected = SelectedListItems().Take(2).ToList();
            if (selected.Count != 1 || selected[0].IsInArchive)
            {
                return null;
            }
            ViewItemKind kind = selected[0].Kind;
            return kind == ViewItemKind.Folder || kind == ViewItemKind.Archive || kind == ViewItemKind.File ? selected[0] : null;
        }

        /// <summary>
        /// 検索表示へ切り替え（右に置いていれば右ペインの検索）、名前を入れ、範囲を「すべて」・対象に項目の種類を入れて、
        /// すぐ 1 回検索する（自動検索の設定に関わらない）。範囲・対象は手で切り替えたときと同じく設定に残る。
        /// </summary>
        private void SearchByName(string name, ViewItemKind kind)
        {
            if (_searchPanel == null || name.Length == 0)
            {
                return;
            }
            SetSearchView();
            _settingShelfSearch = true;
            try
            {
                _searchPanel.UnderLocation = false;   // 元の場所の下にあるとは限らない
                if (kind == ViewItemKind.Archive)
                {
                    _searchPanel.SearchArchives = true;
                }
                else if (kind == ViewItemKind.Folder)
                {
                    _searchPanel.SearchFolders = true;
                }
                else
                {
                    _searchPanel.SearchPictures = true;
                }
                _searchPanel.SetQuery(name);
            }
            finally
            {
                _settingShelfSearch = false;
            }
            _searchPanel.FocusQuery();
            _ = RunSearchAsync();
        }

        /// <summary>
        /// 検索に入れる名前。stripExtension なら拡張子を除く（"b.zip" → "b"）。フォルダは渡す側が false にし、「.」があっても切らない
        /// （"第1.5巻" はそのまま）。拡張子だけの名前（".zip"）は、そのまま。
        /// </summary>
        internal static string SearchNameOf(string name, bool stripExtension)
        {
            name ??= "";
            if (!stripExtension)
            {
                return name;
            }
            string stem = Path.GetFileNameWithoutExtension(name);
            return stem.Length > 0 ? stem : name;
        }
    }
}
