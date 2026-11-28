using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// カメラの RAW（F67）の画面のつなぎ。メニュー「表示」の「RAW は埋め込みのプレビューを使う」（D2。チェックを正とし、設定画面にも出す）と、
    /// イメージバーの「元画像を表示」（D10。プレビューを出しているときだけ使え、押すとその画像だけを現像して差し替える）。
    /// </summary>
    public partial class FormMain
    {
        private const string DevelopingText = "RAW を現像しています...";

        private ToolStripMenuItem _rawPreviewItem;
        private ToolStripButton _developButton;
        private string _developRawPath;   // 「元画像を表示」で現像する画像のパス。読み込みを始めたら消す

        /// <summary>メニューの項目とイメージバーのボタンを作る。InitLoupe の後に呼ぶ（メニューはルーペの下）。</summary>
        private void InitRaw()
        {
            _rawPreviewItem = new ToolStripMenuItem("RAW は埋め込みのプレビューを使う(&R)")
            {
                CheckOnClick = true,
                Checked = AppSettings.Instance.RawUsePreview,
                ToolTipText = "切ると、カメラの RAW をいつも現像して表示します（1 枚に約 1 秒）"
            };
            _rawPreviewItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.RawUsePreview = _rawPreviewItem.Checked;
                ReloadShownRaw();
            };
            _viewMenu.DropDownItems.Insert(_viewMenu.DropDownItems.IndexOf(_loupeItem) + 1, _rawPreviewItem);

            _developButton = ToolGlyphs.Button(ToolGlyphs.Develop, "元画像を表示（RAW のプレビューを、現像した画像に替える。約 1 秒）");
            _developButton.Enabled = false;
            _developButton.Click += (s, e) => DevelopShownRaw();
            _imageBar.Items.Add(_developButton);   // コピーの右
        }

        /// <summary>分類「表示」に、RAW のプレビューを使うかと、使う大きさの下限を足す（D2）。</summary>
        private void AddRawSettings(SettingsPage display)
        {
            var st = AppSettings.Instance;
            display.Items.Add(MenuCheck(_rawPreviewItem, "RAW は埋め込みのプレビューを使う",
                "カメラの RAW に埋め込まれたプレビュー（JPEG）が十分大きければ、それを表示します（現像の 1/5 ほどの時間）。"
                + "切ると、いつも現像して表示します。プレビューを表示しているときは、イメージバーの「元画像を表示」で現像した画像に替えられます。"));
            display.Items.Add(new NumberSetting
            {
                Title = "RAW のプレビューを使う大きさの下限（長辺）",
                Unit = "px", Min = 500, Max = 20000,
                Description = "埋め込みのプレビューの長辺がこれより小さいときは、現像して表示します。",
                Get = () => st.RawPreviewMinSize,
                Set = v => { st.RawPreviewMinSize = v; ReloadShownRaw(); },
                Enabled = () => st.RawUsePreview
            });
        }

        /// <summary>「元画像を表示」: 表示中の RAW のプレビューを、現像した画像に替える（D10）。ほかの画像は今のまま。</summary>
        private void DevelopShownRaw()
        {
            if (_loadedPicture?.IsRawPreview != true || _shownPath == null || _currentRow == null)
            {
                return;
            }
            Debug.WriteLine($"[F67] 元画像を表示: {System.IO.Path.GetFileName(_shownPath)}");
            _developRawPath = _shownPath;
            _developButton.Enabled = false;
            _shownPath = null;   // 同じ項目を、もう一度読み込む
            ShowPicture(_currentRow.Tag);
        }

        /// <summary>設定が変わったので、表示中の RAW を設定どおりに読み直す（RAW でなければ何もしない）。</summary>
        private void ReloadShownRaw()
        {
            if (_loadedPicture == null || _loadedPicture.RawOriginalSize.IsEmpty || _shownPath == null || _currentRow == null)
            {
                return;
            }
            _shownPath = null;
            ShowPicture(_currentRow.Tag);
        }

        /// <summary>
        /// 読み込みを始めるときに呼ぶ。この画像が「元画像を表示」の対象なら true を返し、ステータスバーに現像中を出す。
        /// 対象は 1 度きり（次の画像・送ったあとに戻った画像は、また設定どおり）。
        /// </summary>
        private IDisposable BeginRawDevelop(string path, out bool develop)
        {
            develop = path != null && path == _developRawPath;
            _developRawPath = null;
            if (!develop)
            {
                return null;
            }
            _statusLabel.Text = DevelopingText;
            return new DevelopingStatus(this);
        }

        /// <summary>イメージバーの「元画像を表示」の使える・使えないを、表示中の画像に合わせる（UpdateStatusInfo から呼ぶ）。</summary>
        private void UpdateDevelopButton()
        {
            if (_developButton == null)
            {
                return;
            }
            bool current = _currentRow != null && _shownPath != null && PathOfTag(_currentRow.Tag) == _shownPath;
            _developButton.Enabled = current && _loadedPicture?.IsRawPreview == true && _developRawPath == null;
        }

        /// <summary>現像の間の、ステータスバーの「現像中」。終わったら、ほかの知らせに替わっていなければ消す。</summary>
        private sealed class DevelopingStatus : IDisposable
        {
            private readonly FormMain _owner;

            public DevelopingStatus(FormMain owner)
            {
                _owner = owner;
            }

            public void Dispose()
            {
                if (!_owner.IsDisposed && _owner._statusLabel.Text == DevelopingText)
                {
                    _owner._statusLabel.Text = "";
                }
            }
        }
    }
}
