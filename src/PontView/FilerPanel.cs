using System.ComponentModel;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 上（フォルダのツリー・本棚のツリー・検索欄）と一覧を、上下の分割でひとまとまりにしたパネル（T22）。
    /// フォルダ・本棚・検索で 1 つずつ作り、左ペイン（F56 では右ペインも）にパネルごと出し入れする。
    /// 上の高さはパネルごとに持ち、ウィンドウの大きさが変わっても上を固定する（F25）。
    /// </summary>
    internal sealed class FilerPanel : Panel
    {
        public FilerPanel(string name)
        {
            Name = name;
            Dock = DockStyle.Fill;
            Split = new SplitContainer
            {
                Name = name + "Split",
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                FixedPanel = FixedPanel.Panel1,   // ウィンドウの変化は一覧が受ける（F25）
                Size = new System.Drawing.Size(410, 633),   // 今までの splitContainer2 と同じ初めの大きさ・位置
                SplitterDistance = 310,
            };
            Controls.Add(Split);
        }

        /// <summary>上と一覧の分割。</summary>
        public SplitContainer Split { get; }

        /// <summary>上のコントロールを置く所。</summary>
        public SplitterPanel TopHost => Split.Panel1;

        /// <summary>一覧を置く所。</summary>
        public SplitterPanel ListHost => Split.Panel2;

        /// <summary>ユーザーが最後に決めた上の高さ（希望の高さ。F25）。</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int PreferredTop { get; set; }
    }
}
