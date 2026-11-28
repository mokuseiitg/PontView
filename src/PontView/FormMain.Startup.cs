using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 起動時の、前回の場所の復元（B19）。ウィンドウを先に表示し、ネットワークの場所は背景で確認してから移動する。
    /// 確認中は Esc・ボタン・別の場所への移動でキャンセルできる。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>ネットワークの場所の確認を待つ制限時間。</summary>
        private static readonly TimeSpan RestoreTimeout = TimeSpan.FromSeconds(15);

        private CancellationTokenSource _restoreCts;

        /// <summary>
        /// 復元できなかった（確認中・失敗・キャンセル・ネットワークノード）前回のネットワークの場所。
        /// 終了時に前回の場所として保存し直す。ネットワークが一時的に使えないだけで、前回の場所を失わないため。
        /// ユーザーが別の場所へ移動したら null にする。
        /// </summary>
        private string _unrestoredPath;
        private ToolStripButton _restoreCancelButton;

        /// <summary>
        /// キャンセルボタン・Esc キー・表示後の復元を登録する。InitSortPaging の後（ステータス表示の作成後）に呼ぶ。
        /// </summary>
        private void InitStartup()
        {
            DecoderWarmUp.Start();   // 最初の 1 枚が WIC・Skia の初期化を待たないよう、背景で温めておく（T28）

            _restoreCancelButton = new ToolStripButton("キャンセル") { Visible = false };
            _restoreCancelButton.Click += (s, e) => CancelRestore();
            statusStrip1.Items.Add(_restoreCancelButton);

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && _restoreCts != null)
                {
                    e.Handled = true;
                    CancelRestore();
                }
            };

            Shown += async (s, e) =>
            {
                try
                {
                    RestoreShelfView();   // 本棚表示で終了していたら、本棚表示で起動する（F32、FormMain.Shelf.cs）
                    await RestoreLastLocationAsync();
                }
                finally
                {
                    ShowStartupNotices();   // 壊れた設定ファイルなどの知らせは、復元の知らせの後に出す（B60、FormMain.StartupNotice.cs）
                }
            };
        }

        /// <summary>復元の確認中なら取りやめる。ユーザーが別の場所へ移動したときにも呼ぶ。</summary>
        private void CancelRestore()
        {
            _restoreCts?.Cancel();
        }

        /// <summary>
        /// ユーザーが別の場所へ移動した。復元できなかった前回の場所は、もう残さない。
        /// </summary>
        private void OnNavigatedByUser()
        {
            CancelRestore();
            _unrestoredPath = null;
        }

        /// <summary>
        /// 前回の場所へ移動する。ローカルはすぐ移動する。ネットワークドライブと共有（UNC）は、背景で応答を確認してから移動する
        /// （共有は、T14 で「ネットワーク」ノードを列挙せずに開けるようになったので、B19 の暫定対策を外した）。
        /// 「ネットワーク」ノードそのものは復元しない（コンピュータの探索で UI が止まるため。アドレスバーに前回のパスを残す）。
        /// 本棚表示で起動したとき（F32）は、隠れているフォルダ表示の場所を戻すだけで、アドレスバーにフォーカスを移さない。
        /// </summary>
        private async Task RestoreLastLocationAsync()
        {
            string path = _viewHistory.LastLocation;   // 前回の場所は履歴から（F9）
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            if (SlowLocation.IsNetworkNamespace(path) && !SlowLocation.IsUncPath(path))
            {
                _unrestoredPath = path;
                if (!_shelfView)
                {
                    _statusLabel.Text = "前回の場所（ネットワーク）は復元しませんでした。Enter で移動できます";
                    FocusAddressBar();   // Enter で、前回の場所へ移動できるように（F24）
                }
                return;
            }

            if (!SlowLocation.IsNetworkDrivePath(path) && !SlowLocation.IsUncPath(path))
            {
                PrepareLastImage(path);   // 前回の画像を自動表示に渡す（F23、FormMain.History.cs）
                if (!await NavigateToPathAsync(path))   // 無ければ、あるところまで開く
                {
                    _selectAfterNavigate = null;   // 前回の場所でないので、前回の画像は探さない
                    _statusLabel.Text = $"前回の場所が見つからないため、見つかったところまで開きました: {path}";
                }
                return;
            }

            // ネットワークドライブ・共有: 確認中はキャンセルできる
            var cts = new CancellationTokenSource();
            _restoreCts = cts;
            _unrestoredPath = path;   // 確認中に終了しても、前回の場所を残す
            _statusLabel.Text = $"前回の場所を確認しています: {path}（Esc でキャンセル）";
            _restoreCancelButton.Visible = true;
            ProbeResult result = await SlowLocation.ProbeAsync(path, RestoreTimeout, cts.Token);
            _restoreCancelButton.Visible = false;
            bool canceled = cts.IsCancellationRequested;
            _restoreCts = null;
            cts.Dispose();

            if (result == ProbeResult.Reachable && !canceled && !IsDisposed)
            {
                _statusLabel.Text = "";
                _unrestoredPath = null;
                PrepareLastImage(path);   // F23
                if (!await NavigateToPathAsync(path))
                {
                    _selectAfterNavigate = null;
                    _unrestoredPath = path;   // 前回の場所を失わない
                    _statusLabel.Text = $"前回の場所へ移動できませんでした: {path}";
                }
                return;
            }
            if (!_shelfView)
            {
                FocusAddressBar();   // 復元できなかったので、Enter で移動できるように（F24）
            }
            switch (result)
            {
                case ProbeResult.TimedOut:
                    _statusLabel.Text = $"前回の場所は応答がないため復元しませんでした: {path}";
                    AppLog.Warn("FormMain.Startup", $"前回の場所は応答がないため復元しない（{RestoreTimeout.TotalSeconds:0} 秒）: {path}");
                    break;
                case ProbeResult.Unreachable:
                    _statusLabel.Text = $"前回の場所が見つからないため復元しませんでした: {path}";
                    AppLog.Warn("FormMain.Startup", $"前回の場所が見つからないため復元しない: {path}");
                    break;
                default:
                    _statusLabel.Text = "前回の場所の復元をキャンセルしました";
                    break;
            }
        }
    }
}
