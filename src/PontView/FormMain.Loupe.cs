using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ルーペ（F62）のつなぎ。メニュー「表示」の「ルーペ」のチェックを正とし、画像表示部の中ボタンでも切り替える。
    /// 画像が無いとき（動画・知らせだけ・何も表示していない）は ON にしない。ON/OFF は保存しない（起動したときは OFF）。
    /// </summary>
    public partial class FormMain
    {
        private const int LoupeMinSize = 100;
        private const int LoupeMaxSize = 1200;

        private ToolStripMenuItem _loupeItem;

        /// <summary>メニューの項目と中ボタンをつなぎ、設定の拡大率・窓の大きさを反映する。InitSettings の後に呼ぶ。</summary>
        private void InitLoupe()
        {
            _loupeItem = new ToolStripMenuItem("ルーペ(&U)") { CheckOnClick = true, ToolTipText = "画像表示部の中ボタンのクリックでも切り替えられます" };
            _loupeItem.CheckedChanged += (s, e) =>
            {
                if (_loupeItem.Checked && pictureBox1.Image == null)
                {
                    _loupeItem.Checked = false;   // 画像が無い（動画など）ときは ON にしない
                    return;
                }
                pictureBox1.LoupeEnabled = _loupeItem.Checked;
            };
            pictureBox1.LoupeToggleRequested += (s, e) => _loupeItem.Checked = !_loupeItem.Checked;
            _viewMenu.DropDownItems.Insert(_viewMenu.DropDownItems.IndexOf(_pageButtonsItem) + 1, _loupeItem);
            ApplyLoupeSettings();
        }

        /// <summary>分類「表示」に、ルーペの拡大率と窓の幅・高さを足す。変えたら、ON ならすぐ反映する。</summary>
        private void AddLoupeSettings(SettingsPage display)
        {
            var st = AppSettings.Instance;
            display.Items.Add(new ChoiceSetting
            {
                Title = "ルーペの拡大率（今の表示の何倍か）",
                Choices = LoupeRenderer.Scales.Select(v => v.ToString(CultureInfo.InvariantCulture) + " 倍").ToArray(),
                Description = "ルーペ（メニュー「表示」→「ルーペ」、または画像の上で中ボタンのクリック）で、マウスの周りを今の表示の何倍で見せるか。窓の中は元の画像から描きます。",
                Get = () => st.LoupeScale,
                Set = v => { st.LoupeScale = v; ApplyLoupeSettings(); }
            });
            display.Items.Add(new NumberSetting
            {
                Title = "ルーペの窓の幅",
                Unit = "px", Min = LoupeMinSize, Max = LoupeMaxSize,
                Description = "ルーペの窓の大きさ（幅）。窓はマウスの位置を中心に出します。",
                Get = () => st.LoupeWidth,
                Set = v => { st.LoupeWidth = v; ApplyLoupeSettings(); }
            });
            display.Items.Add(new NumberSetting
            {
                Title = "ルーペの窓の高さ",
                Unit = "px", Min = LoupeMinSize, Max = LoupeMaxSize,
                Description = "ルーペの窓の大きさ（高さ）。",
                Get = () => st.LoupeHeight,
                Set = v => { st.LoupeHeight = v; ApplyLoupeSettings(); }
            });
        }

        /// <summary>設定の拡大率・窓の大きさを画像表示部へ渡す。範囲外の値は既定・範囲の端に直し、保存の値もそろえる。</summary>
        private void ApplyLoupeSettings()
        {
            var st = AppSettings.Instance;
            if (st.LoupeScale < 0 || st.LoupeScale >= LoupeRenderer.Scales.Length)
            {
                AppLog.Warn("FormMain.Loupe", $"ルーペの拡大率の番号が範囲外のため、既定の 2 倍にする: {st.LoupeScale}");
                st.LoupeScale = LoupeRenderer.DefaultScaleIndex;
            }
            st.LoupeWidth = Math.Clamp(st.LoupeWidth, LoupeMinSize, LoupeMaxSize);
            st.LoupeHeight = Math.Clamp(st.LoupeHeight, LoupeMinSize, LoupeMaxSize);
            pictureBox1.SetLoupe(LoupeRenderer.Scales[st.LoupeScale], new Size(st.LoupeWidth, st.LoupeHeight));
        }
    }
}
