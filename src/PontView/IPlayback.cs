using System;

namespace PontView
{
    /// <summary>
    /// 再生の共通の口（F18）。アニメ画像・動画のプレーヤーが実装し、再生バーとつなぎ役（FormMain.Playback）はこの口だけを使う。
    /// 各プレーヤーは自分の時計で動く。呼び出しと知らせは UI スレッドで行う。
    /// </summary>
    public interface IPlayback : IDisposable
    {
        /// <summary>再生中か。</summary>
        bool IsPlaying { get; }

        /// <summary>今の位置（1 周の中の位置。0 〜 Duration）。</summary>
        TimeSpan Position { get; }

        /// <summary>1 周の長さ。</summary>
        TimeSpan Duration { get; }

        /// <summary>シークバーのドラッグ中も位置を動かしてよいか（アニメ画像は true。動画は false で、離したときに移動する）。</summary>
        bool SeekWhileDragging { get; }

        /// <summary>音声があるか（アニメ画像は false）。</summary>
        bool HasAudio { get; }

        /// <summary>音量（0〜100）。音声が無いときは無視する。</summary>
        int Volume { get; set; }

        /// <summary>ミュート。音声が無いときは無視する。</summary>
        bool Muted { get; set; }

        /// <summary>くり返すか。true なら、終わったら先頭から再生し続ける（F20・F37 のループの制御「1 ファイル」。アニメ画像はファイルのくり返しの指定より優先）。</summary>
        bool Repeat { get; set; }

        /// <summary>再生の速さ（1 が等倍。F19）。</summary>
        double Rate { get; }

        /// <summary>再生の速さを変える。対応していない速さなら変えずに false を返す。</summary>
        bool TrySetRate(double rate);

        /// <summary>再生する。終わりで止まっていたら、先頭から再生する。</summary>
        void Play();

        /// <summary>一時停止する。</summary>
        void Pause();

        /// <summary>位置を移動する。再生中かどうかは変えない。</summary>
        void Seek(TimeSpan position);

        /// <summary>再生中かどうかが変わったとき（終わりで止まったときを含む）。</summary>
        event EventHandler StateChanged;

        /// <summary>位置が変わったとき（表示を更新したとき・移動したとき）。</summary>
        event EventHandler PositionChanged;

        /// <summary>再生できなかったとき（再生は止まる）。引数は利用者に見せる理由。</summary>
        event EventHandler<string> Failed;

        /// <summary>終わりまで再生して止まったとき（くり返すときは起きない）。フォルダ全体のループ（F37）が次へ進むのに使う。</summary>
        event EventHandler Ended;
    }
}
