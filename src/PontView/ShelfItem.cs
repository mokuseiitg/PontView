using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚 1 つの閲覧項目（本棚のツリーの最上位。T16 段階 4 の残り）。FullPath は本棚ごとに一意の文字列（保存しない）。
    /// 子は登録項目（登録の順）。種類はシェルの仮想フォルダと同じ扱いにし、ツリーに並べ替えさせない。
    /// </summary>
    public sealed class ShelfItem : ViewItem
    {
        private readonly Func<Shelf, IReadOnlyList<ViewItem>> _entries;

        /// <param name="number">プロセスの中で本棚ごとに振る番号（FullPath に使う）</param>
        /// <param name="entries">本棚の登録項目の閲覧項目を返す（本棚のツリーが、登録項目ごとに同じ項目を返す）</param>
        public ShelfItem(ItemContext context, Shelf shelf, int number, Func<Shelf, IReadOnlyList<ViewItem>> entries)
            : base(context, null, shelf.Name, "::pontview-shelf:" + number, ViewItemKind.ShellRoot, ItemInfo.None)
        {
            Shelf = shelf;
            _entries = entries;
        }

        public Shelf Shelf { get; }

        public override Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, CancellationToken token)
        {
            return Task.FromResult(_entries(Shelf));
        }
    }

    /// <summary>
    /// 本棚の登録項目 1 件の閲覧項目。FullPath は登録のパス、表示名は登録の表示名。種類は、ディスクを読まずにパスの拡張子で決める。
    /// 子は、パスから作った場所（フォルダ・書庫）の子をそのまま返す。場所は一度作ったら覚える（無い・確かめられないと分かったら捨てる）。
    /// </summary>
    public sealed class ShelfEntryItem : ViewItem
    {
        private readonly ViewItemResolver _resolver;
        private ViewItem _target;

        public ShelfEntryItem(ItemContext context, ShelfEntry entry, ViewItemResolver resolver)
            : base(context, null, ShelfEntry.DefaultName(entry.Path), entry.Path,
                context.IsArchiveName(entry.Path) ? ViewItemKind.Archive : ViewItemKind.Folder, ItemInfo.None)
        {
            Entry = entry;
            _resolver = resolver;
            DisplayName = entry.DisplayName;
        }

        public ShelfEntry Entry { get; }

        public override bool IsRemote => FileSystemItem.IsRemotePath(FullPath);

        /// <summary>
        /// 登録のパスの場所（フォルダ表示と同じ、シェルの最上位からの親を持つ項目）。無い・届かないときは null。
        /// 背景で調べる（ネットワークは時間がかかることがある）。
        /// </summary>
        public async Task<ViewItem> GetTargetAsync(CancellationToken token)
        {
            if (_target != null)
            {
                return _target;
            }
            ResolveResult result = await _resolver.ResolveAsync(FullPath, token);
            ViewItem target = result.Complete ? result.Target : null;
            if (target != null && target.IsContainer)
            {
                _target = target;
            }
            return _target;
        }

        /// <summary>覚えた場所を捨てる（無い・確かめられないと分かったとき。戻ったら作り直す）。</summary>
        public void ForgetTarget()
        {
            _target = null;
        }

        public override async Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, CancellationToken token)
        {
            ViewItem target = await GetTargetAsync(token)
                ?? throw new DirectoryNotFoundException($"見つかりません: {FullPath}");
            return await target.GetChildrenAsync(filter, token);
        }
    }
}
