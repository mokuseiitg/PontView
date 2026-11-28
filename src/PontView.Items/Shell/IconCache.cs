using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using static PontView.Items.ShellNative;

namespace PontView.Items
{
    /// <summary>アイコン（システムのイメージリストの番号）と、重ねる印の番号（0 は無し。1〜15 の重なりの番号）。</summary>
    public readonly record struct IconInfo(int Index, int Overlay)
    {
        public static readonly IconInfo None = new IconInfo(-1, 0);
    }

    /// <summary>項目ごとに問い合わせた結果（アイコンと、シェルの表示名。表示名を聞かなかったときは null）。</summary>
    public readonly record struct ItemIconResult(IconInfo Icon, string DisplayName);

    /// <summary>
    /// アイコンを OS（シェル）から取り、覚える（T16 の要件 4.6）。すべて OS から取るが、ディスクに触る問い合わせは要るものだけにする。
    /// (A) 拡張子で決まるもの: 拡張子ごとに 1 回（ファイルを開かない）。(B) ファイルごとに違うもの（.exe・.lnk・desktop.ini のフォルダ）:
    /// 見えている行だけ項目ごとに背景で。(C) シェルの仮想フォルダ: シェルの作業スレッドで。どのスレッドから呼んでもよい。
    /// </summary>
    public sealed class IconCache
    {
        private const int ItemLimit = 10000;   // (B) の覚えの上限。超えたら全部捨てる（見えている行だけ聞き直せば済む）

        private readonly object _lock = new object();
        private readonly Dictionary<string, (IconInfo Icon, IconInfo Open, string TypeName)> _byExt =
            new Dictionary<string, (IconInfo, IconInfo, string)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (bool PerItem, bool Shortcut)> _extKinds =
            new Dictionary<string, (bool, bool)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (DateTime? Modified, bool Open, ItemIconResult Result)> _byItem =
            new Dictionary<string, (DateTime?, bool, ItemIconResult)>(StringComparer.OrdinalIgnoreCase);
        private (IconInfo Icon, IconInfo Open, string TypeName)? _folder;
        private IntPtr _imageList;
        private bool _folderFailureLogged;

        /// <summary>システムの小さいアイコンのイメージリストのハンドル（UI の部品に付ける。解放しない）。</summary>
        public IntPtr SmallImageList
        {
            get
            {
                if (_imageList == IntPtr.Zero)
                {
                    GetFolder();   // 最初の問い合わせの戻り値がイメージリストのハンドル
                }
                return _imageList;
            }
        }

        /// <summary>
        /// (A) ディスクに触らずに分かるアイコン。フォルダ・書庫・拡張子で決まるファイル、(B) の項目の仮のアイコンにも使う。
        /// シェルの仮想フォルダは、フォルダのアイコンを仮に返す（本物は QueryItemAsync で）。
        /// </summary>
        public IconInfo GetQuick(ViewItem item, bool open = false)
        {
            var entry = item.Kind == ViewItemKind.Folder || item.Kind == ViewItemKind.ArchiveFolder || item.Kind == ViewItemKind.ShellRoot
                ? GetFolder()
                : GetExtension(item.Extension);
            return open ? entry.Open : entry.Icon;
        }

        /// <summary>種類の名前（一覧の「種類」の列）。拡張子ごと・フォルダは 1 つ。</summary>
        public string GetTypeName(ViewItem item)
        {
            return item.IsContainer && item.Kind != ViewItemKind.Archive ? GetFolder().TypeName : GetExtension(item.Extension).TypeName;
        }

        /// <summary>
        /// (B)・(C) 項目ごとの問い合わせが要るか。ネットワーク越し・書庫の中は要らない（(A) で済ませる）。
        /// フォルダは、シェルが desktop.ini を読む条件（読み取り専用かシステムの属性）のときだけ。
        /// </summary>
        public bool NeedsItemQuery(ViewItem item)
        {
            if (item.Kind == ViewItemKind.ShellRoot)
            {
                return true;
            }
            if (item.IsInArchive || item.IsRemote)
            {
                return false;
            }
            if (item.PreferShellIcon)
            {
                return true;   // シェルの列挙から作った項目（ダウンロード・デスクトップなど）
            }
            if (item.Kind == ViewItemKind.Folder)
            {
                // 属性の分からない項目（シェルから作ったもの）は、ドライブの根だけ聞く
                return (item.Info.Attributes & (FileAttributes.ReadOnly | FileAttributes.System)) != 0
                    || item.FullPath.Length == 3;
            }
            return item.Kind == ViewItemKind.File && GetExtensionKind(item.Extension).PerItem;
        }

