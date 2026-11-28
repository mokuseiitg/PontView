using System;
using System.Reflection;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// メニューの整理（B17）。Visual Studio のテンプレートのまま、動かない項目を、使えない状態（グレー）にする。
    /// 動く項目（終了・バージョン情報・すべて選択）だけを有効にする。機能が実装されたら、項目ごとに有効にして処理をつなぐ。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>
        /// 未実装のメニュー項目をグレーにし、終了・バージョン情報・すべて選択をつなぐ。
        /// </summary>
        private void InitMenu()
        {
            ToolStripMenuItem[] unimplemented =
            {
                新規作成NToolStripMenuItem, 開くOToolStripMenuItem, 上書き保存SToolStripMenuItem,
                名前を付けて保存AToolStripMenuItem, 印刷PToolStripMenuItem, 印刷プレビューVToolStripMenuItem,
                元に戻すUToolStripMenuItem, やり直しRToolStripMenuItem, 切り取りTToolStripMenuItem,
                コピーCToolStripMenuItem, 貼り付けPToolStripMenuItem,
                カスタマイズCToolStripMenuItem,
                内容CToolStripMenuItem, インデックスIToolStripMenuItem, 検索SToolStripMenuItem
            };
            foreach (ToolStripMenuItem item in unimplemented)
            {
                item.Enabled = false;
            }

            // すべて選択（F71）: 最後に操作した一覧を全選択する。ショートカットキーは付けず表示だけ
            // （付けると、アドレスバー・検索欄の Ctrl+A まで一覧の全選択になる。Ctrl+A は一覧のキー処理で受ける）
            すべて選択AToolStripMenuItem.ShortcutKeyDisplayString = "Ctrl+A";
            すべて選択AToolStripMenuItem.Click += (s, e) => SelectAllRows();

            終了XToolStripMenuItem.Click += (s, e) => Close();
            バージョン情報AToolStripMenuItem.Click += (s, e) =>
                MessageBox.Show(this,
                    $"{Application.ProductName}\nバージョン {Application.ProductVersion}\nビルド日 {ReadBuildDate()}\n"
                    + "軽さとエクスプローラそのままの操作感を目指す画像ビューア\nライセンス: MIT",
                    "バージョン情報", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>
        /// ビルドのときに埋め込んだビルド日（PontView.csproj の AssemblyMetadata "BuildDate"）を読む。無ければ「不明」（F45）。
        /// </summary>
        internal static string ReadBuildDate()
        {
            foreach (AssemblyMetadataAttribute meta in typeof(FormMain).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (meta.Key == "BuildDate" && !string.IsNullOrEmpty(meta.Value))
                {
                    return meta.Value;
                }
            }
            return "不明";
        }
    }
}
