using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ツリーと親フォルダの一覧（F83）の切り替えの、メニュー「表示」のチェック項目と左ペインの見出しのボタン（D4・D18・D26）。
    /// チェック項目を正とし、ボタンはその状態を映す。ボタンは左ペインの見出しの帯の「フォルダ」の右に置く（InitAutoHide）。
    /// </summary>
    public partial class FormMain
    {
        private ToolStripMenuItem _parentListItem;
        private ToolStripMenuItem _parentArchiveItem;
        private ToolStripButton _treeViewButton;
        private ToolStripButton _parentListButton;
        private ToolStripButton _parentArchiveButton;

        /// <summary>
        /// 切り替えのメニュー項目とボタンを作る。InitToolbars から、ツリーの表示の項目を作ったあと・InitAutoHide の前に呼ぶ。
        /// 「ツリー」「親の一覧」の 2 つのボタンは、押したほうに切り替わる（2026-11-15 ユーザーの指示「２ボタン切り替え式」）。
        /// </summary>
        private void InitParentListToggle()
        {
            _treePaneItem.Text = "ツリー／親の一覧を表示(&T)";   // 上（出ているほう）の表示・非表示（D18）
            _treePaneButton.ToolTipText = _treePaneButton.AccessibleName = "ツリー／親の一覧の表示・非表示";
            AppSettings settings = AppSettings.Instance;

            // メニュー「表示」のチェック項目（正）
            _parentListItem = new ToolStripMenuItem("ツリーの代わりに親フォルダの一覧を表示(&P)") { CheckOnClick = true, Checked = settings.ShowParentList };
            _parentListItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.ShowParentList = _parentListItem.Checked;
                ApplyPaneVisibility();
            };
            _parentArchiveItem = new ToolStripMenuItem("親の一覧で書庫の中も開く(&Z)") { CheckOnClick = true, Checked = settings.ParentListIntoArchives };
            _parentArchiveItem.CheckedChanged += (s, e) => SetParentListIntoArchives(_parentArchiveItem.Checked);
            int index = _viewMenu.DropDownItems.IndexOf(_treePaneItem);
            _viewMenu.DropDownItems.Insert(index + 1, _parentListItem);
            _viewMenu.DropDownItems.Insert(index + 2, _parentArchiveItem);

            // 見出しのボタン（状態は ApplyParentListVisibility・SetParentListIntoArchives で映す）
            _treeViewButton = ToolGlyphs.Button(ToolGlyphs.TreeView, "ツリーを表示");
            _treeViewButton.Click += (s, e) => _parentListItem.Checked = false;
            _parentListButton = ToolGlyphs.Button(ToolGlyphs.ParentList, "親フォルダの一覧を表示");
            _parentListButton.Click += (s, e) => _parentListItem.Checked = true;
            _parentArchiveButton = ToolGlyphs.Button(ToolGlyphs.Archive, "親の一覧で書庫の中も開く");
            _parentArchiveButton.Click += (s, e) => _parentArchiveItem.Checked = !_parentArchiveItem.Checked;
            ApplyParentListToggleState();
            ApplyParentColumnWidths();
        }

        /// <summary>メニューのチェックとボタンの押された状態・押せるかを、設定どおりにする。</summary>
        private void ApplyParentListToggleState()
        {
            bool list = AppSettings.Instance.ShowParentList;
            bool intoArchives = AppSettings.Instance.ParentListIntoArchives;
            _parentListItem.Checked = list;
            _treeViewButton.Checked = !list;
            _parentListButton.Checked = list;
            _parentArchiveItem.Checked = intoArchives;
            _parentArchiveItem.Enabled = list;   // ツリーのときは効かない（D26「リスト表示の時のみ有効」）
            _parentArchiveButton.Checked = intoArchives;
            _parentArchiveButton.Enabled = list;
        }

        /// <summary>見出しのボタンを出すか。見出しが「本棚」「検索」の間は出さない（効くのはフォルダのパネルだけ）。</summary>
        private void UpdateParentListButtonsVisible()
        {
            if (_parentListButton == null)
            {
                return;
            }
            bool visible = !_shelfView && !_searchView;
            _treeViewButton.Visible = visible;
            _parentListButton.Visible = visible;
            _parentArchiveButton.Visible = visible;
        }

        /// <summary>書庫の中も親にするかを替え、親の一覧を今の場所で合わせ直す（親が替われば読み直す。D26）。</summary>
        private void SetParentListIntoArchives(bool on)
        {
            AppSettings.Instance.ParentListIntoArchives = on;
            ApplyParentListToggleState();
            SyncParentList(_folderTree.SelectedItem);
        }

        /// <summary>ツリーと親の一覧のどちらを出すかを、設定どおりにする（ApplyPaneVisibility から呼ぶ）。</summary>
        private void ApplyParentListVisibility()
        {
            if (_parentList == null || _parentListItem == null)
            {
                return;
            }
            bool show = AppSettings.Instance.ShowParentList;
            ApplyParentListToggleState();
            bool moveFocus = show ? _folderTree.ContainsFocus : _parentList.ContainsFocus;
            // 先に出してから隠す（上が一瞬空にならないように）
            if (show)
            {
                _parentList.Visible = true;
                _folderTree.Visible = false;
            }
            else
            {
                _folderTree.Visible = true;
                _parentList.Visible = false;
                if (_folderTree.SelectedNode != null)
                {
                    _folderTree.Select(_folderTree.SelectedNode, raise: false);   // 隠れていた間はスクロールできないので、今の場所を見える位置へ（D21）
                }
            }
            if (moveFocus)
            {
                if (show)
                {
                    _parentList.View.Focus();
                }
                else
                {
                    _folderTree.FocusTree();
                }
            }
            UpdateParentListActive();
        }
    }
}
