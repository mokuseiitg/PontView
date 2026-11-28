using System;
using System.IO;

namespace PontView.Items
{
    /// <summary>
    /// 項目への操作（T16。今は名前の変更だけ）。.NET の API で行うので、260 文字を超えるパスでも動く（要件 4.5・4.8）。
    /// 長い名前を短くして、シェルの機能（右クリックなど）が使える長さに戻す用途を想定する。
    /// </summary>
    public static class ItemOperations
    {
        /// <summary>名前を変えられる項目か（ディスク上のフォルダ・ファイル・書庫。ドライブ・共有の根・書庫の中・シェルの項目は不可）。</summary>
        public static bool CanRename(ViewItem item)
        {
            if (item == null || item.IsInArchive)
            {
                return false;
            }
            if (item.Kind != ViewItemKind.Folder && item.Kind != ViewItemKind.File && item.Kind != ViewItemKind.Archive)
            {
                return false;
            }
            return Path.GetDirectoryName(item.FullPath.TrimEnd('\\')) != null && !item.FullPath.EndsWith("\\", StringComparison.Ordinal);
        }

        /// <summary>
        /// 名前を変え、新しい項目を返す（親は同じ）。名前が同じなら何もせず元の項目を返す。
        /// 名前に使えない文字・同じ名前の項目がある・権限が無いなどのときは、理由を書いた例外を投げる。
        /// </summary>
        public static ViewItem Rename(ViewItem item, string newName)
        {
            if (!CanRename(item))
            {
                throw new InvalidOperationException("この項目の名前は変えられません。");
            }
            newName = (newName ?? "").Trim();
            ValidateName(newName);
            if (string.Equals(newName, item.Name, StringComparison.Ordinal))
            {
                return item;
            }
            string folder = Path.GetDirectoryName(item.FullPath);
            string dest = Path.Join(folder, newName);
            bool caseOnly = string.Equals(newName, item.Name, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (Directory.Exists(dest) || File.Exists(dest)))
            {
                throw new IOException($"同じ名前の項目「{newName}」があります。");
            }
            if (item.Kind == ViewItemKind.Folder)
            {
                Directory.Move(item.FullPath, dest);
            }
            else
            {
                File.Move(item.FullPath, dest);
            }
            return FileSystemItem.FromPath(item.Context, item.Parent, dest)
                ?? throw new IOException($"名前を変えたあとの「{newName}」が見つかりません。");
        }

        /// <summary>名前として使えるか確かめる（使えなければ理由を書いた例外）。</summary>
        private static void ValidateName(string name)
        {
            if (name.Length == 0)
            {
                throw new ArgumentException("名前を入力してください。");
            }
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArgumentException("名前に次の文字は使えません: \\ / : * ? \" < > |");
            }
            if (name == "." || name == ".." || name.EndsWith(".", StringComparison.Ordinal))
            {
                throw new ArgumentException("名前の最後に「.」は使えません。");
            }
        }
    }
}
