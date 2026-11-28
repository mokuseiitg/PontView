using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>
    /// ツリーの名前の変更（B32・B43）。F2・メニュー（BeginRename）と、選んでいるノードのもう一度のクリック（F46。ListView の標準の動き）で始める。
    /// 変更そのものは .NET の API で行うので、長いパスの場所の名前を短くできる。
    /// </summary>
    public sealed partial class FolderTree
    {
        private FolderNode _renaming;
        private TaskCompletionSource<bool> _renameFinished;

        /// <summary>
        /// 名前の編集が終わるまで待つ（編集していなければすぐ終わる）。編集中に行の並びが変わると、ListView が編集を取りやめるので、
        /// 背景の読み込みの結果を当てるのは編集のあとにする。
        /// </summary>
        private Task WaitRenameAsync()
        {
            return _renaming == null || _renameFinished == null ? Task.CompletedTask : _renameFinished.Task;
        }

        private void FinishRename()
        {
            _renaming = null;
            _renameFinished?.TrySetResult(true);
            _renameFinished = null;
            // 編集のために ListView が選んだ行から、選んでいるノードの行へ戻す（選んでいないノードを編集したとき。B45）
            _suppressSelection = true;
            try
            {
                SyncSelectionToList(ensureVisible: false);
            }
            finally
            {
                _suppressSelection = false;
            }
        }

        /// <summary>名前を変えた。</summary>
        public event EventHandler<ItemRenamedEventArgs> ItemRenamed;

        /// <summary>操作（名前の変更）ができなかった。理由を利用者に知らせるのは使う側。</summary>
        public event EventHandler<OperationFailedEventArgs> OperationFailed;

        /// <summary>名前の編集を始める（既定は選んでいるノード）。変えられない項目なら false。</summary>
        public bool BeginRename(FolderNode node = null)
        {
            node ??= _selected;
            int index = _model.IndexOf(node);
            if (node == null || index < 0 || !_hooks.CanRename(node))
            {
                return false;
            }
            StartRename(node);
            _list.EnsureVisible(index);
            LabelEditNative.BeginEdit(_list, index);
            return true;
        }

        /// <summary>編集中のノードを覚え、終わりを待てるようにする（BeginRename・クリックで始まった編集）。</summary>
        private void StartRename(FolderNode node)
        {
            _renaming = node;
            _renameFinished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        /// <summary>
        /// 作ったばかりの子のフォルダで、名前の編集を始める（フォルダの作成。B45）。親の子を読み直し、親を開いてから始める。
        /// 子が見つからなければ false（フォルダはできている）。ツリーの選択は変えない。
        /// </summary>
        public async Task<bool> BeginRenameNewChildAsync(string parentPath, string childPath)
        {
            FolderNode parent = FindNode(parentPath);
            if (parent == null)
            {
                return false;
            }
            // 外の変更の反映が同時に読み直すと、こちらの読み込みが取り消されて子がまだ無いことがあるので、2 回まで読み直す
            for (int attempt = 0; attempt < 2; attempt++)
            {
                await LoadAsync(parent);
                FolderNode child = parent.FindChild(childPath);
                if (child != null)
                {
                    Expand(parent);   // 子の無かったフォルダは、読み込みのあとでないと開けない
                    _list.Focus();    // 名前の編集欄は、フォーカスのあるツリーでないと出ない
                    return BeginRename(child);
                }
            }
            return false;
        }

        private void OnBeforeLabelEdit(object sender, LabelEditEventArgs e)
        {
            if (_renaming == null)
            {
                // ListView がクリックで始めた編集（F46）。選んでいるノードで、名前を変えられるときだけ続ける
                FolderNode clicked = _model.RowAt(e.Item);
                if (clicked == null || !ReferenceEquals(clicked, _selected) || !_hooks.CanRename(clicked))
                {
                    e.CancelEdit = true;
                    return;
                }
                StartRename(clicked);
            }
            // 表示名（シェルの名前）ではなく、ファイル名を編集させる（使う側が決めることもある）。フォルダは全部、書庫は拡張子の前までを選ぶ
            string text = _hooks.GetRenameText(_renaming);
            LabelEditNative.SetEditText(_list, text, _renaming.Item.Kind == ViewItemKind.Archive && text == _renaming.Item.Name);
        }

        private async void OnAfterLabelEdit(object sender, LabelEditEventArgs e)
        {
            FolderNode node = _renaming;
            FinishRename();
            e.CancelEdit = true;   // 行の文字はノードから作り直すので、ListView には書かせない
            if (node == null || e.Label == null || e.Label == _hooks.GetRenameText(node))
            {
                return;   // 取りやめ・変えていない
            }
            if (_hooks.TryRename(node, e.Label))
            {
                _model.NotifyChanged(node);   // 使う側が変えた（本棚の名前など）。描き直すだけ
                return;
            }
            ViewItem old = node.Item;
            ReleaseWatchersUnder(old.FullPath);   // 下を見張ったままだと変えられない（B49）
            try
            {
                ViewItem renamed = await Task.Run(() => ItemOperations.Rename(old, e.Label));
                ApplyRename(node, renamed);
                ItemRenamed?.Invoke(this, new ItemRenamedEventArgs(old, renamed));
                OnDiagnostic($"名前の変更 {old.FullPath} → {renamed.Name}");
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                System.Diagnostics.Trace.WriteLine($"[FolderTree] 名前の変更ができない {old.FullPath}: {ex}");
                OperationFailed?.Invoke(this, new OperationFailedEventArgs(old, "名前の変更", ex));
            }
            finally
            {
                ResyncWatchers();   // 止めた見張りを、新しいパス（失敗なら元のパス）で始め直す
            }
        }

        /// <summary>
        /// 名前を変えたノードを新しい項目にする。子のパスが変わるので、子は読み直す（開いていれば開いたまま）。
        /// 選んでいたノードなら、使う側が場所を出し直せるよう選択を知らせる。使う側がディスクの名前を変えたとき
        /// （口の TryRename で引き受けたとき。本棚のツリー）にも呼ぶ。
        /// </summary>
        public void ApplyRename(FolderNode node, ViewItem renamed)
        {
            bool expanded = node.IsExpanded;
            string oldPath = node.Item.FullPath;
            List<string> reopen = expanded ? ExpandedDescendants(node, oldPath, renamed.FullPath) : null;
            node.Item = renamed;
            node.Parent?.ForgetChildIndex();   // 親の索引が古いパスのままだと、親の読み直しで別のノードになり、選択が親へ移る（B49）
            _model.ResetChildren(node);
            if (expanded)
            {
                ReloadAndReopen(node, reopen);
            }
            if (ReferenceEquals(node, _selected) || IsAncestorOfSelected(node))
            {
                if (!ReferenceEquals(node, _selected))
                {
                    Select(node, raise: false);   // 選んでいた子孫はもう無いので、名前を変えたノードを選ぶ
                }
                RaiseSelected(byUser: false);
            }
        }

        /// <summary>開いている子孫のパスを、新しい名前のパスに付け替えて、親から順に返す（B49。名前を変えても開いたままにする）。</summary>
        private static List<string> ExpandedDescendants(FolderNode node, string oldPath, string newPath)
        {
            var paths = new List<string>();
            var stack = new Stack<FolderNode>(node.Children);
            while (stack.Count > 0)
            {
                FolderNode n = stack.Pop();
                if (!n.IsExpanded)
                {
                    continue;
                }
                paths.Add(newPath + n.Item.FullPath.Substring(oldPath.Length));
                foreach (FolderNode c in n.Children)
                {
                    stack.Push(c);
                }
            }
            return paths;   // 親は子より先に積まれる
        }

        /// <summary>名前を変えたノードの子を読み直し、開いていた子孫を開き直す。</summary>
        private async void ReloadAndReopen(FolderNode node, List<string> reopen)
        {
            await LoadAsync(node);
            foreach (string path in reopen)
            {
                FolderNode child = FindNode(path);   // 親を先に開いて読んだので、見つかる
                if (child == null || child.IsExpanded)
                {
                    continue;
                }
                _model.Expand(child);
                _model.NotifyChanged(child);
                if (child.LoadState != NodeLoadState.Loaded)
                {
                    await LoadAsync(child);
                }
            }
        }

        private bool IsAncestorOfSelected(FolderNode node)
        {
            for (FolderNode p = _selected?.Parent; p != null; p = p.Parent)
            {
                if (ReferenceEquals(p, node))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
