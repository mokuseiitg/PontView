using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// 書庫ファイル。ディスク上の書庫と、書庫の中の書庫（中身をメモリに取り出して開く）の両方を表す。
    /// 子は目録（ArchiveHelper。辞書で階層を組み立て済み）から作る。目録は ArchiveCatalogCache が覚える。
    /// </summary>
    public sealed class ArchiveItem : ViewItem
    {
        /// <summary>ディスク上の書庫。</summary>
        public ArchiveItem(ItemContext context, ViewItem parent, string name, string fullPath, ItemInfo info)
            : base(context, parent, name, fullPath, ViewItemKind.Archive, info)
        {
            OuterIndex = -1;
        }

        /// <summary>書庫の中の書庫。outer はそれを含む書庫、index は outer の中の項目の番号。</summary>
        internal ArchiveItem(ItemContext context, ViewItem parent, string name, string fullPath, ItemInfo info,
            ArchiveItem outer, string innerPath, int index)
            : base(context, parent, name, fullPath, ViewItemKind.Archive, info)
        {
            Outer = outer;
            OuterInnerPath = innerPath;
            OuterIndex = index;
        }

        /// <summary>この書庫を含む書庫。ディスク上の書庫は null。</summary>
        public ArchiveItem Outer { get; }

        /// <summary>Outer の中での内部パス（書庫の中の書庫のとき）。</summary>
        public string OuterInnerPath { get; }

        /// <summary>Outer の中での項目の番号。ディスク上の書庫は -1。</summary>
        public int OuterIndex { get; }

        public override bool IsInArchive => Outer != null;

        public override bool IsRemote => FileSystemItem.IsRemotePath(DiskPath);

        /// <summary>ディスク上の書庫ファイルのパス（書庫の中の書庫は、いちばん外側の書庫のパス）。</summary>
        public string DiskPath => Outer == null ? FullPath : Outer.DiskPath;

        /// <summary>目録を得る（覚えていればそれを、無いか書庫ファイルが変わっていれば読み直す）。背景で読む。</summary>
        public Task<ArchiveHelper> GetCatalogAsync(CancellationToken token)
        {
            return Task.Run(() => Context.Catalogs.Get(this, token), token);
        }

        public override async Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, CancellationToken token)
        {
            ArchiveHelper catalog = await GetCatalogAsync(token).ConfigureAwait(false);
            return ArchiveEntryItem.ChildrenOf(this, this, catalog, "", filter, token);
        }

        /// <summary>書庫の中の項目の FullPath（「書庫の FullPath\内部パス」）。</summary>
        internal string Combine(string innerPath)
        {
            return innerPath.Length == 0 ? FullPath : Path.Join(FullPath, innerPath);
        }
    }
}
