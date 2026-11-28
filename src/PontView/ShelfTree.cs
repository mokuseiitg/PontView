using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚表示のツリー（F32。T16 段階 4 の残りで FolderTree に載せた）。最上位が本棚（<see cref="ShelfItem"/>）、その下が登録項目
    /// （<see cref="ShelfEntryItem"/>）、さらに下は登録項目の中のフォルダ・書庫（フォルダ表示と同じ項目。子は背景で読む）。
    /// 本棚・登録項目の並びは本棚のデータ（ShelfDocument）が正で、変えたら <see cref="Sync"/> でツリーに写す。
    /// </summary>
    public sealed partial class ShelfTree
    {
        /// <summary>ツリーの中のドラッグ（本棚・登録項目の並べ替え）のデータの形式。中身はノード。</summary>
        public const string DragFormat = "PontView.ShelfNode";

        private const string LibrariesParsingName = "::{031E4825-7B94-4dc3-B131-E946B44C8DD5}";   // シェルの「ライブラリ」

        private readonly ItemContext _context;
        private readonly ViewItemResolver _resolver;
        private readonly Dictionary<Shelf, ShelfItem> _shelfItems = new Dictionary<Shelf, ShelfItem>();
        private readonly Dictionary<ShelfEntry, ShelfEntryItem> _entryItems = new Dictionary<ShelfEntry, ShelfEntryItem>();
        private readonly Dictionary<ShelfEntry, FolderNode> _entryNodes = new Dictionary<ShelfEntry, FolderNode>();   // 1,000 件でも、すぐ引けるように
        private readonly Dictionary<ShelfEntry, ShelfEntryState> _states = new Dictionary<ShelfEntry, ShelfEntryState>();
        private ShelfDocument _document = new ShelfDocument();
        private int _nextNumber;
        private int _shelfIcon = -1;
        private bool _suppressSelect;   // 並べ替えなどで選択が一時的に動く間は、選択の通知を出さない

        public ShelfTree(ItemContext context, IconCache icons, Font font)
        {
            _context = context;
            _resolver = new ViewItemResolver(context);
            Tree = new FolderTree
            {
                Context = context,
                Icons = icons,
                Dock = DockStyle.Fill,
                Font = font,
                WatchChanges = true,   // フォルダ表示と同じく、開いているフォルダの外での変更を反映する（要件 8 の 3）
                Hooks = new Hooks(this),
            };
            Tree.NodeSelected += (s, e) =>
            {
                if (!_suppressSelect)
                {
                    NodeSelected?.Invoke(e.Node);
                }
            };
            Tree.LoadFailed += (s, e) => Message?.Invoke($"開けません: {e.Item.DisplayName}（{e.Error.Message}）");
            Tree.ContextMenuRequested += (s, e) =>
            {
                e.Handled = true;   // シェルのメニューではなく、本棚のメニュー
                MenuRequested?.Invoke(Tree.SelectedNode, e.ScreenLocation);   // 右クリックしたノードは選ばれている
            };
            // システムのイメージリストを UI スレッドで先に得てから、ライブラリのアイコンを背景で聞く
            // （プロセスで最初の問い合わせを UI スレッドと作業スレッドで同時に行うと、片方が失敗しうるため）
            _ = icons.SmallImageList;
            _ = LoadShelfIconAsync(icons);
        }

        public FolderTree Tree { get; }

        public FolderNode SelectedNode => Tree.SelectedNode;

        /// <summary>選んでいるノードの属する本棚（無ければ null）。</summary>
        public Shelf SelectedShelf => ShelfOf(Tree.SelectedNode);

        /// <summary>フォルダ表示と同じく、隠しフォルダを出すか。</summary>
        public bool ShowHiddenFolders
        {
            get => Tree.ShowHiddenFolders;
            set => Tree.ShowHiddenFolders = value;
        }

        /// <summary>ノードが選ばれた（利用者の操作・プログラムの選択とも）。null は、選べる本棚が無くなった。</summary>
        public event Action<FolderNode> NodeSelected;

        /// <summary>本棚が展開される（登録項目の存在確認のきっかけ）。</summary>
        public event Action<Shelf> ShelfExpanded;

        /// <summary>まだ応答を確かめていないネットワークの登録項目を、展開しようとした（確認してから開き直す）。</summary>
        public event Action<FolderNode> EntryNeedsProbe;

        /// <summary>ステータスバーに出す知らせ。</summary>
        public event Action<string> Message;

        /// <summary>その場の名前の編集を確定した（本棚の名前・登録項目の表示名・下の階層のディスク上の名前。どれも使う側が変える）。</summary>
        public event Action<FolderNode, string> RenameRequested;

        /// <summary>右クリック（キーでも）。ノードは null なら空白部。</summary>
        public event Action<FolderNode, Point> MenuRequested;

        /// <summary>F5。</summary>
        public event Action<FolderNode> RefreshRequested;

        /// <summary>ドラッグがノード（行の外は null）の上に来た。e.Effect を決める。</summary>
        public event Action<FolderNode, DragEventArgs> NodeDragOver;

        /// <summary>ドロップされた（ノードは行の外なら null）。</summary>
        public event Action<FolderNode, DragEventArgs> NodeDragDrop;

        // ---- 組み立て ----

        /// <summary>本棚の全体を組み立て直す（起動時）。</summary>
        public void Load(ShelfDocument document)
        {
            _document = document;
            _shelfItems.Clear();
            _entryItems.Clear();
            _entryNodes.Clear();
            _states.Clear();
            Tree.SetRoots(document.Shelves.Select(ItemOf).ToList());
            SyncEntries();
        }

        /// <summary>
        /// 本棚のデータ（本棚の並び・登録項目の並び）を、ツリーに写す（追加・削除・並べ替え・パスの変更のあと）。
        /// 同じ本棚・登録項目のノードは保つ（開閉・子・選択）。選んでいたノードが消えたら、同じ本棚・登録項目のノード（別の本棚へ
        /// 動いたもの）、無ければ親か近くの本棚を選び、選択を 1 回だけ知らせる。
        /// </summary>
        public void Sync()
        {
            FolderNode before = Tree.SelectedNode;
            object key = (object)EntryOf(before) ?? (before?.Item as ShelfItem)?.Shelf;
            int shelfIndex = before != null ? IndexOfRoot(RootOf(before)) : -1;
            bool outer = _suppressSelect;
            _suppressSelect = true;
            try
            {
                Tree.ReplaceRoots(_document.Shelves.Select(ItemOf).ToList());
                SyncEntries();
                if (!ReferenceEquals(Tree.SelectedNode, before))
                {
                    FolderNode again = key is ShelfEntry entry ? FindEntryNode(entry) : key is Shelf shelf ? FindShelfNode(shelf) : null;
                    FolderNode next = again ?? Tree.SelectedNode ?? NearRoot(shelfIndex);
                    if (next != null)
                    {
                        Select(next);
                    }
                }
            }
            finally
            {
                _suppressSelect = outer;
            }
            if (!outer && !ReferenceEquals(Tree.SelectedNode, before))
            {
                NodeSelected?.Invoke(Tree.SelectedNode);
            }
        }

        /// <summary>各本棚の子を登録項目の並びにし、登録項目からノードを引く辞書と、外した項目の覚えを作り直す。</summary>
        private void SyncEntries()
        {
            _entryNodes.Clear();
            var present = new HashSet<ShelfEntry>();
            foreach (FolderNode shelfNode in Tree.RootNodes)
            {
                Shelf shelf = ((ShelfItem)shelfNode.Item).Shelf;
                Tree.SetChildren(shelfNode, EntriesOf(shelf));
                foreach (FolderNode child in shelfNode.Children)
                {
                    ShelfEntry entry = ((ShelfEntryItem)child.Item).Entry;
                    _entryNodes[entry] = child;
                    present.Add(entry);
                }
            }
            foreach (ShelfEntry gone in _entryItems.Keys.Where(e => !present.Contains(e)).ToList())
            {
                _entryItems.Remove(gone);
                _states.Remove(gone);
            }
            foreach (Shelf gone in _shelfItems.Keys.Where(s => !_document.Shelves.Contains(s)).ToList())
            {
                _shelfItems.Remove(gone);
            }
        }

        private ShelfItem ItemOf(Shelf shelf)
        {
            if (!_shelfItems.TryGetValue(shelf, out ShelfItem item))
            {
                item = new ShelfItem(_context, shelf, ++_nextNumber, EntriesOf);
                _shelfItems[shelf] = item;
            }
            item.DisplayName = shelf.Name;
            return item;
        }

        private IReadOnlyList<ViewItem> EntriesOf(Shelf shelf)
        {
            return shelf.Entries.Select(e => (ViewItem)EntryItemOf(e)).ToList();
        }

        /// <summary>登録項目の閲覧項目（登録項目ごとに同じものを返す。パスが変わったら作り直す）。</summary>
        public ShelfEntryItem EntryItemOf(ShelfEntry entry)
        {
            if (!_entryItems.TryGetValue(entry, out ShelfEntryItem item)
                || !string.Equals(item.FullPath, entry.Path, StringComparison.Ordinal))
            {
                item = new ShelfEntryItem(_context, entry, _resolver);
                _entryItems[entry] = item;
            }
            item.DisplayName = entry.DisplayName;
            return item;
        }

        /// <summary>本棚の名前・登録項目の表示名を変えたあと、ノードの文字を合わせる。</summary>
        public void NameChanged(FolderNode node)
        {
            switch (node?.Item)
            {
                case ShelfItem shelf:
                    shelf.DisplayName = shelf.Shelf.Name;
                    break;
                case ShelfEntryItem entry:
                    entry.DisplayName = entry.Entry.DisplayName;
                    break;
            }
            Tree.UpdateLook(node);
        }

        // ---- 選ぶ・開く ----

        /// <summary>ノードを選ぶ（祖先を開いてから）。今選んでいるノードなら、選択の通知は出さない。</summary>
        public void Select(FolderNode node)
        {
            if (node == null)
            {
                return;
            }
            var ancestors = new Stack<FolderNode>();
            for (FolderNode p = node.Parent; p != null; p = p.Parent)
            {
                ancestors.Push(p);
            }
            foreach (FolderNode p in ancestors)
            {
                Tree.Expand(p);
            }
            Tree.Select(node, raise: !ReferenceEquals(node, Tree.SelectedNode));
        }

        public void Expand(FolderNode node)
        {
            Tree.Expand(node);
        }

        public void BeginRename(FolderNode node)
        {
            Tree.BeginRename(node);
        }

        public void Focus()
        {
            Tree.FocusTree();
        }

        /// <summary>選択の通知を出さずに action を行う（名前の変更のあと、選び直す前のノードの組み替え。F49）。</summary>
        public void WithoutSelectEvents(Action action)
        {
            bool old = _suppressSelect;
            _suppressSelect = true;
            try
            {
                action();
            }
            finally
            {
                _suppressSelect = old;
            }
        }

        /// <summary>子を読み直す（更新・削除のあと）。本棚と、まだ子を読んでいないノードは何もしない。</summary>
        public void Reload(FolderNode node)
        {
            if (node != null && !(node.Item is ShelfItem) && node.LoadState != NodeLoadState.NotLoaded)
            {
                Tree.RefreshNode(node);
            }
        }

        // ---- 登録項目の状態 ----

        public ShelfEntryState GetState(ShelfEntry entry)
        {
            return _states.TryGetValue(entry, out ShelfEntryState state) ? state : ShelfEntryState.Unknown;
        }

        /// <summary>存在確認の結果を覚え、ノードを灰色にする・戻す。</summary>
        public void SetState(ShelfEntry entry, ShelfEntryState state)
        {
            _states[entry] = state;
            if (state != ShelfEntryState.Exists && _entryItems.TryGetValue(entry, out ShelfEntryItem item))
            {
                item.ForgetTarget();   // 消えた場所の項目は使わない（戻ったら作り直す）
            }
            Tree.UpdateLook(FindEntryNode(entry));
        }

        /// <summary>登録項目の場所（シェルの最上位からの親を持つ項目）。無い・届かないときは null。背景で調べる。</summary>
        public Task<ViewItem> ResolveAsync(ShelfEntry entry)
        {
            return EntryItemOf(entry).GetTargetAsync(CancellationToken.None);
        }

        // ---- アイコン（システムのイメージリストの番号） ----

        /// <summary>登録項目のアイコン。ディスクを読まず、フォルダか、書庫の拡張子で決める。</summary>
        public int EntryIcon(ShelfEntry entry, bool open = false)
        {
            return Tree.Icons.GetQuick(EntryItemOf(entry), open).Index;
        }

        /// <summary>本棚のアイコン（シェルの「ライブラリ」）を背景で取る。取れるまでと、取れないときはフォルダのアイコン。</summary>
        private async Task LoadShelfIconAsync(IconCache icons)
        {
            try
            {
                var libraries = new ShellRootItem(_context, null, "", LibrariesParsingName, network: false);
                ItemIconResult result = await icons.QueryItemAsync(libraries, false, CancellationToken.None);
                _shelfIcon = result.Icon.Index;
                foreach (FolderNode node in Tree.RootNodes)
                {
                    Tree.UpdateLook(node);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("ShelfTree", $"ライブラリのアイコンを取れません: {ex.Message}");
            }
        }

        private int ShelfIcon(ShelfItem item)
        {
            return _shelfIcon >= 0 ? _shelfIcon : Tree.Icons.GetQuick(item).Index;
        }
    }
}
