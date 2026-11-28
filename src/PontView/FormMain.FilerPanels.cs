using System.Collections.Generic;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// フォルダ・本棚・検索の 3 つのパネル（T22）。左ペインに重ねて置き、今の表示のパネルだけを見せる。
    /// 一覧はパネルごとに持つ（フォルダ・本棚・検索の一覧。FormMain.ListRows.cs）。
    /// </summary>
    public partial class FormMain
    {
        private FilerPanel _folderFiler, _shelfFiler, _searchFiler;

        /// <summary>3 つのパネルを作って左ペインに置く。InitializeComponent の直後（ツリー・本棚・検索を作る前）に呼ぶ。</summary>
        private void InitFilerPanels()
        {
            _folderFiler = new FilerPanel("folderFiler");
            _shelfFiler = new FilerPanel("shelfFiler") { Visible = false };
            _searchFiler = new FilerPanel("searchFiler") { Visible = false };
            // 左ペインの中身は 1 つの入れ物にまとめる（自動的に隠すとき、入れ物ごと画像の上へ移す。F57）
            _leftHost = new Panel { Dock = DockStyle.Fill, Name = "leftHost" };
            splitContainer1.Panel1.Controls.Add(_leftHost);
            _leftHost.Controls.Add(_folderFiler);
            _leftHost.Controls.Add(_shelfFiler);
            _leftHost.Controls.Add(_searchFiler);
            CreateRowLists();   // 一覧（FormMain.ListRows.cs）
            CreateParentList();   // ツリーの代わりに出す親フォルダの一覧（FormMain.ParentList.cs。F83）
            _folderFiler.ListHost.Controls.Add(_folderList);
            _shelfFiler.ListHost.Controls.Add(_shelfList);
            _searchFiler.ListHost.Controls.Add(_searchList);
        }

        /// <summary>3 つのパネル（フォルダ・本棚・検索の順）。</summary>
        private IEnumerable<FilerPanel> FilerPanels => new[] { _folderFiler, _shelfFiler, _searchFiler };

        /// <summary>今の表示（フォルダ・本棚・検索）のパネル。</summary>
        private FilerPanel ActiveFiler => _searchView ? _searchFiler : _shelfView ? _shelfFiler : _folderFiler;

        /// <summary>
        /// 今の表示のパネルだけを見せる。先に見せてから隠す（左ペインが一瞬空にならないように）。
        /// 隠れるパネルの一覧にフォーカスがあったら、見せるパネルの一覧へ移す。
        /// </summary>
        private void ShowActiveFiler()
        {
            FilerPanel active = ActiveFiler;
            bool listFocused = false;
            foreach (FilerPanel panel in FilerPanels)
            {
                listFocused |= panel.Parent == _leftHost && panel.ContainsFocus && !panel.Split.Panel1.ContainsFocus;
            }
            active.Visible = true;
            if (listFocused && !LeftList.View.Focused)
            {
                LeftList.View.Focus();
            }
            foreach (FilerPanel panel in FilerPanels)
            {
                if (panel != active && panel.Parent == _leftHost)
                {
                    panel.Visible = false;   // 右ペインに置いたパネル（F56）は、右ペインが出し入れする
                }
            }
            ApplyLayout();   // 隠れていた間に変わった左ペインの大きさへ、上の高さの決まりを当て直す（F25）
        }
    }
}
