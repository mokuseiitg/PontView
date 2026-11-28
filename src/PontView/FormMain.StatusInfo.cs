using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ステータスバーの右側の情報の欄（F47）。表示中の画像の位置と画像の総数・ファイル総数・合計サイズ・
    /// 表示中の画像のサイズ・画素の大きさ（動画・アニメ画像はフレームレートも）・更新日時を出す。
    /// 値は一覧の行と読み込んだ画像から取り、ファイルは読まない。左の知らせ（_statusLabel）はそのまま。
    /// </summary>
    public partial class FormMain
    {
        private ToolStripStatusLabel _infoPosition;
        private ToolStripStatusLabel _infoFileCount;
        private ToolStripStatusLabel _infoTotalSize;
        private ToolStripStatusLabel _infoSize;
        private ToolStripStatusLabel _infoPixels;
        private ToolStripStatusLabel _infoModified;
        private ToolStripStatusLabel[] _infoLabels;
        private readonly Dictionary<ToolStripStatusLabel, int> _infoMinWidths = new Dictionary<ToolStripStatusLabel, int>();   // 欄の最小の幅

        // 数えた総数と合計。行が変わったときだけ数え直す
        private bool _infoTotalsDirty = true;
        private IReadOnlyList<ListRow> _infoCountedRows;
        private int _infoCountedCount = -1;
        private int _infoFileTotal;
        private long _infoSizeTotal;
        private int _infoSizeUnknown;   // サイズがまだ分からないファイルの数
        private OmittedFiles _omittedFiles;   // 今の一覧が行にしなかった、その場所のファイル（F66。ReplaceRows で替わる）

        /// <summary>
        /// 場所の子のうち、表示できない拡張子のため行にしなかったファイルの数とサイズの合計（F66）。
        /// UnknownSize はサイズが分からず合計に入れていないファイルの数。
        /// </summary>
        private readonly record struct OmittedFiles(int Count, long Size, int UnknownSize);

        private IVideoInfo _infoVideo;   // 大きさ・fps の知らせを受けている動画のプレーヤー

        /// <summary>情報の欄を作り、知らせのラベルの右に置く。InitSortPaging の後に呼ぶ。</summary>
        private void InitStatusInfo()
        {
            _infoPosition = NewInfoLabel("表示中の画像の位置 / 画像の総数（画像・動画）");
            _infoFileCount = NewInfoLabel("ファイル総数（一覧に出ないファイルも含む。フォルダは除く）");
            _infoTotalSize = NewInfoLabel("この場所のファイルのサイズの合計（子フォルダの中は入れない）");
            _infoSize = NewInfoLabel("表示中の画像のサイズ");
            _infoPixels = NewInfoLabel("表示中の画像の大きさ（幅×高さ）");
            _infoModified = NewInfoLabel("表示中の画像の更新日時");
            _infoLabels = new[] { _infoPosition, _infoFileCount, _infoTotalSize, _infoSize, _infoPixels, _infoModified };
            statusStrip1.Items.AddRange(_infoLabels);

            // 欄の最小の幅は、代表的な値の幅に余裕を足したもの。値が替わるたびに区切りが動かないよう、超えたときだけ広げる。
            // 空のときも、この幅で区切りを出す（ステータスバーのフォントで測るので、追加したあと）
            string[] samples = { "9999 / 9999", "ファイル総数: 9,999", "合計 999.99MB", "999.99KB", "9999×9999", "2026/11/03 23:59:59" };
            int margin = 12 * statusStrip1.DeviceDpi / 96;   // 余裕（96 dpi で 12 px）
            for (int i = 0; i < _infoLabels.Length; i++)
            {
                _infoLabels[i].Text = samples[i];
                _infoLabels[i].AutoSize = false;
                _infoMinWidths[_infoLabels[i]] = _infoLabels[i].GetPreferredSize(Size.Empty).Width + margin;
            }
            UpdateStatusInfo();
        }

        /// <summary>欄の文字を替える。幅は最小の幅を保ち、文字がそれを超えたときだけ広げる（空のときも最小の幅で区切りを出す）。</summary>
        private void SetInfoText(ToolStripStatusLabel label, string text)
        {
            label.Text = text;
            label.Width = Math.Max(_infoMinWidths[label], label.GetPreferredSize(Size.Empty).Width);
        }

        private static ToolStripStatusLabel NewInfoLabel(string description)
        {
            return new ToolStripStatusLabel
            {
                BorderSides = ToolStripStatusLabelBorderSides.Left,
                BorderStyle = Border3DStyle.Etched,
                ToolTipText = description,
                Tag = description,   // ツールチップの見出し（値の補足を足すときに使う）
            };
        }

        /// <summary>
        /// 情報の欄を今の一覧と表示中の画像に合わせる。位置表示（UpdateImageBar）と同じ時に呼ばれる。
        /// 本棚の一覧（F40）では欄を隠す。
        /// </summary>
        private void UpdateStatusInfo()
        {
            UpdateDevelopButton();   // イメージバーの「元画像を表示」（F67。FormMain.Raw.cs）
            UpdateZoomStatus();      // 倍率の欄（F61。FormMain.Zoom.cs）
            if (_infoLabels == null)
            {
                return;
            }
            UpdateDamageCount();   // 破損の枚数（F69。FormMain.ImageCheckCount.cs）
            bool visible = true;   // 本棚のパネルの間も、表示中の画像（フォルダの一覧）について出す（T22 の D5）
            foreach (ToolStripStatusLabel label in _infoLabels)
            {
                label.Visible = visible;
            }
            if (!visible)
            {
                return;
            }

            // 位置 / 画像の総数（イメージバーと同じ規則）
            List<ListRow> items = GetPageItems();
            int index = _currentRow != null ? GetCurrentIndex() : -1;
            SetInfoText(_infoPosition, PagePositionText(items.Count, index));   // タイル表示の間は範囲（F90）

            // ファイル総数と合計
            RecountStatusTotalsIfNeeded();
            SetInfoText(_infoFileCount, $"ファイル総数: {_infoFileTotal:#,0}");
            SetInfoText(_infoTotalSize, $"合計 {ByteData.GetFormatSizeString(_infoSizeTotal)}");   // サイズは列挙で分かる（T16 段階 3）
            string unknownNote = _infoSizeUnknown > 0 ? $"\nサイズの分からないファイル {_infoSizeUnknown:#,0} 件を除く" : "";
            _infoTotalSize.ToolTipText = $"{_infoTotalSize.Tag}\n{_infoSizeTotal:#,0} バイト{unknownNote}";

            // 表示中の画像のサイズ・更新日時（一覧の行の値。後埋め前は空欄）。
            // 今の一覧に無い行（場所を移った直後に残っている前の行）の値は出さない（検証 NG 1）
            ListRow row = index >= 0 ? _currentRow : null;
            bool hasSize = row != null && row.Size >= 0;
            SetInfoText(_infoSize, hasSize ? ByteData.GetFormatSizeString(row.Size) : "");
            _infoSize.ToolTipText = hasSize ? $"{_infoSize.Tag}\n{row.Size:#,0} バイト" : (string)_infoSize.Tag;
            SetInfoText(_infoModified, row?.Modified?.ToString(DateTimeFormat) ?? "");

            // 画素の大きさ・fps（読み込み終えた画像が、今の行の画像のときだけ）
            string shown = row != null ? PathOfTag(row.Tag) : null;
            SetInfoText(_infoPixels, shown != null && shown == _shownPath ? DescribeMedia(_loadedPicture) : "");
        }

        /// <summary>一覧の行が差し替わった・増減したときだけ、ファイル総数と合計を数え直す。</summary>
        private void RecountStatusTotalsIfNeeded()
        {
            IReadOnlyList<ListRow> rows = PageList.Rows;   // ページ送りの元の一覧（本棚のパネルの間はフォルダの一覧。T22）
            if (!_infoTotalsDirty && ReferenceEquals(_infoCountedRows, rows) && _infoCountedCount == rows.Count)
            {
                return;
            }
            var watch = Stopwatch.StartNew();
            int files = 0, unknown = 0;
            long total = 0;
            foreach (ListRow row in rows)
            {
                // シェルは zip をフォルダとして扱うことがあるので、書庫は IsArchive で見分ける（ListRow.IsFolderLike と同じ）
                if (row.IsFolder && !row.IsArchive)
                {
                    continue;
                }
                files++;
                if (row.Size >= 0)
                {
                    total += row.Size;
                }
                else
                {
                    unknown++;
                }
            }
            // 一覧に出ないファイル（テキストなど。F66）も足す。列挙は増やさず、行を作るときに数えた値
            _infoFileTotal = files + _omittedFiles.Count;
            _infoSizeTotal = total + _omittedFiles.Size;
            _infoSizeUnknown = unknown + _omittedFiles.UnknownSize;
            _infoCountedRows = rows;
            _infoCountedCount = rows.Count;
            _infoTotalsDirty = false;
            Debug.WriteLine($"[F47] 数え直し: {rows.Count} 行・ファイル {files} 件・未取得 {unknown} 件・一覧に出ない {_omittedFiles.Count} 件・{watch.Elapsed.TotalMilliseconds:0.000} ms");
        }

        /// <summary>行の値（サイズ）が変わった。次の更新で数え直す。</summary>
        private void InvalidateStatusTotals()
        {
            _infoTotalsDirty = true;
            InvalidateDamageCount();   // 破損の覚えのキー（サイズ・日時）も変わる（F69）
            UpdateStatusInfo();
        }

        /// <summary>
        /// 読み込んだ画像の、画素の大きさ（動画・アニメ画像はフレームレートも）の文字列。分からなければ空。
        /// 動画は大きさが後から分かるので、知らせを受けて出し直す。
        /// </summary>
        private string DescribeMedia(LoadedPicture picture)
        {
            WatchVideoInfo(picture?.Video as IVideoInfo);
            if (picture == null)
            {
                return "";
            }
            if (picture.Animation != null)
            {
                AnimatedImagePlayback a = picture.Animation;
                double fps = a.Duration.TotalSeconds > 0 ? a.FrameCount / a.Duration.TotalSeconds : 0;
                string rate = fps > 0 ? $"・{(a.UniformTiming ? "" : "平均 ")}{fps:0.#}fps" : "";
                return $"{a.FrameSize.Width}×{a.FrameSize.Height}・{a.FrameCount:#,0} 枚{rate}";
            }
            if (_infoVideo != null)
            {
                if (_infoVideo.VideoSize.IsEmpty)
                {
                    return "";
                }
                string rate = _infoVideo.FrameRate.HasValue ? $"・{_infoVideo.FrameRate.Value:0.##}fps" : "";
                return $"{_infoVideo.VideoSize.Width}×{_infoVideo.VideoSize.Height}{rate}";
            }
            Image image = picture.Image;
            if (image != null && !picture.RawOriginalSize.IsEmpty)
            {
                // カメラの RAW は元の大きさを出し、プレビュー・縮めた現像なら添える（F67）
                Size raw = picture.RawOriginalSize;
                string note = picture.IsRawPreview ? $"（プレビュー {image.Width}×{image.Height}）" : picture.IsRawScaled ? $"（縮小 {image.Width}×{image.Height}）" : "";
                return $"{raw.Width}×{raw.Height}{note}";
            }
            return image != null ? $"{image.Width}×{image.Height}" : "";
        }

        /// <summary>動画のプレーヤーの、大きさ・fps の知らせを受ける先を替える。</summary>
        private void WatchVideoInfo(IVideoInfo video)
        {
            if (ReferenceEquals(video, _infoVideo))
            {
                return;
            }
            if (_infoVideo != null)
            {
                _infoVideo.InfoChanged -= VideoInfo_Changed;
            }
            _infoVideo = video;
            if (video != null)
            {
                video.InfoChanged += VideoInfo_Changed;
            }
        }

        private void VideoInfo_Changed(object sender, EventArgs e)
        {
            UpdateStatusInfo();
        }
    }
}
