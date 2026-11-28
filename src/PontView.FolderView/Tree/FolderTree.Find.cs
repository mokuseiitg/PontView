using System;
using System.Collections.Generic;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>
    /// パスでのノードの検索と、使う側から呼ぶ操作（読み直し・隣のノードへの移動）。
    /// 検索は、最上位から経路の各階層の辞書でたどる（O(深さ)）。読み込んでいない階層で止まれば見つからない。
    /// </summary>
    public sealed partial class FolderTree
    {
        /// <summary>パス（FullPath と同じ形。末尾の区切りは問わない）の、読み込み済みのノード。無ければ null。</summary>
        public FolderNode FindNode(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            List<string> prefixes = AncestorPaths(path);
            foreach (FolderNode root in _model.Roots)
            {
                if (SamePath(root.Item.FullPath, path))
                {
                    return root;
                }
                FolderNode node = root;
                foreach (string prefix in prefixes)
                {
                    FolderNode child = node.FindChild(prefix);
                    if (child != null)
                    {
                        node = child;
                    }
                    else if (!ReferenceEquals(node, root))
                    {
                        break;
                    }
                }
                if (!ReferenceEquals(node, root) && SamePath(node.Item.FullPath, path))
                {
                    return node;
                }
            }
            return null;
        }

        /// <summary>
        /// パスのフォルダの子を読み直す（作成・削除・名前の変更のあと）。閉じていても読み、展開の印を子に合わせる（B46）。
        /// 読み込み中なら、作る前の古い結果かもしれないので読み直す。子を読んでいない書庫は、大きな目録を読まないよう何もしない。
        /// </summary>
        public void RefreshPath(string path)
        {
            FolderNode node = FindNode(path);
            if (node != null && CanRefresh(node))
            {
                StartLoad(node);
            }
        }

        /// <summary>
        /// 使う側（一覧）が場所の中身を読んだ結果で、そのノードの展開の印を合わせる（B47）。hasContainers は、ツリーに出る子（フォルダか書庫）があるか。
        /// 子を読んでいないノードは印だけを変える（読まない）。読み込み済みで閉じたフォルダは子を読み直し、書庫・ネットワーク越しは食い違うときだけ読み直す。
        /// </summary>
        public void UpdateGlyph(string path, bool hasContainers)
        {
            UpdateGlyph(FindNode(path), hasContainers);
        }

        /// <summary>
        /// ノードを指して、展開の印を合わせる（<see cref="UpdateGlyph(string, bool)"/> と同じ）。同じパスのノードが何か所にもあるツリー
        /// （本棚。同じ場所を別の本棚にも登録できる）で、使う側が選んでいるノードを直すため。
        /// </summary>
        public void UpdateGlyph(FolderNode node, bool hasContainers)
        {
            if (node == null || node.IsExpanded || node.Item.Kind == ViewItemKind.ShellRoot)
            {
                return;   // 開いているフォルダは見張っている。シェルの仮想フォルダは対象にしない
            }
            if (node.LoadState == NodeLoadState.NotLoaded)
            {
                GlyphState glyph = hasContainers ? GlyphState.Has : GlyphState.None;
                if (node.Glyph != glyph)
                {
                    node.Glyph = glyph;
                    _model.NotifyChanged(node);
                }
            }
            else if (node.LoadState == NodeLoadState.Loaded)
            {
                // ローカルのフォルダは中の名前の変化も拾うため読み直す（一覧で読んだ直後なので速い）。書庫の中身は書庫ファイルが変わらない限り変わらない
                bool localFolder = node.Item.Kind == ViewItemKind.Folder && !node.Item.IsRemote;
                if (localFolder || node.ShowsGlyph != hasContainers)
                {
                    StartLoad(node);
                }
            }
        }

        /// <summary>見えている行で、選んでいるノードの上（direction=-1）・下（+1）のノードを選ぶ（キーで移ったのと同じ）。</summary>
        public bool SelectAdjacent(int direction)
        {
            FolderNode next = _model.RowAt(_model.IndexOf(_selected) + Math.Sign(direction));
            if (next == null || _selected == null)
            {
                return false;
            }
            Select(next, raise: true);
            return true;
        }

        /// <summary>選んでいるノードの上（-1）・下（+1）に、見えている行があるか。</summary>
        public bool HasAdjacent(int direction)
        {
            int index = _model.IndexOf(_selected);
            return index >= 0 && _model.RowAt(index + Math.Sign(direction)) != null;
        }

        /// <summary>ツリー（中の一覧）にフォーカスを移す。</summary>
        public void FocusTree()
        {
            _list.Focus();
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// パスの祖先を浅い順に並べる（ノードの FullPath と同じ形: ドライブ "D:\"・サーバー "\\S"・共有 "\\S\share\"・フォルダは区切りなし）。
        /// 書庫の中も、同じく区切りで分ける（書庫の中の項目の FullPath は「書庫のパス\内部パス」）。
        /// </summary>
        private static List<string> AncestorPaths(string path)
        {
            var list = new List<string>();
            string[] parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (path.StartsWith(@"\\", StringComparison.Ordinal) && parts.Length >= 1)
            {
                list.Add(@"\\" + parts[0]);
                if (parts.Length >= 2)
                {
                    string current = @"\\" + parts[0] + @"\" + parts[1];
                    list.Add(current + @"\");
                    for (int i = 2; i < parts.Length; i++)
                    {
                        current += @"\" + parts[i];
                        list.Add(current);
                    }
                }
            }
            else if (parts.Length >= 1 && parts[0].Length == 2 && parts[0][1] == ':')
            {
                string current = parts[0] + @"\";
                list.Add(current);
                for (int i = 1; i < parts.Length; i++)
                {
                    current = (i == 1 ? current : current + @"\") + parts[i];
                    list.Add(current);
                }
            }
            return list;
        }
    }
}
