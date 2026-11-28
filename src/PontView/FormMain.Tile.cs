using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// タイル表示（F90）のつなぎ役。画像表示部に、今の場所の画像を n 枚ずつ並べる。並べている n 枚の行を一覧でまとめて選び、
    /// ページ送りは n 枚ずつ。位置の表示は並べている範囲。読み込みは FormMain.TileLoad.cs、描画は PictureViewBox.Tiles.cs。
    /// </summary>
    public partial class FormMain
    {
        private bool _tileMode;          // タイル表示の間か（設定の TileMode と同じ）
        private int _tileTop = -1;       // 並べている先頭の画像の、ページ送りの対象（GetPageItems）での番号。-1 は並べていない
        private int _tileShown;          // 並べている画像の数（最後のページでは n より少ない）
        private bool _tileCheckPending;  // 一覧の選択の確かめを、後で行う予約がある
        private int _tileDirection = 1;  // 送った向き（次のページの先読みに使う。D8）
        private ToolStripButton _tileButton;
        private ToolStripDropDownButton _tileOptionButton;
        private ToolStripMenuItem _tileItem, _tileCountMenu;

        private static int TileCount => TileLayout.Normalize(AppSettings.Instance.TileCount);
        private static bool TileRightToLeft => AppSettings.Instance.TileRightToLeft;

        /// <summary>イメージバーの「タイル表示」のボタンと、枚数・向きの▾（BuildImageBar から呼ぶ。表示モードの右）。</summary>
        private ToolStripItem[] NewTileButtons()
        {
            _tileButton = ToolGlyphs.Button(ToolGlyphs.Tiles, "タイル表示 (Ctrl+T)");
            _tileButton.Click += (s, e) => SetTileMode(!_tileMode);
            _tileOptionButton = new ToolStripDropDownButton
            {
                DisplayStyle = ToolStripItemDisplayStyle.None,
                ShowDropDownArrow = true,
                ToolTipText = "タイルの枚数・並べる向き",
                AccessibleName = "タイルの枚数・並べる向き",
                AutoToolTip = false
            };
            _tileOptionButton.DropDownItems.Add(new ToolStripMenuItem("..."));
            _tileOptionButton.DropDownOpening += (s, e) => FillTileOptionItems(_tileOptionButton.DropDownItems);
            return new ToolStripItem[] { _tileButton, _tileOptionButton };
        }

        /// <summary>メニュー「表示」の項目をつなぎ、前回のタイル表示を戻す。InitFullScreen の後に呼ぶ（全画面表示の下に置く）。</summary>
        private void InitTile()
        {
            _tileItem = new ToolStripMenuItem("タイル表示(&Y)") { ShortcutKeys = Keys.Control | Keys.T };
            _tileItem.Click += (s, e) => SetTileMode(!_tileMode);
            _tileCountMenu = new ToolStripMenuItem("タイルの枚数・向き(&N)");
            _tileCountMenu.DropDownItems.Add(new ToolStripMenuItem("..."));
            _tileCountMenu.DropDownOpening += (s, e) => FillTileOptionItems(_tileCountMenu.DropDownItems);
            int at = _viewMenu.DropDownItems.IndexOf(_fullScreenItem) + 1;
            _viewMenu.DropDownItems.Insert(at, _tileCountMenu);
            _viewMenu.DropDownItems.Insert(at, _tileItem);
            pictureBox1.TileDoubleClicked += (s, slot) => ShowSingleFromTile(slot);
            InitTileLoad();   // FormMain.TileLoad.cs
            if (AppSettings.Instance.TileMode)
            {
                SetTileMode(true);   // 前回のまま（D9）。場所はまだ開いていないので、背景だけで始まる
            }
            UpdateTileUi();
        }

        /// <summary>枚数（ラジオ）と並べる向き（ラジオ）の項目を、今の値に印を付けて作り直す（▾とメニューで同じもの）。</summary>
        private void FillTileOptionItems(ToolStripItemCollection items)
        {
            items.Clear();
            foreach (int count in TileLayout.Counts)
            {
                int value = count;
                var item = new ToolStripMenuItem(TileLayout.Label(count)) { Checked = count == TileCount };
                item.Click += (s, e) => SetTileCount(value);
                items.Add(item);
            }
            items.Add(new ToolStripSeparator());
            var ltr = new ToolStripMenuItem("左から右へ(&L)") { Checked = !TileRightToLeft };
            ltr.Click += (s, e) => SetTileRightToLeft(false);
            var rtl = new ToolStripMenuItem("右から左へ(&R)") { Checked = TileRightToLeft };
            rtl.Click += (s, e) => SetTileRightToLeft(true);
            items.Add(ltr);
            items.Add(rtl);
        }

        /// <summary>ボタンの押された見た目・メニューのチェック・位置の欄の幅を、今のモードに合わせる。</summary>
        private void UpdateTileUi()
        {
            if (_tileButton != null)
            {
                _tileButton.Checked = _tileMode;
            }
            if (_tileItem != null)
            {
                _tileItem.Checked = _tileMode;
            }
            if (_positionLabel != null)
            {
                _positionLabel.Width = _tileMode ? 150 : 90;   // 「1234～1245 / 12345」が入る幅（数字が伸びても周りが揺れない）
            }
            UpdateImageBar();
        }

        /// <summary>
        /// タイル表示を切り替える。ON にしたときは、今出している画像から並べる。OFF にしたときは、先頭のマスの画像を 1 枚で出す。
        /// </summary>
        private void SetTileMode(bool on)
        {
            if (on == _tileMode)
            {
                return;
            }
            AppSettings.Instance.TileMode = on;
            if (on)
            {
                object item = _currentRow != null && _currentRow.IsPage ? _currentRow.Tag : null;
                _tileMode = true;
                StopSinglePicture();
                pictureBox1.ShowTiles(Array.Empty<TileCell>(), TileCount, TileRightToLeft);
                UpdateTileUi();
                if (item != null)
                {
                    ShowPicture(item);   // タイル表示へ回る（ShowTilesFor）
                }
                return;
            }
            ListRow top = TileTopRow();
            _tileMode = false;
            ClearTiles();
            pictureBox1.HideTiles();
            UpdateTileUi();
            if (top != null)
            {
                ShowPageAt(GetPageItems(), GetPageItems().IndexOf(top));   // 一覧の選択も 1 行にする
            }
        }

        /// <summary>1 枚表示の読み込み・先読み・再生をやめ、表示を空にする（タイル表示に入るとき）。</summary>
        private void StopSinglePicture()
        {
            _pendingPicture = null;
            _desiredItem = null;
            _loadCts?.Cancel();
            ClearPrefetch();
            ShowLoadedPicture(null);
            _shownPath = null;
        }

        /// <summary>枚数を変える。タイル表示でなければ ON にする。並べている先頭の画像はそのまま。</summary>
        private void SetTileCount(int count)
        {
            AppSettings.Instance.TileCount = TileLayout.Normalize(count);
            if (!_tileMode)
            {
                SetTileMode(true);
                return;
            }
            RefreshTiles();
        }

        /// <summary>並べる向きを変える。</summary>
        private void SetTileRightToLeft(bool rightToLeft)
        {
            AppSettings.Instance.TileRightToLeft = rightToLeft;
            if (_tileMode)
            {
                RefreshTiles();
            }
        }

        /// <summary>今の先頭の画像から並べ直す（枚数・向きを変えたとき）。</summary>
        private void RefreshTiles()
        {
            ListRow top = TileTopRow();
            if (top != null)
            {
                List<ListRow> items = GetPageItems();
                ShowTilesAt(items, items.IndexOf(top));
            }
            else
            {
                pictureBox1.ShowTiles(Array.Empty<TileCell>(), TileCount, TileRightToLeft);
            }
        }

        /// <summary>並べている先頭の画像の行。並べていなければ null。</summary>
        private ListRow TileTopRow()
        {
            List<ListRow> items = GetPageItems();
            return _tileTop >= 0 && _tileTop < items.Count ? items[_tileTop] : null;
        }

        /// <summary>ShowPicture から: タイル表示の間は、その画像から n 枚を並べる（D3。区切りにはそろえない）。</summary>
        private void ShowTilesFor(object item)
        {
            List<ListRow> items = GetPageItems();
            ListRow row = PageList.RowOfTag(item);
            int index = row != null ? items.IndexOf(row) : -1;
            if (index >= 0)
            {
                ShowTilesAt(items, index);
            }
        }

        /// <summary>
        /// ページ送りの対象の top 番目から n 枚を並べ、その行を一覧でまとめて選ぶ。後ろに n 枚無ければ、残りだけを並べる。
        /// </summary>
        private void ShowTilesAt(List<ListRow> items, int top)
        {
            if (top < 0 || top >= items.Count)
            {
                return;
            }
            int count = Math.Min(TileCount, items.Count - top);
            List<ListRow> rows = items.GetRange(top, count);
            _tileTop = top;
            _tileShown = count;
            _currentRow = items[top];
            _currentIndex = top;
            SelectTileRows(rows);
            LoadTiles(rows);   // FormMain.TileLoad.cs
            UpdateImageBar();
        }

        /// <summary>並べている行を一覧でまとめて選ぶ（フォルダ・書庫の行は選ばない）。フォーカスは先頭の画像の行。</summary>
        private void SelectTileRows(List<ListRow> rows)
        {
            _suppressSelectionShow = true;
            try
            {
                PageList.View.SelectedIndices.Clear();
                for (int i = rows.Count - 1; i >= 0; i--)
                {
                    PageList.SelectRow(rows[i], false, i == 0, i == 0);   // 最後に先頭を選び、フォーカスと見える位置を先頭に
                }
            }
            finally
            {
                _suppressSelectionShow = false;
            }
        }

        /// <summary>タイル表示のページ送り。n 枚ずつ。最後のページの余りは空白で、ループなら次で先頭のページを改めて出す。</summary>
        private void PageTiles(PageCommand command)
        {
            if (RejectPageWhileWaiting())
            {
                return;   // 表示が済むまで次へ送らない（今のページのマスが出そろうまで。F91。FormMain.WaitPaging.cs）
            }
            List<ListRow> items = GetPageItems();
            if (items.Count == 0)
            {
                return;
            }
            int target = TilePageTarget(command, items.Count, Math.Max(0, _tileTop), TileCount, _navigator.Loop);
            _tileDirection = command == PageCommand.Prev || command == PageCommand.Last ? -1 : 1;   // End の次は前へ送るはず
            if (target >= 0 && (target != _tileTop || _tileShown == 0))
            {
                ShowTilesAt(items, target);
            }
        }

        /// <summary>
        /// 送り先の先頭の番号（動かないときは -1）。刻みは今の先頭から n 枚ずつ。前へ戻って 0 より前になるときは 0。
        /// ループでは、最後のページの次は 0、0 の前は 0 から n 枚ずつ数えた最後のページ。
        /// </summary>
        internal static int TilePageTarget(PageCommand command, int total, int top, int n, bool loop)
        {
            switch (command)
            {
                case PageCommand.Next:
                    return top + n < total ? top + n : (loop ? 0 : -1);
                case PageCommand.Prev:
                    if (top > 0)
                    {
                        return Math.Max(0, top - n);
                    }
                    return loop ? (total - 1) / n * n : -1;
                case PageCommand.First:
                    return 0;
                default:
                    return top + (total - 1 - top) / n * n;   // 今の刻みで、最後の画像が入るページ
            }
        }

        /// <summary>イメージバーとステータスバーの位置の表示。タイル表示の間は並べている範囲（5～8 / 40）。</summary>
        private string PagePositionText(int total, int index)
        {
            if (total == 0)
            {
                return "- / -";
            }
            if (index < 0)
            {
                return $"- / {total}";
            }
            if (_tileMode && _tileTop >= 0 && _tileShown > 1)
            {
                return $"{_tileTop + 1}～{_tileTop + _tileShown} / {total}";
            }
            return $"{index + 1} / {total}";
        }

        /// <summary>
        /// 一覧の選択が変わった（タイル表示の間）。並べている行を選び直す処理の途中で何度も来るので、まとめて後で 1 回確かめる。
        /// 選択が画像 1 つだけになっていれば（クリック・キーの移動）、その画像から並べる。
        /// </summary>
        private void ScheduleTileSelectionCheck()
        {
            if (_suppressSelectionShow || _tileCheckPending)
            {
                return;
            }
            _tileCheckPending = true;
            BeginInvoke(new Action(() =>
            {
                _tileCheckPending = false;
                ListView view = PageList.View;
                if (!_tileMode || view.SelectedIndices.Count != 1)
                {
                    return;
                }
                ListRow row = PageList.RowAt(view.SelectedIndices[0]);
                // 並べているのが 1 枚だけのページで、その行を選び直しただけなら並べ直さない。比べるのは実際に並べている行
                // （前の場所で覚えた番号を新しい場所の一覧に当てると、1 枚の場所のあと、どこへ移っても並べなくなった。B65）
                if (row == null || !row.IsPage || (_tileRows.Count == 1 && ReferenceEquals(row, _tileRows[0])))
                {
                    return;   // フォルダ・書庫か、並べている 1 枚だけのページの行
                }
                ShowTilesFor(row.Tag);
            }));
        }

        /// <summary>マスのダブルクリック: タイル表示を切って、その画像を 1 枚で出す（D4）。</summary>
        private void ShowSingleFromTile(int slot)
        {
            List<ListRow> items = GetPageItems();
            int index = _tileTop + slot;
            if (_tileTop < 0 || index >= items.Count)
            {
                return;
            }
            _tileTop = index;   // OFF にしたときに出す画像
            SetTileMode(false);
        }

        /// <summary>一覧からの削除を断る（タイル表示の間。n 枚をまとめて消さないため。4.6）。断ったら true。</summary>
        private bool RefuseListDeleteInTile()
        {
            if (!_tileMode)
            {
                return false;
            }
            _statusLabel.Text = "タイル表示の間は、一覧から削除できません";
            return true;
        }
    }
}
