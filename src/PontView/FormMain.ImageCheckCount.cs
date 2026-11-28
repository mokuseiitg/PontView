using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ステータスバーの破損の枚数の欄（F69）。今の一覧の行のうち、覚え（ImageCheckResults）に破損がある行
    /// （＝薄い赤の行）を数え、1 枚以上のときだけ出す。ダブルクリックで、その画像の一覧のダイアログを出す。
    /// 数えるのは覚えにあるものだけで、画像を新しく調べることはしない。
    /// </summary>
    public partial class FormMain
    {
        private ToolStripStatusLabel _damageCountLabel;

        // 数えたときの状態。覚え・行のどれかが変わったときだけ数え直す（D6）
        private IReadOnlyList<ListRow> _damageCountedRows;
        private int _damageCountedRowCount = -1;
        private int _damageCountedVersion = -1;
        private bool _damageCountDirty = true;
        private bool _damageCountPosted;   // 行を描くときに覚えが外れた。数え直しを UI スレッドに 1 回だけ頼んだ

        /// <summary>欄を作り、情報の欄（F47）の左端に置く。InitStatusInfo の後に呼ぶ。</summary>
        private void InitDamageCount()
        {
            _damageCountLabel = new ToolStripStatusLabel
            {
                BackColor = DamagedRowColor,   // 一覧の破損の行と同じ薄い赤（D2）
                BorderSides = ToolStripStatusLabelBorderSides.Left,
                BorderStyle = Border3DStyle.Etched,
                DoubleClickEnabled = true,
                ToolTipText = "この場所で破損と分かっている画像（表示したとき・まとめてのチェックで見つかったもの）。ダブルクリックで一覧",
                Visible = false,
            };
            _damageCountLabel.DoubleClick += (s, e) => ShowDamageListDialog();
            statusStrip1.Items.Insert(statusStrip1.Items.IndexOf(_infoPosition), _damageCountLabel);
        }

        /// <summary>覚えか行が変わっていれば数え直し、欄を出す・隠す。本棚の一覧と 0 枚のときは隠す（D4）。</summary>
        private void UpdateDamageCount()
        {
            _damageCountPosted = false;
            if (_damageCountLabel == null)
            {
                return;
            }
            if (_imageCheckResults.Count == 0)
            {
                _damageCountLabel.Visible = false;   // 覚えが空なら行をなめない
                return;
            }
            IReadOnlyList<ListRow> rows = PageList.Rows;   // ページ送りの元の一覧（本棚のパネルの間はフォルダの一覧。T22）
            if (!_damageCountDirty && ReferenceEquals(_damageCountedRows, rows) && _damageCountedRowCount == rows.Count
                && _damageCountedVersion == _imageCheckResults.Version)
            {
                return;
            }
            var watch = Stopwatch.StartNew();
            int count = CollectDamagedRows(null);
            _damageCountedRows = rows;
            _damageCountedRowCount = rows.Count;
            _damageCountedVersion = _imageCheckResults.Version;   // 数える間に外れた覚え（ファイルが変わった）も済んだことにする
            _damageCountDirty = false;
            _damageCountLabel.Text = $"破損 {count:#,0} 枚";
            _damageCountLabel.Visible = count > 0;
            Debug.WriteLine($"[F69] 数え直し: {_rows.Count} 行・破損 {count} 枚・{watch.Elapsed.TotalMilliseconds:0.000} ms");
        }

        /// <summary>行の値（サイズ・日時）が変わった。次の更新で数え直す。</summary>
        private void InvalidateDamageCount()
        {
            _damageCountDirty = true;
        }

        /// <summary>
        /// 行を描くとき（ApplyDamageColor）に覚えが外れたら、数え直しを後で 1 回だけ行う
        /// （描画の途中で数えない）。
        /// </summary>
        private void PostDamageCountUpdate()
        {
            if (_damageCountPosted || !IsHandleCreated)
            {
                return;
            }
            _damageCountPosted = true;
            BeginInvoke(new Action(UpdateDamageCount));
        }

        /// <summary>今の一覧の破損の行を数える。findings を渡せば、ダイアログ用に詰める（表示の順）。</summary>
        private int CollectDamagedRows(List<ImageCheckFinding> findings)
        {
            int count = 0;
            foreach (ListRow row in PageList.Rows)
            {
                if (!row.IsPage || PathOfTag(row.Tag) is not string path)
                {
                    continue;
                }
                ImageProblem problem = _imageCheckResults.Get(path, row.Size, row.Modified);
                if (problem == ImageProblem.None)
                {
                    continue;
                }
                count++;
                findings?.Add(new ImageCheckFinding
                {
                    Target = new ImageCheckTarget
                    {
                        Path = path,
                        Name = row.Tag is SearchHit ? path : row.Name,   // 検索の結果はフォルダが違うのでパスで（F8 と同じ）
                        Item = row.Tag,
                        Size = row.Size,
                        Modified = row.Modified,
                    },
                    Problem = problem,
                });
            }
            return count;
        }

        /// <summary>欄のダブルクリック。今の一覧の破損の画像を、F8 の結果と同じダイアログで出す（D5）。</summary>
        private void ShowDamageListDialog()
        {
            var findings = new List<ImageCheckFinding>();
            CollectDamagedRows(findings);
            UpdateDamageCount();
            if (findings.Count == 0)
            {
                return;
            }
            string place = _searchView ? "検索の結果" : LocationName(_location);
            string text = $"この場所で破損と分かっている画像: {findings.Count:N0} 枚（表示したとき・まとめてのチェックで見つかったもの。まだ調べていない画像は入らない）\n場所: {place}";
            _imageCheckDialog?.Close();
            ShowImageCheckDialog(new FormImageCheckResult(text, findings));
            Debug.WriteLine($"[F69] 一覧を出した: {findings.Count} 枚");   // 確かめ用
        }
    }
}
