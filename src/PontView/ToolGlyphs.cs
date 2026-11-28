using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ツールバーのアイコン（F30）。Windows 10/11 標準の Segoe MDL2 Assets のフォント文字を使う
    /// （画像ファイルが要らず、高 DPI・色替えに強い）。アイコンの定義はここ 1 か所に集め、後から同梱画像へ差し替えられるようにする。
    /// </summary>
    public static class ToolGlyphs
    {
        public const string Back = "";
        public const string Forward = "";
        public const string Up = "";
        public const string Refresh = "";
        public const string PrevFolder = "";    // ChevronUp
        public const string NextFolder = "";    // ChevronDown
        public const string Sort = "";
        public const string TreePane = "";      // OpenPane
        public const string ListPane = "";      // List
        public const string ParentList = "";  // BulletedList（ツリーの代わりに親フォルダの一覧、F83）
        public const string TreeView = "";    // Relationship（ツリーを表示、F83）
        public const string Archive = "";     // Package（親の一覧で書庫の中も開く、F83 の D26）
        public const string FullScreen = "";
        public const string Settings = "";
        public const string First = "";         // Previous（|◀）
        public const string PrevPage = "";      // ChevronLeft
        public const string NextPage = "";      // ChevronRight
        public const string Last = "";          // Next（▶|）
        public const string ResetView = "";     // Undo（表示を戻す、F61 の D19）
        public const string FitWindow = "";     // FitPage
        public const string Tiles = "";       // GridView（同じ大きさの四角を 2×2 に並べた形。タイル表示、F90）
        public const string Copy = "";
        public const string FolderView = "";   // Folder（フォルダ表示、F32）
        public const string ShelfView = "";
        public const string Search = "";        // Search（検索表示、F38）    // Library（本棚表示）
        public const string NewShelf = "";     // NewFolder（新しい本棚）
        public const string Add = "";          // Add（本棚に追加）
        public const string Clean = "";        // Broom（整理: 存在しない項目の削除）
        public const string ImportExport = "";   // Import（本棚の書き出し・取り込み、F39）
        public const string Play = "";         // Play（再生、F18）
        public const string Pause = "";        // Pause（一時停止）
        public const string Volume = "";       // Volume（音量）
        public const string Mute = "";         // Mute（ミュート）
        public const string RepeatAll = "";   // RepeatAll（ループ: なし・フォルダ全体、F37）
        public const string RepeatOne = "";   // RepeatOne（ループ: 1 ファイル）
        public const string AutoLoop = "";    // Sync（自動ループ）
        public const string Develop = "";      // Photo（RAW の元画像を表示、F67）
        public const string Pin = "";          // Pin（自動的に隠しているペインを固定する、F57）
        public const string Pinned = "";       // Pinned（固定しているペインを自動的に隠す）

        private static Font _font;

        /// <summary>アイコン用のフォント（Segoe MDL2 Assets）。無い環境でも、ボタンが文字で壊れないように、既定のフォントへ代える。</summary>
        public static Font IconFont
        {
            get
            {
                if (_font == null)
                {
                    using (var test = new Font("Segoe MDL2 Assets", 12f))
                    {
                        bool installed = test.Name == "Segoe MDL2 Assets";
                        _font = installed ? new Font("Segoe MDL2 Assets", 12f) : new Font(SystemFonts.MenuFont, FontStyle.Regular);
                    }
                }
                return _font;
            }
        }

        /// <summary>アイコンのボタンを作る（アイコンのみ。ツールチップに名前とキーを出す）。</summary>
        public static ToolStripButton Button(string glyph, string tooltip)
        {
            return new ToolStripButton(glyph)
            {
                Font = IconFont,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                ToolTipText = tooltip,
                AccessibleName = tooltip,   // 読み上げ・UI Automation に、フォント文字ではなく名前を渡す
                AutoToolTip = false,
                Margin = new Padding(1, 1, 1, 1),
                Padding = new Padding(4, 2, 4, 2),
                TextAlign = ContentAlignment.MiddleCenter
            };
        }
    }
}
