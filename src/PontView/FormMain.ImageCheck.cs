using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 画像の破損の知らせ（B16）のつなぎ。表示した画像の途切れの判定（背景）を待ち、破損ならステータスバーと
    /// 画像表示部の帯で知らせ、覚え（ImageCheckResults）に足して一覧の行を薄い赤にする。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>ステータスバーの破損の知らせの頭。次の画像を表示したら、この頭の知らせだけを消す。</summary>
        private const string DamageStatusPrefix = "破損: ";

        /// <summary>破損の行の背景（薄い赤。D13）。</summary>
        private static readonly Color DamagedRowColor = Color.FromArgb(0xFF, 0xE4, 0xE4);

        private readonly ImageCheckResults _imageCheckResults = new ImageCheckResults();

        /// <summary>分類「表示」に、表示した画像の破損を調べるかを足す（D4）。</summary>
        private void AddImageCheckSettings(SettingsPage display)
        {
            var st = AppSettings.Instance;
            display.Items.Add(new CheckSetting
            {
                Title = "表示した画像の破損を調べる",
                Description = "画像を表示したあと、途中で切れていないか（JPEG・PNG・GIF）を背景で調べ、壊れていればステータスバーと画像の下の帯で知らせ、一覧の行を薄い赤にします。",
                Get = () => st.CheckImageIntegrity,
                Set = v => st.CheckImageIntegrity = v
            });
        }

        /// <summary>
        /// 表示した画像の途切れの判定を待ち、破損なら覚えて知らせる（B16）。判定のあいだに別の画像へ移ったら、
        /// 覚えて行の色は付けるが、ステータスバーと帯には出さない。
        /// </summary>
        private async Task ReportImageIntegrityAsync(LoadedPicture picture, string path, object item)
        {
            Task<ImageProblem> check = picture?.IntegrityCheck;
            if (check == null)
            {
                return;
            }
            ImageProblem problem;
            try
            {
                problem = await check;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.ImageCheck", $"画像の破損を調べられません: {path}", ex);
                return;
            }
            if (problem == ImageProblem.None || IsDisposed)
            {
                return;
            }
            RecordDamage(path, item, problem);
            if (ReferenceEquals(_loadedPicture, picture))
            {
                ShowDamageNotice(path, problem);
            }
        }

        /// <summary>
        /// 表示しようとした画像がデコードで失敗したとき、覚えに「デコードできない」として足す（4.2）。
        /// ファイルが無い・読めない（I/O の失敗）は破損ではないので足さない。足したら true（帯を出すかの判断に使う）。
        /// </summary>
        private bool RecordUndecodable(string path, object item, Exception ex)
        {
            if (!AppSettings.Instance.CheckImageIntegrity || ex is IOException || ex is UnauthorizedAccessException || ex is OperationCanceledException)
            {
                return false;
            }
            RecordDamage(path, item, ImageProblem.Undecodable);
            return true;
        }

        /// <summary>
        /// デコードできない画像の帯を出す（ステータスバーは呼ぶ側の「読み込めません」の文のまま）。
        /// 失敗の表示（ShowLoadedPicture(null)）が帯を消すので、そのあとに呼ぶ。
        /// </summary>
        private void ShowUndecodableNotice(string path)
        {
            pictureBox1.ShowNotice(DamageStatusPrefix + ImageIntegrity.Describe(ImageProblem.Undecodable));
            System.Diagnostics.Debug.WriteLine($"[B16] 破損を知らせた: {ImageProblem.Undecodable} {Path.GetFileName(path)}");   // 確かめ用
        }

        /// <summary>破損を覚え、新しく覚えたときだけログに警告を 1 回残す。行を描き直す。</summary>
        private void RecordDamage(string path, object item, ImageProblem problem)
        {
            ListRow row = PageList.RowOfTag(item);
            if (_imageCheckResults.Set(path, row?.Size ?? -1, row?.Modified, problem))
            {
                AppLog.Warn("FormMain.ImageCheck", $"画像が壊れています（{ImageIntegrity.Describe(problem)}）: {path}");
            }
            RefreshRowItems();
            UpdateDamageCount();   // ステータスバーの破損の枚数（F69）
        }

        /// <summary>ステータスバー（次の画像へ移るまで残す）と、画像表示部の帯（時間で消える）に出す。</summary>
        private void ShowDamageNotice(string path, ImageProblem problem)
        {
            string text = DamageStatusPrefix + ImageIntegrity.Describe(problem);
            _statusLabel.Text = $"{text}（{Path.GetFileName(path)}）";
            pictureBox1.ShowNotice(text);
            System.Diagnostics.Debug.WriteLine($"[B16] 破損を知らせた: {problem} {Path.GetFileName(path)}");   // 確かめ用
        }

        /// <summary>次の画像を表示したとき、破損の知らせ（ステータスバー）を消す。ほかの知らせは残す。</summary>
        private void ClearDamageStatus()
        {
            if (_statusLabel.Text.StartsWith(DamageStatusPrefix, StringComparison.Ordinal))
            {
                _statusLabel.Text = "";
            }
        }

        /// <summary>一覧の行に、覚えている破損があれば薄い赤にする（D13。行を作るたびに辞書を 1 回引くだけ）。</summary>
        private void ApplyDamageColor(ListViewItem lvi, ListRow row)
        {
            if (_imageCheckResults.Count == 0 || !row.IsPage)
            {
                return;
            }
            int version = _imageCheckResults.Version;
            if (_imageCheckResults.Get(PathOfTag(row.Tag), row.Size, row.Modified) == ImageProblem.None)
            {
                if (version != _imageCheckResults.Version)
                {
                    PostDamageCountUpdate();   // ファイルが変わって覚えが外れた。破損の枚数を後で数え直す（F69）
                }
                return;
            }
            foreach (ListViewItem.ListViewSubItem sub in lvi.SubItems)
            {
                sub.BackColor = DamagedRowColor;   // 列ごとに描く経路（UseItemStyleForSubItems = false）なので、各列に付ける
            }
        }
    }
}
