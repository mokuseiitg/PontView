using System;
using System.IO;
using System.Linq;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 一覧の今の場所でのフォルダの作成と、作った行の名前の編集（B45。エクスプローラと同じ）。
    /// 名前の編集中は、外の変更の見張り（B24）による一覧の作り直しを延ばす（作り直すと編集が取りやめになるため）。
    /// </summary>
    public partial class FormMain
    {
        private bool _listLabelEditing;   // 一覧で名前の編集中か（BeforeLabelEdit で始め、AfterLabelEdit で終わる）
        private bool _refreshAfterEdit;   // 編集中に作り直しが来た。編集が終わったら作り直す

        /// <summary>一覧の名前の編集の始まりと終わりを見張る。Designer の処理のあとに呼ばれるよう、あとから登録する。</summary>
        private void InitListLabelEditGuard()
        {
            ForEachListView(view =>
            {
                view.BeforeLabelEdit += (s, e) => _listLabelEditing = !e.CancelEdit;
                view.AfterLabelEdit += (s, e) =>
                {
                    _listLabelEditing = false;
                    if (_refreshAfterEdit)
                    {
                        _refreshAfterEdit = false;
                        ScheduleRefresh();
                    }
                };
            });
        }

        /// <summary>名前の編集中なら、作り直しを編集のあとへ延ばして true（RefreshList の初めに呼ぶ）。</summary>
        private bool PostponeRefreshWhileEditing()
        {
            if (!_listLabelEditing)
            {
                return false;
            }
            _refreshAfterEdit = true;
            return true;
        }

        /// <summary>今のフォルダに新しいフォルダを作り、その行で名前の編集を始める。</summary>
        private async void CmdCreateFolder()
        {
            ViewItem location = _location;
            if (location == null || location.Kind != ViewItemKind.Folder || !Directory.Exists(location.FullPath))
            {
                return;
            }
            string path;
            try
            {
                path = FileOperations.CreateFolder(location.FullPath);
                RefreshTreeChildren(location.FullPath);   // 作成したフォルダを、ツリーへ反映
                _statusLabel.Text = $"フォルダを作成しました: {Path.GetFileName(path)}";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"フォルダを作成できません: {ex.Message}";
                return;
            }
            // 見張りの作り直し（少しあと）を待たず、すぐ作り直して新しい行を出す
            CancelPendingRefresh();
            await RefreshListAsync();
            BeginRenameRow(path);
        }

        /// <summary>パスの行だけを選び、名前の編集を始める（F2 と同じ）。行が無ければ何もしない。</summary>
        private void BeginRenameRow(string path)
        {
            ListRow row = _folderList.Rows.FirstOrDefault(r => r.Tag is ViewItem item && string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase));
            if (row == null)
            {
                return;
            }
            _folderList.SelectRow(row, true, true, true);
            _folderList.View.Focus();   // 名前の編集欄は、フォーカスのある一覧でないと出ない
            _folderList.View.Items[_folderList.IndexOf(row)].BeginEdit();
        }
    }
}
