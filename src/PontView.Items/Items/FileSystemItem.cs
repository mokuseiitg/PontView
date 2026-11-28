using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// ファイルシステムのフォルダ・ファイル（ドライブ・共有の根を含む）。子は .NET の列挙で読み、シェルを通さない。
    /// 長いパス（260 文字超）でも動く（.NET が \\?\ を付ける）。書庫の拡張子のファイルは ArchiveItem として返す。
    /// </summary>
    public sealed class FileSystemItem : ViewItem
    {
        // ドライブ文字 → ネットワークのドライブか（DriveInfo は呼ぶたびに問い合わせるので覚える）
        private static readonly ConcurrentDictionary<char, bool> s_remoteDrives = new ConcurrentDictionary<char, bool>();

        public FileSystemItem(ItemContext context, ViewItem parent, string fullPath, string name, ViewItemKind kind, ItemInfo info)
            : base(context, parent, name, fullPath, kind, info)
        {
        }

        public override bool IsRemote => IsRemotePath(FullPath);

        /// <summary>列挙で得た情報から項目を作る。書庫の拡張子のファイルは ArchiveItem。</summary>
        public static ViewItem FromInfo(ItemContext context, ViewItem parent, FileSystemInfo fsi)
        {
            var info = new ItemInfo(fsi is FileInfo f ? f.Length : -1, fsi.LastWriteTime, fsi.CreationTime, fsi.Attributes);
            if ((fsi.Attributes & FileAttributes.Directory) != 0)
            {
                return new FileSystemItem(context, parent, fsi.FullName, fsi.Name, ViewItemKind.Folder, info);
            }
            if (context.IsArchiveName(fsi.Name))
            {
                return new ArchiveItem(context, parent, fsi.Name, fsi.FullName, info);
            }
            return new FileSystemItem(context, parent, fsi.FullName, fsi.Name, ViewItemKind.File, info);
        }

        /// <summary>
        /// パスから項目を作る（存在を確かめ、属性・日時を読む）。無ければ null。
        /// ドライブ・共有の根は、名前をパスそのものにする（表示名は呼ぶ側がシェルの名前に差し替える）。
        /// </summary>
        public static ViewItem FromPath(ItemContext context, ViewItem parent, string fullPath)
        {
            var dir = new DirectoryInfo(fullPath);
            if (dir.Exists)
            {
                if (dir.Parent == null)
                {
                    // ドライブ・共有の根（"D:\"・"\\server\share\"）。区切りを付けた形にそろえる
                    string root = dir.FullName.EndsWith("\\") ? dir.FullName : dir.FullName + "\\";
                    string trimmed = root.TrimEnd('\\');
                    string name = trimmed.StartsWith(@"\\", StringComparison.Ordinal)
                        ? trimmed.Substring(trimmed.LastIndexOf('\\') + 1)   // 共有は共有名
                        : trimmed;                                            // ドライブは "D:"
                    var info = new ItemInfo(-1, null, null, FileAttributes.Directory);
                    return new FileSystemItem(context, parent, root, name, ViewItemKind.Folder, info);
                }
                return FromInfo(context, parent, dir);
            }
            var file = new FileInfo(fullPath);
            return file.Exists ? FromInfo(context, parent, file) : null;
        }

        /// <summary>
        /// フォルダの直下から、名前の一致する項目を 1 つ探す（大文字・小文字を区別しない）。名前は実際の綴りで返す。
        /// 列挙のパターンに名前そのものを渡すので、直下の全部は読まない。無ければ null。
        /// </summary>
        public static ViewItem FindChild(ItemContext context, ViewItem parent, string folderPath, string name)
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = 0,
                MatchType = MatchType.Simple,
                MatchCasing = MatchCasing.CaseInsensitive,
            };
            foreach (FileSystemInfo fsi in new DirectoryInfo(folderPath).EnumerateFileSystemInfos(name, options))
            {
                return FromInfo(context, parent, fsi);
            }
            return null;
        }

        public override Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, CancellationToken token)
        {
            if (Kind != ViewItemKind.Folder)
            {
                return Task.FromResult<IReadOnlyList<ViewItem>>(Array.Empty<ViewItem>());
            }
            return Task.Run(() => Enumerate(filter, token), token);
        }

        /// <summary>直下を列挙する（背景のスレッドで呼ぶ）。</summary>
        private IReadOnlyList<ViewItem> Enumerate(ChildFilter filter, CancellationToken token)
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false,
                // 隠しを出さないときは隠し属性を飛ばす（システム属性だけの項目は出す。エクスプローラの既定と同じ）
                AttributesToSkip = (filter & ChildFilter.Hidden) != 0 ? 0 : FileAttributes.Hidden,
            };
            bool wantContainers = (filter & ChildFilter.Containers) != 0;
            bool wantFiles = (filter & ChildFilter.Files) != 0;
            var list = new List<ViewItem>();
            int n = 0;
            foreach (FileSystemInfo fsi in new DirectoryInfo(FullPath).EnumerateFileSystemInfos("*", options))
            {
                if ((++n & 0xFF) == 0)
                {
                    token.ThrowIfCancellationRequested();
                }
                ViewItem item = FromInfo(Context, this, fsi);
                if (item.IsContainer ? wantContainers : wantFiles)
                {
                    list.Add(item);
                }
            }
            token.ThrowIfCancellationRequested();
            return list;
        }

        /// <summary>UNC のパス、またはネットワークのドライブの上のパスか。</summary>
        public static bool IsRemotePath(string path)
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return true;
            }
            if (path.Length < 2 || path[1] != ':')
            {
                return false;
            }
            char letter = char.ToUpperInvariant(path[0]);
            return s_remoteDrives.GetOrAdd(letter, l =>
            {
                try
                {
                    return new DriveInfo(l.ToString()).DriveType == DriveType.Network;
                }
                catch (ArgumentException)
                {
                    return false;   // ドライブ文字でない
                }
            });
        }
    }
}
