using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚（F32）のツリーで選んだノードを、本棚の一覧（F40）に出す。本棚の一覧は登録項目だけで、場所の中身は出さない（T22 の K9）。
    /// 開く操作（Enter・ダブルクリック）で、フォルダのパネルに切り替えて、その場所を開く（T22 の D2・D3）。
    /// ネットワークの登録項目は、応答を確かめてから開く（FormMain.Shelf.cs から分けた。T16 段階 4 の残り）。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>
        /// 本棚のツリーで選んだ。本棚の一覧を、そのノードの本棚の登録項目にし、登録項目（とその下）なら、その登録項目の行を選ぶ。
        /// 選ぶだけでは開かない（左ペインごと替わるので、キーで選んでいる途中で替わらないように。T22 の D3）。表示中の画像は変えない（D5）。
        /// </summary>
        private void OnShelfNodeSelected(FolderNode node)
        {
            ++_shelfOpenSeq;   // 確かめている途中の登録項目の結果では開かない
            if (!ShelfShown)
            {
                return;   // 本棚のパネルを出していない（出すときに ShowActiveTreeSelection・ApplyPanelPlacement から呼ばれる）
            }
            Shelf shelf = ShelfTree.ShelfOf(node);
            if (shelf == null)
            {
                ClearShelfList();
                _statusLabel.Text = "";
            }
            else
            {
                if (!ReferenceEquals(shelf, _shelfListShelf) || _shelfList.Count != shelf.Entries.Count)
                {
                    ShowShelfList(shelf);   // 登録項目を一覧に並べる（F40、FormMain.ShelfList.cs）
                }
                if (ShelfTreeActive)
                {
                    SetTitle($"本棚: {shelf.Name}");   // 同じ本棚の一覧を出し直さないときも、タイトルは本棚にする（右ペインでは左に触らない）
                }
                if (ShelfTree.EntryOf(node) is ShelfEntry entry && _shelfList.RowOfTag(entry) is ListRow row)
                {
                    _shelfList.SelectRow(row, true, true, true);
                    _statusLabel.Text = "";   // 前に選んだ本棚の「登録 n 件」などを残さない
                    if (_rightPane != null && IsShownOnRight(_shelfFiler))
                    {
                        QueueRightOpen(node);   // 右ペインの本棚では、登録項目（とその下）を選ぶと左がそこを開く（F56 の D5）
                    }
                }
                else
                {
                    _statusLabel.Text = $"本棚「{shelf.Name}」: 登録 {shelf.Entries.Count} 件";
                }
            }
            UpdateShelfBar();
            UpdateNavButtons();
        }

        /// <summary>本棚のツリーの Enter・ダブルクリック。登録項目とその下なら、フォルダのパネルで開く（T22 の D3）。</summary>
        private void OnShelfNodeActivated(FolderNode node)
        {
            if (ShelfTree.EntryOf(node) is ShelfEntry entry)
            {
                OpenShelfEntry(node, entry, (node.Item as ViewItem)?.FullPath);
            }
        }

        /// <summary>
        /// 登録項目を、フォルダのパネルに切り替えて開く。path は登録項目の下の場所（null なら登録項目そのもの）。
        /// 無い・確かめられない項目は開かずに知らせる。ネットワークは、応答を確かめてから開く。
        /// </summary>
        private void OpenShelfEntry(FolderNode node, ShelfEntry entry, string path)
        {
            ShelfEntryState state = _shelfTree.GetState(entry);
            // 知らせには、長くなりうるフルパスではなく表示名を出す（フルパスはツールチップ）
            if (state == ShelfEntryState.Missing || state == ShelfEntryState.Unavailable)
            {
                _statusLabel.Text = state == ShelfEntryState.Missing
                    ? $"見つかりません: {entry.DisplayName}"
                    : $"確かめられません（ドライブが無い、またはネットワークが応答しない）: {entry.DisplayName}";
                return;
            }
            if (node != null && path == null && ShelfEntryChecker.IsNetwork(entry.Path) && state != ShelfEntryState.Exists)
            {
                _ = OpenNetworkEntryAsync(node, false, true);
                return;
            }
            _statusLabel.Text = "";
            if (!GoToLocation(path ?? entry.Path))   // 本棚のパネルなら、フォルダのパネルへ切り替えて移動する（FormMain.Shelf.cs）
            {
                ShelfEntryState now = ShelfEntryChecker.IsNetwork(entry.Path)
                    ? ShelfEntryState.Unknown
                    : ShelfEntryChecker.Check(entry.Path, ShelfEntryChecker.NetworkTimeout);   // ローカルなので、すぐ終わる
                if (now != ShelfEntryState.Unknown)
                {
                    _shelfTree.SetState(entry, now);
                }
                _statusLabel.Text = now == ShelfEntryState.Exists ? $"開けません: {entry.DisplayName}" : $"見つかりません: {entry.DisplayName}";
            }
        }

        /// <summary>
        /// ネットワークの登録項目の応答を、背景で確かめてから開く（B19 と同じ考え方。最大 15 秒、Esc・キャンセルボタンで取りやめ）。
        /// 確かめている間に、ほかの場所へ移動したら取りやめる。expand は、確かめたあとで展開するか。open は、確かめたあとで開くか。
        /// </summary>
        private async Task OpenNetworkEntryAsync(FolderNode node, bool expand, bool open)
        {
            if (!(ShelfTree.EntryOf(node) is ShelfEntry entry) || _restoreCts != null)
            {
                return;   // 起動時の復元など、ほかの確認の最中
            }
            var cts = new CancellationTokenSource();
            _restoreCts = cts;   // Esc・キャンセルボタン・ほかの場所への移動で取りやめる仕組みを共用する（FormMain.Startup.cs）
            _statusLabel.Text = $"応答を確かめています: {entry.DisplayName}（Esc でキャンセル）";
            _restoreCancelButton.Visible = true;
            ShelfEntryState state = ShelfEntryState.Unknown;
            try
            {
                Task<ShelfEntryState> work = Task.Run(() => ShelfEntryChecker.Check(entry.Path, RestoreTimeout));
                if (await Task.WhenAny(work, Task.Delay(Timeout.Infinite, cts.Token)) == work)
                {
                    state = await work;
                }
            }
            finally
            {
                _restoreCancelButton.Visible = false;
                if (ReferenceEquals(_restoreCts, cts))
                {
                    _restoreCts = null;
                }
                cts.Dispose();
            }
            if (IsDisposed || state == ShelfEntryState.Unknown)
            {
                _statusLabel.Text = IsDisposed ? "" : "確認を取りやめました";
                return;
            }
            _shelfTree.SetState(entry, state);
            if (state != ShelfEntryState.Exists)
            {
                _statusLabel.Text = (state == ShelfEntryState.Missing ? "見つかりません: " : "応答がありません: ") + entry.DisplayName;
                return;
            }
            _statusLabel.Text = "";
            FolderNode current = _shelfTree.FindEntryNode(entry);
            if (current == null)
            {
                return;   // 確かめている間に、登録が外された
            }
            if (expand)
            {
                _shelfTree.Expand(current);
            }
            if (open && ReferenceEquals(_shelfTree.SelectedNode, current))
            {
                OpenShelfEntry(current, entry, null);
            }
        }
    }
}
