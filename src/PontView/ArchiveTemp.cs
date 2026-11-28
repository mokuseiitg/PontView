using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using PontView.Archive;

namespace PontView
{
    /// <summary>
    /// 書庫内のファイルを、外部アプリへ渡すために、一時フォルダへ取り出す（F31）。
    /// 一時フォルダは exe の隣（ポータブル）の temp。起動時と終了時に消す。起動したアプリが開いているファイルは消せないので、
    /// 消せなかったものは次の起動時に消す。
    /// </summary>
    public static class ArchiveTemp
    {
        private static string Root
        {
            get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "temp"); }
        }

        /// <summary>
        /// 書庫内のファイルを一時フォルダへ取り出し、そのパスを返す。時間がかかるので、背景のスレッドで呼ぶ。
        /// ファイル名は、書庫内の名前のまま（使えない文字だけ置き換える）。
        /// </summary>
        /// <exception cref="InvalidOperationException">取り出せないとき（フォルダ・大きすぎる・書庫が壊れているなど）</exception>
        /// <param name="progress">展開の割合（F65）。null なら知らせない</param>
        public static string Extract(ArchiveHelper archive, int index, string name, CancellationToken token = default(CancellationToken),
            IProgress<ReadProgress> progress = null)
        {
            if (archive == null || index < 0)
            {
                throw new InvalidOperationException("書庫内のファイルではありません。");
            }
            byte[] bytes = archive.ReadAllBytes(index, token, progress);
            if (bytes == null)
            {
                throw new OperationCanceledException();
            }

            string folder = Path.Combine(Root, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, SafeFileName(name));
            File.WriteAllBytes(path, bytes);
            return path;
        }

        /// <summary>一時フォルダを消す。使用中で消せないものは残す（次の起動時に消す）。</summary>
        public static void Cleanup()
        {
            try
            {
                if (!Directory.Exists(Root))
                {
                    return;
                }
                foreach (string dir in Directory.GetDirectories(Root))
                {
                    try
                    {
                        Directory.Delete(dir, true);
                    }
                    catch (IOException)
                    {
                        // 起動したアプリが開いている。次の起動時に消す
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("ArchiveTemp", "一時フォルダを消せません", ex);
            }
        }

        private static string SafeFileName(string name)
        {
            var sb = new StringBuilder(name.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in name)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            return sb.Length > 0 ? sb.ToString() : "file";
        }
    }
}
