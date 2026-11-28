using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;
using Vanara.Windows.Shell;

namespace PontView.Items
{
    /// <summary>パスから項目を作った結果。</summary>
    public sealed class ResolveResult
    {
        internal ResolveResult(IReadOnlyList<ViewItem> chain, bool complete)
        {
            Chain = chain;
            Complete = complete;
        }

        /// <summary>最上位（PC・ネットワークなど）から目的までの経路。見つからなかったときは、見つかったところまで。</summary>
        public IReadOnlyList<ViewItem> Chain { get; }

        /// <summary>目的まで見つかったか。</summary>
        public bool Complete { get; }

        /// <summary>経路の最後の項目（目的、または見つかったところまでの最後）。経路が空なら null。</summary>
        public ViewItem Target => Chain.Count > 0 ? Chain[Chain.Count - 1] : null;
    }

    /// <summary>
    /// パスから、最上位から目的までの項目の経路を作る（T16。今の CShItem.GetCShItem・ArchivePathResolver の代わり）。
    /// 経路の各階層の兄弟は列挙しない（ドライブ → PC の下、UNC → ネットワーク → サーバー → 共有、書庫の中 → 書庫で区切る）。
    /// 存在の確かめは .NET で行うので、長いパスでも動く。
    /// </summary>
    public sealed class ViewItemResolver
    {
        private const string DesktopParsingName = "::{00021400-0000-0000-C000-000000000046}";   // CLSID_ShellDesktop

        private readonly ItemContext _context;
        private readonly ConcurrentDictionary<string, ShellRootItem> _roots = new ConcurrentDictionary<string, ShellRootItem>(StringComparer.OrdinalIgnoreCase);
        private volatile Dictionary<char, string> _driveNames;

        public ViewItemResolver(ItemContext context)
        {
            _context = context;
        }

        /// <summary>パス（ファイルシステム・書庫の中・シェルの解析名）から経路を作る。背景で調べる。</summary>
        public async Task<ResolveResult> ResolveAsync(string path, CancellationToken token)
        {
            path = (path ?? "").Trim().Replace('/', '\\');
            if (string.Equals(path, DesktopParsingName, StringComparison.OrdinalIgnoreCase))
            {
                // デスクトップそのもの（旧ツリーが前回の場所に残す）は開けず、ツリーにも行が無いので、PC の下のデスクトップのフォルダにする
                path = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
            if (path.StartsWith("::", StringComparison.Ordinal))
            {
                ShellRootItem root = await GetRootAsync(path, network: false, token).ConfigureAwait(false);
                return new ResolveResult(root != null ? new ViewItem[] { root } : Array.Empty<ViewItem>(), root != null);
            }

            // 最上位と、ファイルシステムの根（ドライブ・共有）
            var chain = new List<ViewItem>();
            string rootPath;
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                string[] parts = path.Substring(2).Split('\\', StringSplitOptions.RemoveEmptyEntries);
                ViewItem network = await GetRootAsync(ShellRoots.Network, network: true, token).ConfigureAwait(false);
                if (network == null || parts.Length == 0)
                {
                    return new ResolveResult(chain, false);
                }
                chain.Add(network);
                chain.Add(new ShellRootItem(_context, network, parts[0], @"\\" + parts[0], network: true));
                if (parts.Length == 1)
                {
                    return new ResolveResult(chain, true);
                }
                rootPath = @"\\" + parts[0] + @"\" + parts[1] + @"\";
            }
            else if (path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0]))
            {
                ViewItem pc = await GetRootAsync(ShellRoots.ThisPC, network: false, token).ConfigureAwait(false);
                if (pc == null)
                {
                    return new ResolveResult(chain, false);
                }
                chain.Add(pc);
                rootPath = char.ToUpperInvariant(path[0]) + @":\";
            }
            else
            {
                return new ResolveResult(chain, false);
            }

