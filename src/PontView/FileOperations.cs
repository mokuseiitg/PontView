using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

namespace PontView
{
    /// <summary>
    /// 一覧の右クリックメニュー・ファイルメニューが使う、ファイルの操作（F27）。
    /// クリップボードの切り取り・コピー・貼り付けは、エクスプローラと同じ形式（ファイルの一覧＋「Preferred DropEffect」）で扱う。
    /// シェルのメニューの COM を直接呼ばない（B20 のアクセス違反の再発防止）。
    /// </summary>
    public static class FileOperations
    {
        private const int DropEffectCopy = 1;
        private const int DropEffectMove = 2;

        /// <summary>ファイル・フォルダをクリップボードに入れる。cut が true なら切り取り（貼り付けたとき移動）。</summary>
        public static void SetClipboard(IEnumerable<string> paths, bool cut)
        {
            var list = new StringCollection();
            list.AddRange(paths.ToArray());
            var data = new DataObject();
            data.SetFileDropList(list);
            // エクスプローラが、切り取り（移動）かコピーかを判断する印
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? DropEffectMove : DropEffectCopy)));
            Clipboard.SetDataObject(data, true);
        }

        /// <summary>クリップボードに、貼り付けられるファイル・フォルダがあるか。</summary>
        public static bool CanPaste()
        {
            try
            {
                return Clipboard.ContainsFileDropList();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return false;   // 他のアプリがクリップボードを使用中
            }
        }

        /// <summary>
        /// クリップボードのファイル・フォルダを、destFolder へ貼り付ける。確認・進行の画面はシェルのもの。
        /// 同じフォルダへのコピーは、「- コピー」を付けた名前にする。戻り値は貼り付けた件数。
        /// </summary>
        public static int Paste(string destFolder)
        {
            if (!CanPaste())
            {
                return 0;
            }
            bool move = IsCutOperation();
            int count = 0;
            foreach (string src in Clipboard.GetFileDropList())
            {
                bool isDir = Directory.Exists(src);
                if (!isDir && !File.Exists(src))
                {
                    continue;   // 元が既に無い
                }
                string name = Path.GetFileName(src.TrimEnd('\\'));
                string dest = Path.Combine(destFolder, name);
                bool sameFolder = string.Equals(Path.GetDirectoryName(src.TrimEnd('\\')), destFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                if (sameFolder)
                {
                    if (move)
                    {
                        continue;   // 同じ場所への移動は何もしない
                    }
                    dest = UniqueCopyName(destFolder, name, isDir);
                }

                try
                {
                    if (isDir)
                    {
                        if (move) FileSystem.MoveDirectory(src, dest, UIOption.AllDialogs);
                        else FileSystem.CopyDirectory(src, dest, UIOption.AllDialogs);
                    }
                    else
                    {
                        if (move) FileSystem.MoveFile(src, dest, UIOption.AllDialogs);
                        else FileSystem.CopyFile(src, dest, UIOption.AllDialogs);
                    }
                    count++;
                }
                catch (OperationCanceledException)
                {
                    break;   // 利用者が、進行の画面で取り消した
                }
            }
            if (move && count > 0)
            {
                Clipboard.Clear();   // 切り取りは、貼り付けたら使い切り
            }
            return count;
        }

        private static bool IsCutOperation()
        {
            try
            {
                if (Clipboard.GetData("Preferred DropEffect") is MemoryStream stream && stream.Length >= 4)
                {
                    return (BitConverter.ToInt32(stream.ToArray(), 0) & DropEffectMove) != 0;
                }
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
            }
            return false;
        }

        /// <summary>「名前 - コピー.ext」「名前 - コピー (2).ext」のような、まだ無い名前を返す。</summary>
        private static string UniqueCopyName(string folder, string name, bool isDir)
        {
            string baseName = isDir ? name : Path.GetFileNameWithoutExtension(name);
            string ext = isDir ? "" : Path.GetExtension(name);
            for (int i = 1; ; i++)
            {
                string suffix = i == 1 ? " - コピー" : $" - コピー ({i})";
                string candidate = Path.Combine(folder, baseName + suffix + ext);
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        /// <summary>ファイル・フォルダをごみ箱へ移す（確認は呼び出し側）。利用者が取り消したときは、そこで止める。</summary>
        public static void Delete(IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                try
                {
                    if (Directory.Exists(path))
                    {
                        FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    else if (File.Exists(path))
                    {
                        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        /// <summary>まだ無い「新しいフォルダー」の名前でフォルダを作り、そのパスを返す。</summary>
        public static string CreateFolder(string parent)
        {
            for (int i = 1; ; i++)
            {
                string name = i == 1 ? "新しいフォルダー" : $"新しいフォルダー ({i})";
                string path = Path.Combine(parent, name);
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                    return path;
                }
            }
        }

        /// <summary>
        /// シェルのプロパティの画面を開く。Process.Start の動詞「properties」は、関連付けの無いもの（フォルダなど）で
        /// 失敗するので、シェルの SHObjectProperties を使う（F27 の検証で発見）。
        /// </summary>
        public static void ShowProperties(string path)
        {
            if (!SHObjectProperties(IntPtr.Zero, ShopFilePath, path, null))
            {
                throw new System.ComponentModel.Win32Exception();
            }
        }

        private const uint ShopFilePath = 0x2;   // SHOP_FILEPATH: パスで指定する

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SHObjectProperties(IntPtr hwnd, uint shopObjectType, string objectName, string propertyPage);

        /// <summary>関連付けられたアプリで開く（フォルダなら、エクスプローラで開く）。</summary>
        public static void OpenWithAssociation(string path)
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true })?.Dispose();
        }

        /// <summary>エクスプローラで開く。ファイルは、エクスプローラで選択した状態にする。</summary>
        public static void ShowInExplorer(string path)
        {
            string arguments = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = arguments, UseShellExecute = false })?.Dispose();
        }
    }
}
