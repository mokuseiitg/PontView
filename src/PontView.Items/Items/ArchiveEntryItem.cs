using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// 書庫の中のフォルダ・ファイル。FullPath は「書庫の FullPath\内部パス」。
    /// 書庫の中の書庫は、この型ではなく ArchiveItem（Outer つき）で表す。
    /// </summary>
    public sealed class ArchiveEntryItem : ViewItem
    {
        internal ArchiveEntryItem(ItemContext context, ViewItem parent, ArchiveItem archive, ArchiveInfo entry)
            : base(context, parent, entry.Name, archive.Combine(entry.Path),
                  entry.IsDirectory ? ViewItemKind.ArchiveFolder : ViewItemKind.ArchiveFile, ToInfo(entry))
        {
            Archive = archive;
            InnerPath = entry.Path;
            EntryIndex = entry.Index;
        }

        /// <summary>この項目を含む書庫。</summary>
        public ArchiveItem Archive { get; }

        /// <summary>書庫の中の絶対パス（区切りは \、先頭に区切りなし）。</summary>
        public string InnerPath { get; }

        /// <summary>書庫の中の項目の番号（取り出しに使う）。目録に無く補ったフォルダは負。</summary>
        public int EntryIndex { get; }

        public override bool IsInArchive => true;

        public override bool IsRemote => Archive.IsRemote;

        public override async Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, CancellationToken token)
        {
            if (Kind != ViewItemKind.ArchiveFolder)
            {
                return Array.Empty<ViewItem>();
            }
            ArchiveHelper catalog = await Archive.GetCatalogAsync(token).ConfigureAwait(false);
            return ChildrenOf(this, Archive, catalog, InnerPath, filter, token);
        }

        /// <summary>
        /// 目録の 1 つのフォルダの直下を、閲覧項目にする。書庫の拡張子のファイルは、書庫の中の書庫（ArchiveItem）にする。
        /// 隠し属性は書庫の中では見ない（今の版と同じ）。
        /// </summary>
        internal static IReadOnlyList<ViewItem> ChildrenOf(ViewItem parent, ArchiveItem archive, ArchiveHelper catalog,
            string innerFolder, ChildFilter filter, CancellationToken token)
        {
            bool wantContainers = (filter & ChildFilter.Containers) != 0;
            bool wantFiles = (filter & ChildFilter.Files) != 0;
            var list = new List<ViewItem>();
            if (wantContainers)
            {
                foreach (ArchiveInfo folder in catalog.GetFolders(innerFolder))
                {
                    list.Add(new ArchiveEntryItem(parent.Context, parent, archive, folder));
                }
            }
            token.ThrowIfCancellationRequested();
            foreach (ArchiveInfo file in catalog.GetNonfolders(innerFolder))
            {
                if (parent.Context.IsArchiveName(file.Name))
                {
                    if (wantContainers)
                    {
                        list.Add(new ArchiveItem(parent.Context, parent, file.Name, archive.Combine(file.Path), ToInfo(file),
                            archive, file.Path, file.Index));
                    }
                }
                else if (wantFiles)
                {
                    list.Add(new ArchiveEntryItem(parent.Context, parent, archive, file));
                }
            }
            token.ThrowIfCancellationRequested();
            return list;
        }

        internal static ItemInfo ToInfo(ArchiveInfo entry)
        {
            // 目録の日時は、無い（補ったフォルダ・形式による）と DateTime の最小値になる
            DateTime? modified = entry.LastWriteTime > DateTime.MinValue ? entry.LastWriteTime : null;
            DateTime? created = entry.CreationTime > DateTime.MinValue ? entry.CreationTime : null;
            return new ItemInfo(entry.IsDirectory ? -1 : (long)entry.Size, modified, created,
                entry.IsDirectory ? FileAttributes.Directory : FileAttributes.Normal);
        }
    }
}
