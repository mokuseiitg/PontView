using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 起動のときにログへ書く環境の情報（F52）。版・ビルド日・exe の場所・OS・.NET・64 ビットか・リモートデスクトップか・画面・言語・メモリ。
    /// どの環境で起きた異常かを、ユーザーに聞かずに分かるようにする。
    /// </summary>
    internal static class AppLogEnvironment
    {
        /// <summary>先頭の 1 行（[情報] アプリ: title）と、字下げした情報の行を返す。</summary>
        public static List<string> Describe(string title)
        {
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var lines = new List<string> { $"{stamp} [情報] [スレッド {Environment.CurrentManagedThreadId}] アプリ: {title}" };
            Add(lines, "版", () => $"{Application.ProductName} {Application.ProductVersion}・ビルド日 {FormMain.ReadBuildDate()}");
            Add(lines, "exe", DescribeExe);
            Add(lines, "OS", () => $"{RuntimeInformation.OSDescription}（{RuntimeInformation.OSArchitecture}）");
            Add(lines, ".NET", () => $"{RuntimeInformation.FrameworkDescription}・{(Environment.Is64BitProcess ? "64" : "32")} ビットのプロセス");
            Add(lines, "リモートデスクトップ", () => SystemInformation.TerminalServerSession ? "接続中" : "いいえ");
            Add(lines, "画面", DescribeScreens);
            Add(lines, "言語", () => $"{CultureInfo.CurrentUICulture.Name}（書式 {CultureInfo.CurrentCulture.Name}）");
            Add(lines, "メモリ", () => $"使える実メモリ {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024):N0} MB");
            return lines;
        }

        /// <summary>1 項目を足す。調べるのに失敗しても、ほかの項目は書く。</summary>
        private static void Add(List<string> lines, string name, Func<string> value)
        {
            string text;
            try
            {
                text = value();
            }
            catch (Exception ex)
            {
                text = $"（調べられない: {ex.GetType().Name} {ex.Message}）";
            }
            lines.Add($"    {name}: {text}");
        }

        /// <summary>exe のパス（ログに書くパスの設定に従う。T23）。伏せても、長いパス（260 文字超）かどうかは分かるようにする。</summary>
        private static string DescribeExe()
        {
            string path = Application.ExecutablePath;
            string text = LogPathMask.Apply(path, AppLog.PathStyle);
            return path.Length > 260 ? $"{text}（長いパス: {path.Length} 文字）" : text;
        }

        /// <summary>画面の枚数・主の画面の大きさ・システムの DPI。</summary>
        private static string DescribeScreens()
        {
            Screen primary = Screen.PrimaryScreen;
            float dpi;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                dpi = g.DpiX;
            }
            return $"{Screen.AllScreens.Length} 枚・主 {primary?.Bounds.Width}x{primary?.Bounds.Height}・DPI {dpi:0}（{dpi / 96f * 100f:0}%）";
        }
    }
}