        /// <summary>
        /// (B)・(C) 項目ごとに問い合わせる。フォルダとシェルの項目は表示名も返す（desktop.ini のローカライズされた名前など）。
        /// ファイルシステムはスレッドプール、シェルの仮想フォルダはシェルの作業スレッドで聞く。覚えていればすぐ返す。
        /// </summary>
        public Task<ItemIconResult> QueryItemAsync(ViewItem item, bool open, CancellationToken token)
        {
            lock (_lock)
            {
                if (_byItem.TryGetValue(item.FullPath, out var hit) && hit.Open == open && hit.Modified == item.Info.Modified)
                {
                    return Task.FromResult(hit.Result);
                }
            }
            bool wantName = item.IsContainer;
            if (item is ShellRootItem shell)
            {
                ShellWorker worker = shell.IsRemote ? item.Context.NetworkShell : item.Context.Shell;
                return worker.RunAsync(_ => Remember(item, open, QueryParsingName(shell.ParsingName, open)), token);
            }
            bool shortcut = item.Kind == ViewItemKind.File && GetExtensionKind(item.Extension).Shortcut;
            return Task.Run(() => Remember(item, open, QueryPath(item.FullPath, open, wantName, shortcut)), token);
        }

        private ItemIconResult Remember(ViewItem item, bool open, ItemIconResult result)
        {
            lock (_lock)
            {
                if (_byItem.Count >= ItemLimit)
                {
                    _byItem.Clear();
                }
                _byItem[item.FullPath] = (item.Info.Modified, open, result);
            }
            return result;
        }

        private (IconInfo Icon, IconInfo Open, string TypeName) GetFolder()
        {
            lock (_lock)
            {
                if (_folder != null)
                {
                    return _folder.Value;
                }
                IconInfo icon = QueryByAttributes("folder", FileAttributeDirectory, 0, out string typeName);
                IconInfo openIcon = QueryByAttributes("folder", FileAttributeDirectory, ShgfiOpenIcon, out _);
                if (icon.Index < 0)
                {
                    // 失敗は覚えない（覚えると、イメージリストのハンドルが 0 のまま戻らず、ツリー・一覧にアイコンが出なくなる）。次に聞き直す
                    if (!_folderFailureLogged)
                    {
                        _folderFailureLogged = true;
                        System.Diagnostics.Trace.WriteLine("[IconCache] フォルダのアイコンを得られない（次に聞き直す）");
                    }
                    return (icon, openIcon, typeName);
                }
                _folder = (icon, openIcon, typeName);
                return _folder.Value;
            }
        }

        private (IconInfo Icon, IconInfo Open, string TypeName) GetExtension(string extension)
        {
            lock (_lock)
            {
                if (!_byExt.TryGetValue(extension, out var entry))
                {
                    uint extra = GetExtensionKind(extension).Shortcut ? ShgfiLinkOverlay : 0;
                    IconInfo icon = QueryByAttributes("file" + extension, FileAttributeNormal, extra, out string typeName);
                    entry = (icon, icon, typeName);
                    _byExt[extension] = entry;
                }
                return entry;
            }
        }

        /// <summary>
        /// 拡張子の登録を OS から読み、項目ごとに聞く必要があるか（DefaultIcon が %1・アイコン ハンドラーがある）と、
        /// ショートカットか（IsShortcut）を決める。決め打ちの一覧は持たない。
        /// </summary>
        private (bool PerItem, bool Shortcut) GetExtensionKind(string extension)
        {
            lock (_lock)
            {
                if (_extKinds.TryGetValue(extension, out var kind))
                {
                    return kind;
                }
                kind = extension.Length == 0 ? (false, false) : ReadExtensionKind(extension);
                _extKinds[extension] = kind;
                return kind;
            }
        }