            string driveName = rootPath.Length == 3 ? await GetDriveNameAsync(rootPath[0], token).ConfigureAwait(false) : null;
            string rest = path.Length > rootPath.Length ? path.Substring(rootPath.Length) : "";
            ViewItem parent = chain[chain.Count - 1];
            return await Task.Run(() => Walk(chain, parent, rootPath, driveName, rest, token), token).ConfigureAwait(false);
        }

        /// <summary>根から 1 階層ずつ、存在を確かめながら項目を作る（背景のスレッドで呼ぶ）。</summary>
        private ResolveResult Walk(List<ViewItem> chain, ViewItem parent, string rootPath, string driveName, string rest, CancellationToken token)
        {
            ViewItem current = FileSystemItem.FromPath(_context, parent, rootPath);
            if (current == null)
            {
                return new ResolveResult(chain, false);
            }
            if (driveName != null)
            {
                current.DisplayName = driveName;
            }
            chain.Add(current);
            foreach (string segment in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                token.ThrowIfCancellationRequested();
                ViewItem next = current switch
                {
                    FileSystemItem folder when folder.Kind == ViewItemKind.Folder =>
                        FindChildOrNull(folder, segment),
                    ArchiveItem archive => FindInArchive(archive, archive, "", segment, token),
                    ArchiveEntryItem entry when entry.Kind == ViewItemKind.ArchiveFolder =>
                        FindInArchive(entry, entry.Archive, entry.InnerPath, segment, token),
                    _ => null,
                };
                if (next == null)
                {
                    return new ResolveResult(chain, false);
                }
                chain.Add(next);
                current = next;
            }
            return new ResolveResult(chain, true);
        }

        /// <summary>フォルダの直下の項目を探す。ワイルドカードを含む名前・読めないフォルダは「無い」として扱う。</summary>
        private ViewItem FindChildOrNull(FileSystemItem folder, string name)
        {
            if (name.IndexOfAny(new[] { '*', '?' }) >= 0)
            {
                return null;   // 名前に使えない文字。列挙のパターンとして解釈されるのを防ぐ
            }
            try
            {
                return FileSystemItem.FindChild(_context, folder, folder.FullPath, name);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                System.Diagnostics.Trace.WriteLine($"[ViewItemResolver] {folder.FullPath} の {name} を探せない: {ex.Message}");
                return null;
            }
        }

        /// <summary>書庫の 1 つのフォルダの直下から、名前の一致する項目を探す（大文字・小文字を区別しない）。</summary>
        private static ViewItem FindInArchive(ViewItem parent, ArchiveItem archive, string innerFolder, string name, CancellationToken token)
        {
            ArchiveHelper catalog = parent.Context.Catalogs.Get(archive, token);
            return ArchiveEntryItem.ChildrenOf(parent, archive, catalog, innerFolder, ChildFilter.All, token)
                .FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>シェルの仮想フォルダ（PC・ネットワークなど）の項目。1 度作ったら覚える。</summary>
        private async Task<ShellRootItem> GetRootAsync(string parsingName, bool network, CancellationToken token)
        {
            if (_roots.TryGetValue(parsingName, out ShellRootItem cached))
            {
                return cached;
            }
            ShellRootItem root = await _context.Shell.RunAsync(t => ShellRoots.CreateRoot(_context, parsingName, network), token).ConfigureAwait(false);
            if (root != null)
            {
                _roots[parsingName] = root;
            }
            return root;
        }

        /// <summary>ドライブの表示名（「DATA (D:)」など）。PC の子をシェルで 1 度だけ列挙して覚える。無ければ "D:"。</summary>
        private async Task<string> GetDriveNameAsync(char letter, CancellationToken token)
        {
            Dictionary<char, string> names = _driveNames;
            if (names == null || !names.ContainsKey(char.ToUpperInvariant(letter)))
            {
                names = await _context.Shell.RunAsync(_ => ReadDriveNames(), token).ConfigureAwait(false);
                _driveNames = names;
            }
            return names.TryGetValue(char.ToUpperInvariant(letter), out string name) ? name : char.ToUpperInvariant(letter) + ":";
        }

        /// <summary>PC の子のうちドライブの表示名を読む（シェルの作業スレッドで呼ぶ）。</summary>
        private static Dictionary<char, string> ReadDriveNames()
        {
            var names = new Dictionary<char, string>();
            using (ShellFolder pc = ShellChildren.OpenFolder(ShellRoots.ThisPC))
            {
                foreach (ShellItem child in pc.EnumerateChildren(FolderItemFilter.Folders))
                {
                    using (child)
                    {
                        string parsing = child.ParsingName ?? "";
                        if (ShellChildren.IsDriveRoot(parsing))
                        {
                            names[char.ToUpperInvariant(parsing[0])] = child.Name;
                        }
                    }
                }
            }
            return names;
        }
    }
}
