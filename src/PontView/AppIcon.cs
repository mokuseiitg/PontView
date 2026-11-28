using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;

namespace PontView
{
    /// <summary>
    /// アプリのアイコン（F42）。exe に埋め込んだ PontView.ico を 1 回だけ読み、全フォームで使い回す。
    /// WinForms は ApplicationIcon（exe のアイコン）をフォームに使わないため、各フォームで Icon に設定する。
    /// </summary>
    internal static class AppIcon
    {
        private static readonly Lazy<Icon> _shared = new Lazy<Icon>(Load);

        /// <summary>アプリのアイコン。読めなかったときは null（フォームは既定のアイコンのまま）。</summary>
        public static Icon Shared
        {
            get { return _shared.Value; }
        }

        private static Icon Load()
        {
            // 全サイズ入りのまま読む。タイトルバーの 16 px などは、フォームが近いサイズの絵を選ぶ
            try
            {
                using (Stream stream = typeof(AppIcon).Assembly.GetManifestResourceStream("PontView.ico"))
                {
                    if (stream == null)
                    {
                        AppLog.Warn("AppIcon", "埋め込みのアイコン PontView.ico がありません");
                        return null;
                    }
                    return new Icon(stream);
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException)
            {
                AppLog.Warn("AppIcon", "アイコンを読めません", ex);   // アイコンが無くても使えるので、既定のアイコンのまま続ける
                return null;
            }
        }
    }
}
