using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>一覧の行の見た目（列の文字・アイコン）と、見えている行の項目ごとのアイコンの後埋め。</summary>
    public sealed partial class FolderList
    {
        /// <summary>行の項目を作る（見えている行だけ、描くときに呼ばれる）。</summary>
        private ListViewItem MakeRow(FolderListRow row)
        {
            if (row == null)
            {
                return new ListViewItem("");
            }
            ViewItem item = row.Item;
            IconInfo icon = row.Icon ?? Icons.GetQuick(item);
            // 項目の書式を列ごとに持たせる（仮想モードで、韓国語・絵文字の行にフォントの代替を効かせるため。T13 の NG 4）
            var lvi = new ListViewItem(item.DisplayName) { ImageIndex = icon.Index, UseItemStyleForSubItems = false };
            lvi.SubItems.Add(FormatSize(item));
            lvi.SubItems.Add(Icons.GetTypeName(item));
            lvi.SubItems.Add(FormatDate(item.Info.Modified));
            lvi.SubItems.Add(FormatDate(item.Info.Created));
            return lvi;
        }

        /// <summary>サイズ（エクスプローラと同じく KB 単位で切り上げ）。入れ物は空欄（書庫ファイルは出す）。</summary>
        private static string FormatSize(ViewItem item)
        {
            long size = item.Info.Size;
            if (size < 0 || (item.IsContainer && item.Kind != ViewItemKind.Archive))
            {
                return "";
            }
            return $"{(size + 1023) / 1024:N0} KB";
        }

        private static string FormatDate(DateTime? value)
        {
            return value.HasValue ? value.Value.ToString("yyyy/MM/dd HH:mm") : "";
        }

        /// <summary>見えている行の後埋めを、描画のあとにまとめて始める。</summary>
        private void QueueVisibleWork()
        {
            if (_visibleWorkQueued || !IsHandleCreated)
            {
                return;
            }
            _visibleWorkQueued = true;
            BeginInvoke(new Action(() =>
            {
                _visibleWorkQueued = false;
                StartVisibleWork();
            }));
        }

        /// <summary>見えている行のうち、項目ごとのアイコンが要るもの（.exe・.lnk など）を背景で問い合わせる。</summary>
        private void StartVisibleWork()
        {
            (int top, int count) = _list.VisibleRange();
            var rows = _rows;
            for (int i = top; i < top + count && i < rows.Count; i++)
            {
                FolderListRow row = rows[i];
                if (!row.IconRequested && Icons.NeedsItemQuery(row.Item))
                {
                    row.IconRequested = true;
                    QueryIcon(rows, row);
                }
            }
        }

        private async void QueryIcon(IReadOnlyList<FolderListRow> rows, FolderListRow row)
        {
            try
            {
                ItemIconResult result = await Icons.QueryItemAsync(row.Item, false, CancellationToken.None);
                if (result.Icon.Index >= 0)
                {
                    row.Icon = result.Icon;
                }
                if (!string.IsNullOrEmpty(result.DisplayName) && row.Item.IsContainer)
                {
                    row.Item.DisplayName = result.DisplayName;
                }
                if (ReferenceEquals(rows, _rows))
                {
                    int index = IndexOf(row);
                    if (index >= 0)
                    {
                        _list.RedrawItems(index, index, true);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[FolderList] {row.Item.FullPath} のアイコンを得られない: {ex.Message}");   // 拡張子ごとのアイコンのまま
            }
        }
    }
}
