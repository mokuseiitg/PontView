using System;
using System.Drawing;

namespace PontView
{
    /// <summary>
    /// 動画の映像の情報（F47）。動画のプレーヤーが実装し、ステータスバーに大きさとフレームレートを出すのに使う。
    /// 情報は再生を始めてから分かるので、分かったら InfoChanged で知らせる。呼び出しと知らせは UI スレッドで行う。
    /// </summary>
    public interface IVideoInfo
    {
        /// <summary>映像の幅と高さ。まだ分からなければ Size.Empty。</summary>
        Size VideoSize { get; }

        /// <summary>フレームレート（fps）。分からなければ null。</summary>
        double? FrameRate { get; }

        /// <summary>大きさ・フレームレートが分かったとき。</summary>
        event EventHandler InfoChanged;
    }
}
