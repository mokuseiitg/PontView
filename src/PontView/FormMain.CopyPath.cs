using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 右クリックの「パスをコピー」（F73）。フォルダのツリー・一覧、本棚のツリー・一覧、検索の結果から使う。
    /// エクスプローラの「パスのコピー」と同じく、1 つずつ引用符で囲み、複数なら 1 行に 1 つ。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>パスを引用符つきでクリップボードへ写し、ステータスバーに知らせる。空なら何もしない。</summary>
        private void CopyPaths(IEnumerable<string> paths)
        {
            List<string> list = paths.Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (list.Count == 0)
            {
                return;
            }
            try
            {
                Clipboard.SetText(QuotedPaths(list));
                _statusLabel.Text = list.Count == 1 ? "パスをコピーしました" : $"パスをコピーしました（{list.Count} 件）";
            }
            catch (ExternalException ex)
            {
                AppLog.Warn("FormMain.CopyPath", "クリップボードに書けません", ex);
                _statusLabel.Text = $"パスをコピーできません: {ex.Message}";
            }
        }

        /// <summary>クリップボードへ写す文字（"D:\a\b.zip" を 1 行に 1 つ。改行は CRLF）。</summary>
        internal static string QuotedPaths(IEnumerable<string> paths)
        {
            return string.Join("\r\n", paths.Select(p => "\"" + p + "\""));
        }

        /// <summary>パスを写せる項目のパス（シェルの最上位〔PC・ネットワークなど〕は、パスでないので除く）。</summary>
        private static List<string> CopyablePaths(IEnumerable<ViewItem> items)
        {
            return items.Where(i => i.Kind != ViewItemKind.ShellRoot).Select(i => i.FullPath).ToList();
        }
    }
}
