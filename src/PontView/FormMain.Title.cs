using System;
using System.IO;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// タイトルバーの文字（F44）。今開いている場所（フォルダ・書庫）の名前を出し、末尾に「 - PontView 0.1.0」を付ける（F55）。
    /// 本棚の一覧・検索の表示は場所が無く（_location が null）、本体はそれぞれの処理が決めて SetTitle に渡す。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>タイトルの末尾に付けるアプリ名とバージョン（「PontView 0.1.0」）。起動時に 1 回だけ作る</summary>
        private static readonly string AppNameAndVersion = Application.ProductName + " " + Application.ProductVersion;

        /// <summary>
        /// タイトルを「本体 - PontView 0.1.0」にする（F55）。本体が空なら「PontView 0.1.0」だけ。タイトルはすべてここから書く。
        /// </summary>
        private void SetTitle(string body)
        {
            string title = string.IsNullOrEmpty(body) ? AppNameAndVersion : body + " - " + AppNameAndVersion;
            if (Text != title)
            {
                Text = title;
            }
        }

        /// <summary>
        /// タイトルを決め直す。場所を移ったときに呼ぶ（画像の表示では変えない）。
        /// </summary>
        private void UpdateTitle()
        {
            if (_location == null)
            {
                return;
            }
            SetTitle(LocationTitle(ArchiveOrSelf(_location)));
        }

        /// <summary>
        /// 書庫の中の場所なら、それを含む書庫（書庫の中の書庫なら内側の書庫）。それ以外はそのまま。
        /// </summary>
        private static ViewItem ArchiveOrSelf(ViewItem location)
        {
            ViewItem item = location;
            while (item.IsInArchive && item.Kind != ViewItemKind.Archive && item.Parent != null)
            {
                item = item.Parent;   // 書庫の中のフォルダ → … → 書庫
            }
            return item;
        }

        /// <summary>
        /// 場所の名前。フォルダ・書庫は、パスの最後の部分。ドライブの根・シェルの場所（PC など）は表示名。
        /// </summary>
        private static string LocationTitle(ViewItem location)
        {
            string path = location.FullPath ?? "";
            if (path.Length == 0 || path.StartsWith("::", StringComparison.Ordinal))
            {
                return location.DisplayName;   // シェルの場所（パスが GUID）
            }
            string name = Path.GetFileName(path.TrimEnd('\\'));
            string root = Path.GetPathRoot(path) ?? "";
            if (name.Length == 0 || string.Equals(path.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return location.DisplayName;   // ドライブの根（D:\）・共有の根（\\server\share）は「DATA (D:)」などの表示名
            }
            return name;
        }
    }
}