        private static (bool PerItem, bool Shortcut) ReadExtensionKind(string extension)
        {
            bool perItem = HasKey(Registry.ClassesRoot, extension + @"\shellex\IconHandler")
                || HasKey(Registry.ClassesRoot, @"SystemFileAssociations\" + extension + @"\shellex\IconHandler");
            bool shortcut = false;
            string progId = ReadUserChoice(extension) ?? ReadDefault(Registry.ClassesRoot, extension);
            if (!string.IsNullOrEmpty(progId))
            {
                string defaultIcon = ReadDefault(Registry.ClassesRoot, progId + @"\DefaultIcon") ?? "";
                perItem |= defaultIcon.Contains("%1") || HasKey(Registry.ClassesRoot, progId + @"\shellex\IconHandler");
                using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(progId))
                {
                    shortcut = key?.GetValue("IsShortcut") != null;
                }
            }
            return (perItem, shortcut);
        }

        private static string ReadUserChoice(string extension)
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path + extension + @"\UserChoice"))
            {
                return key?.GetValue("ProgId") as string;
            }
        }

        private static string ReadDefault(RegistryKey root, string path)
        {
            using (RegistryKey key = root.OpenSubKey(path))
            {
                return key?.GetValue("") as string;
            }
        }

        private static bool HasKey(RegistryKey root, string path)
        {
            using (RegistryKey key = root.OpenSubKey(path))
            {
                return key != null;
            }
        }

        /// <summary>(A) 属性だけで問い合わせる（ファイルを開かない）。重なりの印は上位 8 ビットで返る。</summary>
        private IconInfo QueryByAttributes(string name, uint attributes, uint extraFlags, out string typeName)
        {
            var info = new SHFILEINFOW();
            uint flags = ShgfiUseFileAttributes | ShgfiSysIconIndex | ShgfiSmallIcon | ShgfiTypeName | extraFlags;
            if ((extraFlags & ShgfiLinkOverlay) != 0)
            {
                flags |= ShgfiIcon | ShgfiOverlayIndex;   // 重なりの番号は SHGFI_ICON と一緒のときだけ返る
            }
            IntPtr list = SHGetFileInfo(name, attributes, ref info, SizeOfInfo, flags);
            typeName = info.szTypeName ?? "";
            if (list == IntPtr.Zero)
            {
                return IconInfo.None;
            }
            if ((flags & ShgfiIcon) == 0 && _imageList == IntPtr.Zero)
            {
                _imageList = list;
            }
            return ToIconInfo(ref info);
        }

        /// <summary>(B) パスで問い合わせる（ディスクを読む）。ショートカットは矢印の重なりの番号も得る。</summary>
        private static ItemIconResult QueryPath(string path, bool open, bool wantName, bool shortcut)
        {
            var info = new SHFILEINFOW();
            uint flags = ShgfiSysIconIndex | ShgfiSmallIcon | (open ? ShgfiOpenIcon : 0) | (wantName ? ShgfiDisplayName : 0)
                | (shortcut ? ShgfiIcon | ShgfiOverlayIndex | ShgfiLinkOverlay : 0);   // 重なりの番号は SHGFI_ICON と一緒のときだけ返る
            if (SHGetFileInfo(path, 0, ref info, SizeOfInfo, flags) == IntPtr.Zero)
            {
                return new ItemIconResult(IconInfo.None, null);
            }
            return new ItemIconResult(ToIconInfo(ref info), wantName ? info.szDisplayName : null);
        }

        /// <summary>(C) シェルの解析名（::{GUID}・\\SERVER）で問い合わせる。シェルの作業スレッドで呼ぶ。</summary>
        private static ItemIconResult QueryParsingName(string parsingName, bool open)
        {
            if (SHParseDisplayName(parsingName, IntPtr.Zero, out IntPtr pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
            {
                return new ItemIconResult(IconInfo.None, null);
            }
            try
            {
                var info = new SHFILEINFOW();
                uint flags = ShgfiPidl | ShgfiSysIconIndex | ShgfiSmallIcon | ShgfiDisplayName | (open ? ShgfiOpenIcon : 0);
                return SHGetFileInfo(pidl, 0, ref info, SizeOfInfo, flags) == IntPtr.Zero
                    ? new ItemIconResult(IconInfo.None, null)
                    : new ItemIconResult(ToIconInfo(ref info), info.szDisplayName);
            }
            finally
            {
                CoTaskMemFree(pidl);
            }
        }

        private static IconInfo ToIconInfo(ref SHFILEINFOW info)
        {
            if (info.hIcon != IntPtr.Zero)
            {
                DestroyIcon(info.hIcon);   // 重なりの番号を得るために作らせたアイコン。使わない
            }
            return new IconInfo(info.iIcon & 0x00FFFFFF, (info.iIcon >> 24) & 0xFF);
        }
    }
}
