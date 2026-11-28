using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PontView
{
    internal static class Program
    {
        /// <summary>
        /// アプリケーションのメイン エントリ ポイントです。
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // .NET 10 は既定で Shift_JIS（CP932）などのコードページを持たない。
            // 本棚のテキストの読み書き（ShelfText、F39）が CP932 を使うので、.NET Framework と同じく使えるようにする
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

            // 部品の Trace.WriteLine と、捕まえていない例外もログへ（F52）。設定の読み込みでの例外も残すよう、最初につなぐ
            Trace.Listeners.Add(new AppLogTraceListener());
            UnhandledErrors.Install();

            AppSettings.LoadFile();

            // 視覚スタイル・既定フォント・DPI の設定。中身は csproj の Application* プロパティから生成される
            ApplicationConfiguration.Initialize();
            AppLog.PathStyle = LogPathMask.FromSetting(AppSettings.Instance.LogPathMode);   // ログに書くパスの扱い（T23）。起動の情報より先に
            AppLog.Start(AppSettings.Instance.LogEnabled);   // 起動の情報（DPI を含む）は、DPI の設定のあとで調べる
            PerfLog.Start(AppSettings.Instance.PerfLogEnabled);   // 処理時間の記録（T7。既定は OFF）
            AppSettings.LoadFailure?.Report();   // 設定ファイルを読めなかったら知らせる（B63。DPI の設定とログの開始のあと、画面を作る前）
            WicCodecs.Load();   // OS の画像コーデック（WIC）のデコーダの一覧（B25。約 20 ms。一覧を作る前に）
            var form = new FormMain();
#if DEBUG
            CrashTest.Attach(args, form);   // 捕まえていない例外の確かめ（F52。Debug のビルドだけ）
#endif
            Application.Run(form);
            PerfLog.Shutdown();
            AppLog.Shutdown();
        }
    }
}
