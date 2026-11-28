using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Vanara.Windows.Shell;

namespace PontView.Items
{
    /// <summary>
    /// シェルの項目（Vanara の ShellItem）を閲覧項目にする。シェルの作業スレッド（STA）からだけ呼ぶ。
    /// ファイルシステムの項目はディスクに触らず、シェルの属性だけで種類を決める（列挙を遅くしない）。
    /// </summary>
    internal static class ShellChildren
    {
        /// <summary>シェルの仮想フォルダの直下を列挙する。onItem があれば、項目が 1 件届くたびに呼ぶ（届いた順に出す。T20）。</summary>
        public static IReadOnlyList<ViewItem> Enumerate(ShellRootItem parent, ChildFilter filter, bool network, CancellationToken token,
            Action<ViewItem> onItem = null)
        {
            bool wantContainers = (filter & ChildFilter.Containers) != 0;
            bool wantFiles = (filter & ChildFilter.Files) != 0;
            var flags = FolderItemFilter.Folders;
            if (wantFiles)
            {
                flags |= FolderItemFilter.NonFolders;
            }
            if ((filter & ChildFilter.Hidden) != 0)
            {
                flags |= FolderItemFilter.IncludeHidden;
            }
            var list = new List<ViewItem>();
            using (ShellFolder folder = OpenFolder(parent.ParsingName))
            {
                foreach (ShellItem child in folder.EnumerateChildren(flags))
                {
                    using (child)
                    {
                        token.ThrowIfCancellationRequested();
                        ViewItem item = ToViewItem(parent.Context, parent, child, network);
                        if (item != null && (item.IsContainer ? wantContainers : wantFiles))
                        {
                            list.Add(item);
                            onItem?.Invoke(item);
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// シェルの項目を閲覧項目にする。ファイルシステムの項目は FileSystemItem・ArchiveItem（表示名はシェルの名前）、
        /// サーバー（\\SERVER）と仮想フォルダは ShellRootItem。どれでもない仮想の項目（コントロール パネルの項目など）は null。
        /// </summary>
        public static ViewItem ToViewItem(ItemContext context, ViewItem parent, ShellItem child, bool network)
        {
            string parsing = child.ParsingName ?? "";
            string name = child.Name ?? parsing;
            bool isFolder = IsDriveRoot(parsing) || HasAttribute(child, ShellItemAttribute.Folder);   // メディアの無いドライブは属性を聞けない
            bool isStream = HasAttribute(child, ShellItemAttribute.Stream);   // zip など、ファイルなのにフォルダとして見えるもの

            if (IsUncServer(parsing))
            {
                return new ShellRootItem(context, parent, name, parsing, network: true);
            }
            if (IsFileSystemPath(parsing))
            {
                ViewItem item;
                if (isFolder && !isStream)
                {
                    string path = IsDriveRoot(parsing) ? parsing.Substring(0, 2) + "\\" : parsing;
                    string trimmed = path.TrimEnd('\\');
                    string fileName = Path.GetFileName(trimmed);   // ドライブの根は "" になるので "D:" にする
                    item = new FileSystemItem(context, parent, path, fileName.Length > 0 ? fileName : trimmed,
                        ViewItemKind.Folder, new ItemInfo(-1, null, null, FileAttributes.Directory));
                }
                else if (context.IsArchiveName(parsing))
                {
                    item = new ArchiveItem(context, parent, Path.GetFileName(parsing), parsing, ItemInfo.None);
                }
                else
                {
                    item = new FileSystemItem(context, parent, parsing, Path.GetFileName(parsing), ViewItemKind.File, ItemInfo.None);
                }
                item.DisplayName = name;
                item.PreferShellIcon = true;   // 既知のフォルダ・ドライブなど、専用のアイコンを持つことが多い
                return item;
            }
            if (isFolder && !isStream)
            {
                return new ShellRootItem(context, parent, name, parsing, network);
            }
            return null;
        }

        /// <summary>
        /// 解析名からシェルのフォルダを開く。"::{GUID}" で開けないもの（クイック アクセスなど）は "shell:::{GUID}" でも試す。
        /// Vanara は Win32 由来の失敗（0x8007xxxx）を Win32Exception で投げるので、COMException と共通の親 ExternalException で受ける。
        /// </summary>
        public static ShellFolder OpenFolder(string parsingName)
        {
            try
            {
                return new ShellFolder(parsingName);
            }
            catch (Exception ex) when (parsingName.StartsWith("::", StringComparison.Ordinal)
                && (ex is System.Runtime.InteropServices.ExternalException || ex is ArgumentException || ex is FileNotFoundException))
            {
                return new ShellFolder("shell:" + parsingName);
            }
        }

        /// <summary>
        /// 属性を 1 つ問い合わせる。項目によっては問い合わせ自体が失敗する（メディアの無い光学ドライブなどで E_FAIL）ので、
        /// 失敗は「その属性なし」として扱う。
        /// </summary>
        private static bool HasAttribute(ShellItem item, ShellItemAttribute attribute)
        {
            try
            {
                return (item.IShellItem.GetAttributes((Vanara.PInvoke.Shell32.SFGAO)attribute) & (Vanara.PInvoke.Shell32.SFGAO)attribute) != 0;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return false;
            }
        }

        /// <summary>ドライブ（"X:\"・"X:"）・共有（\\server\share…）・その下のパスか。</summary>
        public static bool IsFileSystemPath(string parsing)
        {
            if (parsing.Length >= 2 && parsing[1] == ':' && char.IsLetter(parsing[0]))
            {
                return true;
            }
            if (parsing.StartsWith(@"\\", StringComparison.Ordinal) && !parsing.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                // \\server\share 以上の深さなら共有の中
                int sep = parsing.IndexOf('\\', 2);
                return sep > 2 && sep < parsing.Length - 1;
            }
            return false;
        }

        /// <summary>サーバーだけの UNC（\\SERVER）か。</summary>
        public static bool IsUncServer(string parsing)
        {
            if (!parsing.StartsWith(@"\\", StringComparison.Ordinal) || parsing.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return false;
            }
            string rest = parsing.Substring(2).TrimEnd('\\');
            return rest.Length > 0 && rest.IndexOf('\\') < 0;
        }

        /// <summary>ドライブの根（"X:\"・"X:"）か。</summary>
        public static bool IsDriveRoot(string parsing)
        {
            return parsing.Length >= 2 && parsing.Length <= 3 && parsing[1] == ':' && char.IsLetter(parsing[0])
                && (parsing.Length == 2 || parsing[2] == '\\');
        }
    }
}
