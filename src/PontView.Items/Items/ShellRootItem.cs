using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// シェルの最上位・仮想フォルダ（PC・ネットワーク・クイック アクセス・Linux・ネットワークのサーバーなど）。
    /// FullPath は解析名（"::{GUID}"・"\\SERVER" など）。子はシェルの作業スレッドで列挙し、ファイルシステムの子は FileSystemItem で返す。
    /// </summary>
    public sealed class ShellRootItem : ViewItem
    {
        private readonly bool _network;

        /// <param name="network">ネットワーク（「ネットワーク」・サーバー）か。列挙をネットワーク用のスレッドで行い、遠い場所として扱う</param>
        public ShellRootItem(ItemContext context, ViewItem parent, string name, string parsingName, bool network)
            : base(context, parent, name, parsingName, ViewItemKind.ShellRoot, ItemInfo.None)
        {
            _network = network;
        }

        /// <summary>シェルの解析名（FullPath と同じ）。</summary>
        public string ParsingName => FullPath;

        public override bool IsRemote => _network;

        /// <summary>「ネットワーク」そのものか。列挙は NetworkDiscovery で行う（T20）。</summary>
        private bool IsNetworkRoot => string.Equals(ParsingName, ShellRoots.Network, StringComparison.OrdinalIgnoreCase);

        public override Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, CancellationToken token)
        {
            return GetChildrenAsync(filter, null, token);
        }

        /// <summary>
        /// ネットワーク（「ネットワーク」・サーバー）は、届いた子を partial に知らせる（T20）。「ネットワーク」は専用のスレッドで探索し、
        /// 途中の頼みは相乗りさせる。サーバーの共有はネットワーク用の作業スレッド、ほかはふだんのシェルの作業スレッドで読む。
        /// </summary>
        public override Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, IProgress<IReadOnlyList<ViewItem>> partial, CancellationToken token)
        {
            if (!_network)
            {
                return Context.Shell.RunAsync(t => ShellChildren.Enumerate(this, filter, false, t), token);
            }
            if (IsNetworkRoot)
            {
                return Context.Network.EnumerateAsync(this, filter, partial, token);
            }
            Action<ViewItem> onItem = null;
            if (partial != null)
            {
                var found = new List<ViewItem>();   // 作業スレッドの中だけで使う
                onItem = item =>
                {
                    found.Add(item);
                    partial.Report(found.ToArray());
                };
            }
            return Context.NetworkShell.RunAsync(t => ShellChildren.Enumerate(this, filter, true, t, onItem), token);
        }
    }
}
