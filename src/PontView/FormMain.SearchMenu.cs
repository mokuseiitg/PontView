using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 検索の結果（F38）の右クリックメニューとキー（F81）。フォルダのツリーと同じ項目をそろえ、削除・名前の変更のあとは、
    /// 検索し直さずに行を直す（Everything の目録が追いつく前に問い合わせると、古い名前が出るため）。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>検索の結果の一覧の右クリック。並びはフォルダのツリーに合わせる（「ファイルの場所を開く」は検索の結果だけ）。</summary>
        private void BuildSearchMenu()
        {
            List<SearchHit> hits = SelectedSearchHits();
            if (hits.Count == 0)
            {
                return;
            }
            SearchHit first = hits[0];
            bool single = hits.Count == 1;
            var openWith = new ToolStripMenuItem("アプリケーションから開く(&A)") { Enabled = single };
            SetupOpenWithMenu(openWith, () => PathItems(first.FullPath));   // FormMain.ShelfMenu.cs
            bool shelfable = hits.All(h => h.IsFolder || h.IsArchive);   // 本棚に登録できるのはフォルダ・書庫だけ（フォルダの一覧と同じ）

            AddItem("開く(&O)", (s, e) => OpenSearchHit(first), single, "Enter");
            AddItem("関連付けで開く(&Q)", (s, e) => ShelfOpenWithAssociation(first.FullPath), single);   // パスから開く（F76）
            AddItem("ファイルの場所を開く(&I)", (s, e) => OpenSearchHitLocation(first), single);
            AddItem("エクスプローラで開く(&L)", (s, e) => ShelfShowInExplorer(first.FullPath), single);   // ファイルは選んだ状態、フォルダはその中（F74）
            _listMenu.Items.Add(openWith);
            AddItem("名前で検索(&S)", (s, e) => CmdSearchHitName(first), single);
            _listMenu.Items.Add(MakeAddToShelfMenu(shelfable ? hits.Select(h => h.FullPath).ToList() : null));
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("切り取り(&T)", (s, e) => CopySearchHits(hits, true), true, "Ctrl+X");
            AddItem("コピー(&C)", (s, e) => CopySearchHits(hits, false), true, "Ctrl+C");
            AddItem("パスをコピー(&H)", (s, e) => CopyPaths(hits.Select(h => h.FullPath)));   // ほかのメニューと同じ引用符つき（F73）
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("削除(&D)", (s, e) => DeleteSearchHits(hits), !_tileMode, DeleteKeyLabel);   // タイル表示の間は灰色（F90）   // F51
            AddItem("名前の変更(&M)", (s, e) => BeginSearchHitRename(), single, "F2");
            AddItem("プロパティ(&R)", (s, e) => SearchHitProperties(first), single);
        }

        /// <summary>選んでいる検索の結果の行の項目。</summary>
        private List<SearchHit> SelectedSearchHits()
        {
            return _searchList.SelectedRows().Select(r => r.Tag as SearchHit).Where(h => h != null).ToList();
        }

        /// <summary>検索の結果の一覧のキー: Del・F2・Ctrl+C・Ctrl+X（フォルダの一覧と同じ）。受けたら true。</summary>
        private bool HandleSearchListKey(KeyEventArgs e)
        {
            List<SearchHit> hits = SelectedSearchHits();
            if (hits.Count == 0)
            {
                return false;
            }
            if (e.KeyCode == Keys.Delete && !e.Control && !e.Alt && DeleteKeyDeletes)   // 設定で切れる（F51）
            {
                DeleteSearchHits(hits);
            }
            else if (e.KeyCode == Keys.F2)
            {
                BeginSearchHitRename();
            }
            else if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.X))
            {
                CopySearchHits(hits, e.KeyCode == Keys.X);
            }
            else
            {
                return false;
            }
            e.Handled = true;
            return true;
        }

        // ---- 名前で検索・プロパティ ----

        /// <summary>選んだ結果の名前で検索し直す（F72 と同じ。フォルダはそのまま、ファイル・書庫は拡張子を除く）。</summary>
        private void CmdSearchHitName(SearchHit hit)
        {
            ViewItemKind kind = hit.IsFolder ? ViewItemKind.Folder : hit.IsArchive ? ViewItemKind.Archive : ViewItemKind.File;
            SearchByName(SearchNameOf(hit.Name, !hit.IsFolder), kind);   // FormMain.ShelfSearch.cs
        }

        private void SearchHitProperties(SearchHit hit)
        {
            if (HitExists(hit))
            {
                TreePropertiesOf(hit.FullPath);
            }
        }

        /// <summary>結果がディスクにあるか。Everything の目録が古く、もう無いものはステータスバーで知らせて false。</summary>
        private bool HitExists(SearchHit hit)
        {
            if (File.Exists(hit.FullPath) || Directory.Exists(hit.FullPath))
            {
                return true;
            }
            _statusLabel.Text = $"見つかりません（移動・削除されたか、検索の目録が古い）: {hit.Name}";
            return false;
        }

        // ---- 切り取り・コピー・削除 ----

        /// <summary>クリップボードへ写す（ディスクに無いものは除いて知らせる）。</summary>
        private void CopySearchHits(List<SearchHit> hits, bool cut)
        {
            List<string> paths = hits.Where(h => File.Exists(h.FullPath) || Directory.Exists(h.FullPath)).Select(h => h.FullPath).ToList();
            if (paths.Count == 0)
            {
                HitExists(hits[0]);   // 理由を出す
                return;
            }
            try
            {
                FileOperations.SetClipboard(paths, cut);
                string skipped = paths.Count < hits.Count ? $"（見つからない {hits.Count - paths.Count} 件は除きました）" : "";
                _statusLabel.Text = (cut ? $"{paths.Count} 件を切り取りました" : $"{paths.Count} 件をコピーしました") + skipped;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.SearchMenu", "クリップボードを使えません", ex);
                _statusLabel.Text = $"クリップボードを使えません: {ex.Message}";
            }
        }

        /// <summary>ごみ箱へ移す（確認してから）。消えたものの行を、検索の結果から外す。</summary>
        private void DeleteSearchHits(List<SearchHit> hits)
        {
            if (RefuseListDeleteInTile())   // タイル表示の間は、結果の一覧から消さない（F90）
            {
                return;
            }
            List<SearchHit> existing = hits.Where(h => File.Exists(h.FullPath) || Directory.Exists(h.FullPath)).ToList();
            if (existing.Count == 0)
            {
                HitExists(hits[0]);
                return;
            }
            string message = existing.Count == 1
                ? $"「{existing[0].Name}」をごみ箱へ移しますか。"
                : $"選択した {existing.Count} 件をごみ箱へ移しますか。";
            if (MessageBox.Show(this, message, "削除の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            try
            {
                FileOperations.Delete(existing.Select(h => h.FullPath).ToList());
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.SearchMenu", "削除できません", ex);
                _statusLabel.Text = $"削除できません: {ex.Message}";
            }
            // ごみ箱へ移せたもの（ディスクから消えたもの）だけ、行を外す
            var changes = new Dictionary<SearchHit, SearchHit>();
            foreach (SearchHit hit in existing.Where(h => !File.Exists(h.FullPath) && !Directory.Exists(h.FullPath)))
            {
                changes[hit] = null;
            }
            if (changes.Count > 0)
            {
                ReplaceSearchHits(changes);
                _statusLabel.Text = $"{changes.Count} 件をごみ箱へ移しました";
            }
        }

        // ---- 名前の変更 ----

        /// <summary>選んでいる 1 つの結果の名前の編集を始める（確定は <see cref="RenameSearchHit"/>）。</summary>
        private void BeginSearchHitRename()
        {
            ListView view = _searchList.View;
            if (view.SelectedIndices.Count == 1 && _searchList.RowAt(view.SelectedIndices[0])?.Tag is SearchHit hit && HitExists(hit))
            {
                view.Items[view.SelectedIndices[0]].BeginEdit();
            }
        }

        /// <summary>名前の編集を始めてよい検索の結果か（ディスクにあり、名前を変えられる項目）。</summary>
        private bool CanRenameSearchHit(SearchHit hit)
        {
            ViewItem item = PathItems(hit.FullPath).FirstOrDefault();
            return item != null && ItemOperations.CanRename(item);
        }

        /// <summary>
        /// 名前の編集を確定した。ディスク上の名前を変え（ItemOperations）、その行の名前・パスを新しいものにする。
        /// 失敗したら理由をステータスバーに出し、編集を取りやめる。
        /// </summary>
        private void RenameSearchHit(SearchHit hit, LabelEditEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Label))
            {
                return;   // 取りやめ（Esc）・何も打たなかった
            }
            e.CancelEdit = true;   // 行は作り直すので、編集の結果をそのまま行に残さない
            ViewItem item = PathItems(hit.FullPath).FirstOrDefault();
            if (item == null)
            {
                HitExists(hit);
                return;
            }
            try
            {
                ViewItem renamed;
                _folderTree.ReleaseWatchersUnder(item.FullPath);   // ツリーが下を見張ったままだと変えられない（B49）
                try
                {
                    renamed = ItemOperations.Rename(item, e.Label);
                }
                finally
                {
                    _folderTree.ResyncWatchers();
                }
                var newHit = new SearchHit(hit.Directory, renamed.Name, hit.IsFolder, hit.Size, hit.Modified, hit.IsArchive) { Created = hit.Created };
                // 編集の通知が終わってから、行を差し替える
                BeginInvoke(new Action(() => ReplaceSearchHits(new Dictionary<SearchHit, SearchHit> { [hit] = newHit })));
                _statusLabel.Text = $"名前を変えました: {renamed.Name}";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                AppLog.Warn("FormMain.SearchMenu", $"名前を変えられません: {hit.FullPath}", ex);
                System.Media.SystemSounds.Beep.Play();
                _statusLabel.Text = $"名前を変えられません: {ex.Message}";
            }
        }

        // ---- 行の直し ----

        /// <summary>検索の結果の項目を差し替える（値が null なら外す）。並び・ほかの行の選択はそのまま。</summary>
        private void ReplaceSearchHits(Dictionary<SearchHit, SearchHit> changes)
        {
            _searchHits = _searchHits.Select(h => changes.TryGetValue(h, out SearchHit to) ? to : h).Where(h => h != null).ToArray();
            var rows = new List<ListRow>(_searchList.Count);
            foreach (ListRow row in _searchList.Rows)
            {
                if (!(row.Tag is SearchHit hit) || !changes.TryGetValue(hit, out SearchHit to))
                {
                    rows.Add(row);
                }
                else if (to != null)
                {
                    rows.Add(MakeSearchRow(to));   // FormMain.SearchRun.cs
                }
            }
            bool suppress = _suppressSelectionShow;
            _suppressSelectionShow = true;   // 選択の付け直しで、画像の表示を起こさない
            try
            {
                _searchList.MergeRows(rows);
            }
            finally
            {
                _suppressSelectionShow = suppress;
            }
            if (_searchList == PageList)
            {
                InvalidatePageList();
            }
        }
    }
}
