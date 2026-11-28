using System;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PontView
{
    /// <summary>
    /// 部品（PontView.Items・PontView.FolderView）の Trace.WriteLine を、ログに警告として入れる（F52）。部品のコードは変えない。
    /// 入れるのは「[部品名] 文」の形だけ。計測・調査の記録（[T13]・[F54] などイシューの ID の頭）や、頭の無い出力は入れない
    /// （.NET では Debug.WriteLine もここへ届くため）。
    /// </summary>
    internal sealed class AppLogTraceListener : TraceListener
    {
        private static readonly Regex ComponentHead = new Regex(@"^\[(?<name>[A-Za-z][A-Za-z0-9]*)\]");
        private static readonly Regex IssueId = new Regex(@"^[BFT]\d+$");

        [ThreadStatic] private static StringBuilder _partial;   // 改行の来ていない Write の分
        [ThreadStatic] private static bool _inside;             // AppLog がデバッガへ出す文で、また入ってこないように

        public AppLogTraceListener()
        {
            Name = "PontViewAppLog";
        }

        public override void Write(string message)
        {
            if (_inside)
            {
                return;
            }
            (_partial ??= new StringBuilder()).Append(message);
        }

        public override void WriteLine(string message)
        {
            if (_inside)
            {
                return;
            }
            string text = message;
            if (_partial != null && _partial.Length > 0)
            {
                text = _partial.Append(message).ToString();
                _partial.Clear();
            }
            if (!IsComponentReport(text))
            {
                return;
            }
            _inside = true;
            try
            {
                AppLog.Write(LogLevel.Warn, null, text);   // 「[部品名] 文」の頭はそのまま
            }
            finally
            {
                _inside = false;
            }
        }

        /// <summary>「[部品名] 文」の形で、部品名がイシューの ID（T13 など）でないものだけを入れる。</summary>
        internal static bool IsComponentReport(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            Match m = ComponentHead.Match(text);
            return m.Success && !IssueId.IsMatch(m.Groups["name"].Value);
        }
    }
}
