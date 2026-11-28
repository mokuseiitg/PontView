using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Vanara.PInvoke;
using Vanara.Windows.Shell;

namespace PontView.Items
{
    /// <summary>ツリーの最上位の作り方（T16 の要件 4.11）。</summary>
    public sealed class ShellRootsOptions
    {
        /// <summary>先頭にクイック アクセスを足す（既定 OFF）。</summary>
        public bool ShowQuickAccess { get; set; }

        /// <summary>デスクトップの子を全部出す（エクスプローラの「すべてのフォルダーを表示」と同じ考え。既定 OFF）。</summary>
        public bool ShowAllFolders { get; set; }
    }

    /// <summary>
    /// ツリーの最上位を、エクスプローラのナビゲーション ウィンドウと同じ仕組みで作る（T16 の要件 4.11）。
    /// デスクトップの子のうち、OS が「ツリーに出す」と印を付けたもの（System.IsPinnedToNameSpaceTree）を、
    /// CLSID の SortOrderIndex の順に並べる。ドライブ・クラウドの同期フォルダ（OneDrive など）・Windows 11 のホームとギャラリーは出さない。
    /// </summary>
    public static class ShellRoots
    {
        public const string QuickAccess = "::{679F85CB-0220-4080-B29B-5540CC05AAB6}";
        public const string ThisPC = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
        public const string Network = "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}";

        // Windows 11 のホーム・ギャラリー（画像の集約の表示で、フォルダとしてたどる意味が薄い）
        private static readonly HashSet<Guid> s_excluded = new HashSet<Guid>
        {
            new Guid("f874310e-b6b7-47dc-bc84-b9e6b38f5903"),
            new Guid("e88865ea-0e1c-4e20-9aa6-edcd0212c87c"),
        };

        private static readonly Lazy<Ole32.PROPERTYKEY> s_pinnedKey = new Lazy<Ole32.PROPERTYKEY>(() => KeyOf("System.IsPinnedToNameSpaceTree"));
        private static readonly Lazy<Ole32.PROPERTYKEY> s_clsidKey = new Lazy<Ole32.PROPERTYKEY>(() => KeyOf("System.NamespaceCLSID"));

        /// <summary>最上位の項目を、並べた順で返す。シェルの作業スレッドで作る。</summary>
        public static Task<IReadOnlyList<ViewItem>> GetRootsAsync(ItemContext context, ShellRootsOptions options, CancellationToken token)
        {
            return context.Shell.RunAsync(t => Build(context, options ?? new ShellRootsOptions(), t), token);
        }

        private static IReadOnlyList<ViewItem> Build(ItemContext context, ShellRootsOptions options, CancellationToken token)
        {
            // デスクトップの子から選び、並びの値を添える
            var picked = new List<(ViewItem Item, int Order)>();
            foreach (ShellItem child in ShellFolder.Desktop.EnumerateChildren(FolderItemFilter.Folders))
            {
                using (child)
                {
                    token.ThrowIfCancellationRequested();
                    string parsing = child.ParsingName ?? "";
                    if (ShellChildren.IsDriveRoot(parsing))
                    {
                        continue;   // ドライブは PC の下にだけ出す
                    }
                    Guid? clsid = ReadGuid(child, s_clsidKey.Value);
                    if (clsid.HasValue && s_excluded.Contains(clsid.Value))
                    {
                        continue;
                    }
                    bool pinned = ReadBool(child, s_pinnedKey.Value);
                    bool fileSystem = ShellChildren.IsFileSystemPath(parsing);
                    if (pinned && fileSystem)
                    {
                        continue;   // 印つきなのにファイルシステムのパス = クラウドの同期フォルダ（OneDrive など）
                    }
                    if (!pinned && !options.ShowAllFolders)
                    {
                        continue;
                    }
                    ViewItem item = ShellChildren.ToViewItem(context, null, child,
                        network: string.Equals(parsing, Network, StringComparison.OrdinalIgnoreCase));
                    if (item != null && item.IsContainer)
                    {
                        picked.Add((item, OrderOf(parsing, clsid, fileSystem)));
                    }
                }
            }
            picked.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order)
                : NaturalStringComparer.Instance.Compare(a.Item.DisplayName, b.Item.DisplayName));

            var roots = new List<ViewItem>(picked.Count + 1);
            if (options.ShowQuickAccess)
            {
                ViewItem quick = CreateRoot(context, QuickAccess, network: false);
                if (quick != null)
                {
                    roots.Add(quick);
                }
            }
            foreach (var p in picked)
            {
                roots.Add(p.Item);
            }
            return roots;
        }

        /// <summary>
        /// 解析名からシェルの仮想フォルダの項目を作る（名前はシェルから）。作れなければ null（理由はデバッグ出力に残す）。
        /// シェルの作業スレッドから呼ぶ。
        /// </summary>
        internal static ShellRootItem CreateRoot(ItemContext context, string parsingName, bool network)
        {
            try
            {
                using (ShellFolder folder = ShellChildren.OpenFolder(parsingName))
                {
                    return new ShellRootItem(context, null, folder.Name, parsingName, network);
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException || ex is ArgumentException || ex is System.IO.FileNotFoundException)
            {
                Trace.WriteLine($"[ShellRoots] {parsingName} を開けない: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 並びの値。PC は SortOrderIndex を持たないが、エクスプローラでは先頭（ライブラリ〔84〕より前）に出るので最小にする。
        /// 値の無いものは後ろ、ファイルシステムの項目（すべてのフォルダーを表示のとき）はさらに後ろ。
        /// </summary>
        private static int OrderOf(string parsing, Guid? clsid, bool fileSystem)
        {
            if (string.Equals(parsing, ThisPC, StringComparison.OrdinalIgnoreCase))
            {
                return -1;
            }
            if (fileSystem)
            {
                return int.MaxValue;
            }
            return clsid.HasValue && ReadSortOrderIndex(clsid.Value) is int order ? order : int.MaxValue - 1;
        }

        /// <summary>CLSID のキーの SortOrderIndex（利用者の登録 → 全体の登録の順に探す）。読むだけ。</summary>
        private static int? ReadSortOrderIndex(Guid clsid)
        {
            string sub = "{" + clsid.ToString("D").ToUpperInvariant() + "}";
            foreach (var (root, path) in new[] { (Registry.CurrentUser, @"Software\Classes\CLSID\" + sub), (Registry.ClassesRoot, @"CLSID\" + sub) })
            {
                using (RegistryKey key = root.OpenSubKey(path))
                {
                    if (key?.GetValue("SortOrderIndex") is int value)
                    {
                        return value;
                    }
                }
            }
            return null;
        }

        private static Ole32.PROPERTYKEY KeyOf(string name)
        {
            PropSys.PSGetPropertyKeyFromName(name, out Ole32.PROPERTYKEY key).ThrowIfFailed();
            return key;
        }

        private static bool ReadBool(ShellItem item, Ole32.PROPERTYKEY key)
        {
            try
            {
                return item.Properties[key] is bool b && b;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException || ex is InvalidCastException)
            {
                return false;   // プロパティを持たない項目
            }
        }

        private static Guid? ReadGuid(ShellItem item, Ole32.PROPERTYKEY key)
        {
            try
            {
                return item.Properties[key] is Guid g ? g : null;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException || ex is InvalidCastException)
            {
                return null;
            }
        }
    }
}
