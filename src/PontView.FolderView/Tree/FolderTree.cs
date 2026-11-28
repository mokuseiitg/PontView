using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>ツリーで場所が選ばれたときの情報。</summary>
    public sealed class FolderSelectedEventArgs : EventArgs
    {
        public FolderSelectedEventArgs(FolderNode node, bool byUser)
        {
            Node = node;
            ByUser = byUser;
        }

        public FolderNode Node { get; }

        public ViewItem Item => Node.Item;

        /// <summary>利用者の操作で選ばれたか（false はパスでの移動など、プログラムから）。</summary>
        public bool ByUser { get; }
    }

    /// <summary>子を読めなかったときの情報。</summary>
    public sealed class FolderLoadFailedEventArgs : EventArgs
    {
        public FolderLoadFailedEventArgs(ViewItem item, Exception error)
        {
            Item = item;
            Error = error;
        }

        public ViewItem Item { get; }

        public Exception Error { get; }
    }

    /// <summary>
    /// フォルダのツリー（T16。ExpTree の代わり）。仮想化しているので、数万件の子でも展開が速い。
    /// 子の読み込みは背景で行い、UI を止めない。PontView の本体に依存しないので、ほかのソフトでも使える。
    /// 使う前に Context を設定し、SetRoots で最上位を渡す。
    /// </summary>
    public sealed partial class FolderTree : UserControl
    {
        private const int KeySelectDelayMs = 200;   // キーで移る間は、止まってから選択を知らせる

        private readonly TreeListView _list = new TreeListView { Dock = DockStyle.Fill };
        private readonly FolderTreeModel _model = new FolderTreeModel();
        private readonly Timer _keySelectTimer = new Timer { Interval = KeySelectDelayMs };
        private ItemContext _context;
        private IconCache _icons;
        private ViewItemResolver _resolver;
        private FolderNode _selected;
        private bool _suppressSelection;
        private bool _lastInputWasKey;
        private bool _visibleWorkQueued;

        public FolderTree()
        {
            Controls.Add(_list);
            _list.RetrieveVirtualItem += (s, e) => e.Item = MakeRow(_model.RowAt(e.ItemIndex));
            _list.SearchForVirtualItem += OnSearchForVirtualItem;
            _list.SelectedIndexChanged += OnListSelectedIndexChanged;
            _list.CacheVirtualItems += (s, e) => QueueVisibleWork();
            _list.MouseDown += OnListMouseDown;
            _list.DoubleClick += OnListDoubleClick;
            _list.KeyDown += OnListKeyDown;
            _list.GlyphMouseDown += index => Toggle(_model.RowAt(index));
            _list.BeforeLabelEdit += OnBeforeLabelEdit;
            _list.AfterLabelEdit += OnAfterLabelEdit;
            InitShell();
            _keySelectTimer.Tick += (s, e) =>
            {
                _keySelectTimer.Stop();
                RaiseSelected(byUser: true);
            };
            _model.RowsChanging += OnRowsChanging;
            _model.RowsChanged += OnRowsChanged;
            _model.NodeChanged += OnNodeChanged;
        }

        /// <summary>場所が選ばれた（利用者の操作・パスでの移動）。キーで移る間は、止まってから知らせる。</summary>
        public event EventHandler<FolderSelectedEventArgs> NodeSelected;

        /// <summary>ノードを開く操作（Enter・ダブルクリック）。開閉のあとに知らせる（使う側が、開くことに使う。T22）。</summary>
        public event EventHandler<FolderSelectedEventArgs> NodeActivated;

        /// <summary>子を読めなかった（理由を利用者に知らせるのは使う側）。</summary>
        public event EventHandler<FolderLoadFailedEventArgs> LoadFailed;

        /// <summary>時間の計測などの記録（確かめ・調査用）。</summary>
        public event Action<string> Diagnostic;

        /// <summary>閲覧項目の設定と部品。最初に設定する。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ItemContext Context
        {
            get => _context;
            set
            {
                _context = value;
                _resolver = value == null ? null : new ViewItemResolver(value);
            }
        }

        /// <summary>アイコンの覚え。一覧と共有するときは設定する（既定は自分で作る）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IconCache Icons
        {
            get => _icons ??= new IconCache();
            set => _icons = value;
        }

        /// <summary>隠しフォルダを出す（次に読む子から効く。今の子は Refresh で読み直す）。</summary>
        [DefaultValue(false)]
        public bool ShowHiddenFolders { get; set; }

        /// <summary>最上位のノード。</summary>
        [Browsable(false)]
        public IReadOnlyList<FolderNode> RootNodes => _model.Roots;

        /// <summary>選んでいるノード。</summary>
        [Browsable(false)]
        public FolderNode SelectedNode => _selected;

        /// <summary>選んでいる場所。</summary>
        [Browsable(false)]
        public ViewItem SelectedItem => _selected?.Item;

        /// <summary>最上位を設定する（全部たたんだ状態から始める）。</summary>
        public void SetRoots(IEnumerable<ViewItem> roots)
        {
            _selected = null;
            _model.SetRoots(roots);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _list.SystemImageList = Icons.SmallImageList;
        }

        /// <summary>行の項目を作る（見えている行だけ、描くときに呼ばれる）。</summary>
        private ListViewItem MakeRow(FolderNode node)
        {
            if (node == null)
            {
                return new ListViewItem("");
            }
            NodeLook look = _hooks.GetLook(node);   // 使う側の見た目（本棚のアイコン・灰色・ツールチップ）
            int image = look?.ImageIndex ?? (node.Icon ?? Icons.GetQuick(node.Item, node.IsExpanded)).Index;
            // 開いて読み込み中で、まだ子が無ければ知らせる（「ネットワーク」はコンピュータの探索に数十秒かかる）。
            // 届いた順に出すネットワークの項目は、子が出たあとも読み終えるまで知らせる（探索が続いていると分かるように。T20）
            string text = node.LoadState == NodeLoadState.Loading && node.IsExpanded && (node.Children.Count == 0 || IsProgressive(node))
                ? node.Item.DisplayName + "  （読み込み中…）"
                : node.Item.DisplayName;
            var lvi = new ListViewItem(text)
            {
                IndentCount = node.Depth,
                ImageIndex = image,
                StateImageIndex = node.ShowsGlyph ? (node.IsExpanded ? TreeListView.GlyphExpanded : TreeListView.GlyphCollapsed) : -1,
                ToolTipText = look?.ToolTip ?? (node.Item.Kind == ViewItemKind.ShellRoot ? node.Item.DisplayName : node.Item.FullPath),
            };
            if (look != null && look.Dimmed)
            {
                lvi.ForeColor = SystemColors.GrayText;
            }
            return lvi;
        }

        /// <summary>
        /// 行の並びが変わる前に、画面の位置の目印を覚える。行が足し引きされても、目印が画面の同じ位置に残るようにする。
        /// 目印は、利用者が開閉したフォルダ（その子の読み込みの結果を当てるときも）が見えていればそれ（ユーザーの指示 2026-10-31）、
        /// でなければ選んでいる行が見えていればそれ、どちらでもなければいちばん上の行。
        /// </summary>
        private void OnRowsChanging()
        {
            _anchor = null;
            _topBefore = 0;
            FolderNode toggled = _toggledNode;
            _toggledNode = null;
            if (!_list.IsHandleCreated || _list.VirtualListSize == 0)
            {
                return;
            }
            int top = _list.TopItem?.Index ?? 0;
            _topBefore = top;
            int visible = VisibleRowCount();
            int toggledIndex = _model.IndexOf(toggled);
            int selected = _model.IndexOf(_selected);
            if (toggledIndex >= top && toggledIndex < top + visible)
            {
                _anchor = toggled;
                _anchorOffset = toggledIndex - top;
            }
            else if (selected >= top && selected < top + visible)
            {
                _anchor = _selected;
                _anchorOffset = selected - top;
            }
            else
            {
                _anchor = _model.RowAt(top);
                _anchorOffset = 0;
            }
        }

        /// <summary>
        /// 行の並びが変わったら、行数を合わせ、選択を同じノードに付け直し、目印の行を同じ位置に戻す。
        /// 途中のスクロールの絵が残らないよう、描画を止めて行い、終わったら全体を描き直す（たたんだあとに白い所・ずれた行が残った NG）。
        /// </summary>
        private void OnRowsChanged()
        {
            _suppressSelection = true;
            bool redrawStopped = _list.IsHandleCreated;
            if (redrawStopped)
            {
                _list.BeginUpdate();
            }
            try
            {
                // 行数を変える前に先頭へ戻す。WinForms は行数を変えるとき、前のいちばん上の行へ差の分だけスクロールし直すので、それを起こさない
                if (redrawStopped && _list.VirtualListSize > 0)
                {
                    _list.EnsureVisible(0);
                }
                _list.VirtualListSize = _model.RowCount;
                SyncSelectionToList(ensureVisible: false);
                RestoreAnchor();
            }
            finally
            {
                if (redrawStopped)
                {
                    _list.EndUpdate();
                }
                _suppressSelection = false;
            }
            _list.Invalidate();
            QueueVisibleWork();
            QueueWatcherSync();
        }

        private FolderNode _anchor;
        private int _anchorOffset;
        private int _topBefore;               // 行の変更の前のいちばん上の行（目印が無いときに戻す位置）
        private FolderNode _toggledNode;      // 次の行の変更で目印にする、利用者が開閉したフォルダ
        private FolderNode _lastExpanded;     // 利用者が最後に開いたフォルダ（その子の読み込みの結果を当てるときも目印にする）

        /// <summary>目印の行を、画面の同じ位置（上からの行数）に戻す。目印が見えなくなっていれば、前のいちばん上の行の位置のままにする。</summary>
        private void RestoreAnchor()
        {
            int topBefore = _topBefore;
            int index = _model.IndexOf(_anchor);
            if (index < 0 && _anchor != null)
            {
                // 目印がたたんだ中に入った: 見えている祖先（たたんだノード）を画面のいちばん上に置く
                for (FolderNode p = _anchor.Parent; p != null && index < 0; p = p.Parent)
                {
                    index = _model.IndexOf(p);
                }
                _anchorOffset = 0;
            }
            _anchor = null;
            if (_model.RowCount == 0)
            {
                return;
            }
            SetTopRow(index >= 0 ? index - _anchorOffset : topBefore);
        }

        /// <summary>
        /// top の行を画面のいちばん上にする（行が足りなければ、いちばん下まで見える位置）。
        /// WinForms の TopItem は今のいちばん上の行からの差の分だけスクロールさせるので使わず、いちばん下へ動かしてから
        /// その行を見えるようにする（上から見えるようにすると、その行がいちばん上になる）。
        /// </summary>
        private void SetTopRow(int top)
        {
            int count = _list.VirtualListSize;
            if (count == 0)
            {
                return;
            }
            top = Math.Min(Math.Max(0, top), count - 1);
            if ((_list.TopItem?.Index ?? 0) == top)
            {
                return;
            }
            _list.EnsureVisible(count - 1);
            _list.EnsureVisible(top);
        }

        /// <summary>画面に見えている行の数（目安）。</summary>
        private int VisibleRowCount()
        {
            int top = _list.TopItem?.Index ?? 0;
            int rowHeight = Math.Max(1, _list.GetItemRect(top).Height);
            return Math.Max(1, _list.ClientSize.Height / rowHeight);
        }

        private void OnNodeChanged(FolderNode node)
        {
            int index = _model.IndexOf(node);
            if (index >= 0 && index < _list.VirtualListSize)
            {
                _list.RedrawItems(index, index, true);
            }
        }

        /// <summary>選んでいるノードの行を、ListView の選択にする（選択の通知は出さない）。</summary>
        private void SyncSelectionToList(bool ensureVisible)
        {
            int index = _model.IndexOf(_selected);
            int current = _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;
            if (index != current)
            {
                _list.SelectedIndices.Clear();
                if (index >= 0)
                {
                    _list.SelectedIndices.Add(index);
                }
            }
            if (index >= 0)
            {
                _list.FocusedItem = _list.Items[index];
                if (ensureVisible)
                {
                    _list.EnsureVisible(index);
                }
            }
        }

        /// <summary>ノードを選ぶ。祖先は展開しておくこと。raise なら NodeSelected を出す。</summary>
        public void Select(FolderNode node, bool raise = true)
        {
            _keySelectTimer.Stop();
            _selected = node;
            _suppressSelection = true;
            try
            {
                SyncSelectionToList(ensureVisible: true);
            }
            finally
            {
                _suppressSelection = false;
            }
            if (raise && node != null)
            {
                NodeSelected?.Invoke(this, new FolderSelectedEventArgs(node, byUser: false));
            }
        }

        private void OnListSelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressSelection || _list.SelectedIndices.Count == 0)
            {
                return;
            }
            if (_renaming != null)
            {
                return;   // 名前の編集を始めると、ListView がその行を選ぶ。選んでいないノードの編集（フォルダの作成。B45）で選択を移さない
            }
            FolderNode node = _model.RowAt(_list.SelectedIndices[0]);
            if (node == null || ReferenceEquals(node, _selected))
            {
                return;
            }
            _selected = node;
            if (_lastInputWasKey)
            {
                _keySelectTimer.Stop();
                _keySelectTimer.Start();
            }
            else
            {
                RaiseSelected(byUser: true);
            }
        }

        private void RaiseSelected(bool byUser)
        {
            if (_selected != null)
            {
                NodeSelected?.Invoke(this, new FolderSelectedEventArgs(_selected, byUser));
            }
        }

        /// <summary>確かめ用: ノードの行の位置。</summary>
        public int RowIndexOfForTest(FolderNode node)
        {
            return _model.IndexOf(node);
        }

        /// <summary>確かめ用: ノードが画面の上から何行目にあるか（見えていなければ -1）。</summary>
        public int ScreenRowOfForTest(FolderNode node)
        {
            int index = _model.IndexOf(node);
            int top = _list.TopItem?.Index ?? 0;
            return index < top || index >= top + VisibleRowCount() ? -1 : index - top;
        }

        /// <summary>確かめ用: index の行が見えるようにスクロールする。</summary>
        public void ScrollToRowForTest(int index)
        {
            _list.EnsureVisible(Math.Min(index, _model.RowCount - 1));
        }

        /// <summary>確かめ用: ツリーの ListView のハンドル（マウス・キーの知らせを送るため）。</summary>
        public IntPtr ListHandleForTest => _list.Handle;

        /// <summary>ノードの行の項目（見た目の確かめ用）。</summary>
        public ListViewItem RowItemForTest(FolderNode node) => MakeRow(node);

        /// <summary>確かめ用: ノードの行の、名前のあたりの点と、展開の印の点（ListView のクライアント座標）。見えていなければ Empty。</summary>
        public (Point Label, Point Glyph) RowPointsForTest(FolderNode node)
        {
            int index = _model.IndexOf(node);
            if (index < 0)
            {
                return (Point.Empty, Point.Empty);
            }
            Rectangle label = _list.GetItemRect(index, ItemBoundsPortion.Label);
            int y = label.Top + label.Height / 2;
            Point glyph = Point.Empty;
            for (int x = 0; x < label.Left; x++)
            {
                if (_list.HitTest(x, y).Location == ListViewHitTestLocations.StateImage)
                {
                    glyph = new Point(x + 4, y);
                    break;
                }
            }
            return (new Point(label.Left + 10, y), glyph);
        }

        /// <summary>インクリメンタルサーチ（見えている行の表示名の先頭で探す）。</summary>
        private void OnSearchForVirtualItem(object sender, SearchForVirtualItemEventArgs e)
        {
            int count = _model.RowCount;
            for (int k = 0; k < count; k++)
            {
                int i = (e.StartIndex + k) % count;
                if (_model.RowAt(i).Item.DisplayName.StartsWith(e.Text, StringComparison.CurrentCultureIgnoreCase))
                {
                    e.Index = i;
                    return;
                }
            }
        }

        private void OnDiagnostic(string message)
        {
            Diagnostic?.Invoke(message);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _keySelectTimer.Dispose();
                _navigateCts?.Cancel();
                WatchChanges = false;
                _refreshTimer.Dispose();
                _drop.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>表示の部品のフォント（ツリーの行の文字）。</summary>
        public override Font Font
        {
            get => base.Font;
            set
            {
                base.Font = value;
                _list.Font = value;
            }
        }
    }
}
