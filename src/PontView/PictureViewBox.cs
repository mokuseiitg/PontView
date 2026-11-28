using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ページ送りの操作。
    /// </summary>
    public enum PageCommand
    {
        Next,
        Prev,
        First,
        Last
    }

    /// <summary>
    /// フォーカスを受け取れる PictureBox。ホイールとキーを、ページ送り（と再生／一時停止）の要求として通知する。
    /// 一覧・ツリーにフォーカスがあるときのキーは、各コントロールの標準の動作のまま。
    /// </summary>
    public partial class PictureViewBox : PictureBox
    {
        /// <summary>ページ送りが要求されたとき。</summary>
        public event EventHandler<PageCommand> PageCommandRequested;

        /// <summary>再生／一時停止が要求されたとき（SpacePlaysPause が true のときの Space）。</summary>
        public event EventHandler PlayPauseRequested;

        /// <summary>
        /// true なら Space を再生／一時停止、Shift+Space を次の画像にする（再生できるファイルを表示中。F18）。
        /// false なら Space は次、Shift+Space は前の画像。意味はつなぎ役（FormMain.Playback）が決める。
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool SpacePlaysPause { get; set; }

        /// <summary>画像の代わりに中央へ出す知らせ（動画を再生できない理由など）。null なら出さない。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Message
        {
            get => _message;
            set
            {
                if (_message != value)
                {
                    _message = value;
                    Invalidate();
                }
            }
        }
        private string _message;

        public PictureViewBox()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        /// <summary>画像表示部の中身を描く（OnPaint は描画の時間を数えてから、これを呼ぶ。PictureViewBox.Perf.cs）。</summary>
        private void PaintContent(PaintEventArgs pe)
        {
            if (_tiles != null)
            {
                DrawTiles(pe.Graphics, true);   // タイル表示（F90。PictureViewBox.Tiles.cs）
                return;
            }
            long start = _loupeEnabled ? Stopwatch.GetTimestamp() : 0;
            // PictureBox の描画（SizeMode）は使わず、倍率とスクロールの四角に描く（F61。Paint の購読は無い）
            Image image = Image;
            if (!PaintFromLoupeBackground(pe.Graphics, pe.ClipRectangle) && image != null)
            {
                DrawPicture(pe.Graphics, image, ImageBounds);
            }
            if (!string.IsNullOrEmpty(_message))
            {
                TextRenderer.DrawText(pe.Graphics, _message, Font, ClientRectangle, _messageColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
            DrawPageButton(pe.Graphics);
            DrawNotice(pe.Graphics);   // 破損の知らせの帯（B16）。ルーペより下
            DrawLoupe(pe.Graphics);
            if (_loupeEnabled)
            {
                Debug.WriteLine($"[F62] 描画 {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms（{pe.ClipRectangle.Width}×{pe.ClipRectangle.Height}）");   // 重さの計測（#7）
            }
        }

        #region "   背景の色と市松模様（F64）"

        private const int CheckerCell = 8;   // 市松模様のます目の 1 辺（96 dpi。画像の拡大縮小とは関係なく画面の上で一定）
        private TextureBrush _checkerBrush;   // 市松模様の繰り返しのブラシ。設定が変わったときだけ作り直す（null は単色）
        private Color _messageColor = Color.White;   // 知らせの文字の色（背景の明るさで白か黒）

        /// <summary>
        /// 背景を決める。単色なら BackColor だけ、市松模様なら 2 × 2 のます目の絵から繰り返しのブラシを作る。
        /// ます目の位置は画像表示部の左上が基準なので、大きさを変えても模様は流れない。
        /// </summary>
        public void SetBackground(Color color, bool checker, int contrastPercent)
        {
            BackColor = color;
            ForgetLoupeBackground();   // ルーペの覚えた絵は背景を含む（F62）
            _messageColor = CheckerColors.IsLight(color) ? Color.Black : Color.White;
            _checkerBrush?.Dispose();
            _checkerBrush = null;
            if (checker)
            {
                (Color dark, Color light) = CheckerColors.Make(color, contrastPercent);
                int cell = Math.Max(1, (int)Math.Round(CheckerCell * DeviceDpi / 96.0));
                using var tile = new Bitmap(cell * 2, cell * 2);
                using (Graphics g = Graphics.FromImage(tile))
                using (var lightBrush = new SolidBrush(light))
                {
                    g.Clear(dark);
                    g.FillRectangle(lightBrush, cell, 0, cell, cell);   // 右上と左下を明るい色に
                    g.FillRectangle(lightBrush, 0, cell, cell, cell);
                }
                _checkerBrush = new TextureBrush(tile, WrapMode.Tile);   // ブラシは絵を写して持つので、絵はすぐ捨ててよい
            }
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            if (_loupeEnabled && Image != null)
            {
                return;   // ルーペの間は、OnPaint が覚えた絵から背景ごと写す（F62）
            }
            if (_checkerBrush == null)
            {
                base.OnPaintBackground(pevent);
                return;
            }
            pevent.Graphics.FillRectangle(_checkerBrush, ClientRectangle);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _checkerBrush?.Dispose();
                _checkerBrush = null;
                _tileTip?.Dispose();   // F90
                ForgetLoupeBackground();
                DisposeNotice();
            }
            base.Dispose(disposing);
        }

        #endregion

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();   // クリックでフォーカスを受け、以後のキー操作を受け付ける
            if (_tiles != null)
            {
                OnTileMouseDown(e);   // タイル表示の間は、ダブルクリックだけ（F90）
                base.OnMouseDown(e);
                return;
            }
            // ボタンの上かどうかは、直前のマウスの動きではなく、押した位置で決める（マウスの動きの知らせが来なかったときも、押した場所どおりに動く）
            Edge edge = EdgeAt(e.Location);
            if (e.Button == MouseButtons.Left && edge != Edge.None && ButtonRect(edge).Contains(e.Location))
            {
                PageCommandRequested?.Invoke(this, edge == Edge.Left ? PageCommand.Prev : PageCommand.Next);
            }
            else if (e.Button == MouseButtons.Left && e.Clicks >= 2)
            {
                ImageDoubleClicked?.Invoke(this, EventArgs.Empty);   // 全画面の出入り（F61 の D13）。2 回目の押しはクリックにしない
            }
            else if (e.Button == MouseButtons.Left)
            {
                BeginPress(e.Location);   // クリック（離したとき）かドラッグ（動いたとき）かは後で決める（F61 の D7）
            }
            else if (e.Button == MouseButtons.Middle)
            {
                LoupeToggleRequested?.Invoke(this, EventArgs.Empty);   // ルーペ（F62）
            }
            base.OnMouseDown(e);
        }

        /// <summary>
        /// 画像の上（ページ送りのボタンの外）を左クリックしたとき（動かさずに離したとき。動かすとドラッグ。F61 の D7）。
        /// 意味はつなぎ役が決める（アニメ画像なら再生／一時停止。F36）。
        /// </summary>
        public event EventHandler ImageClicked;

        /// <summary>画像の上（ページ送りのボタンの外）を左ダブルクリックしたとき（全画面の出入り。F61）。</summary>
        public event EventHandler ImageDoubleClicked;

        #region "   画面のページ送りボタン（F1）"

        private enum Edge { None, Left, Right }

        private const int ButtonWidth = 44;
        private const int ButtonHeight = 96;
        private const int ButtonMargin = 12;
        private static Font _glyphFont;

        private bool _showPageButtons = true;
        private Edge _hoverEdge;      // マウスがいる端（ボタンを出している端）
        private bool _overButton;     // マウスがボタンの上にある

        /// <summary>
        /// マウスが左右の端に入ったとき、半透明の「前」「次」のボタンを出すか（F1）。
        /// 押せるのはボタンの上だけ（端のどこでもにすると、フォーカスのためのクリックでページが送られるため）。
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowPageButtons
        {
            get => _showPageButtons;
            set
            {
                _showPageButtons = value;
                SetHover(Edge.None, false);
            }
        }

        /// <summary>ボタンを出す端の幅（画像表示部の幅の 15%、80〜160 px）。</summary>
        private int EdgeWidth => Math.Clamp(ClientSize.Width * 15 / 100, 80, 160);

        private Rectangle ButtonRect(Edge edge)
        {
            int x = edge == Edge.Left ? ButtonMargin : ClientSize.Width - ButtonMargin - ButtonWidth;
            return new Rectangle(x, (ClientSize.Height - ButtonHeight) / 2, ButtonWidth, ButtonHeight);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_tiles != null)
            {
                OnTileMouseMove(e.Location);   // F90
                return;
            }
            MoveLoupe(e.Location);
            if (ContinuePress(e))
            {
                return;   // ドラッグ中はページ送りのボタンを出し入れしない（F61）
            }
            Edge edge = EdgeAt(e.Location);
            SetHover(edge, edge != Edge.None && ButtonRect(edge).Contains(e.Location));
        }

        /// <summary>位置が、ボタンを出す端（左・右）のどちらに入っているか。画像が無いとき（知らせだけ・何も表示していない）は出さない。</summary>
        private Edge EdgeAt(Point location)
        {
            if (!_showPageButtons || _loupeEnabled || Image == null || ClientSize.Width <= EdgeWidth * 2)   // ルーペの間は出さない（F62）
            {
                return Edge.None;
            }
            return location.X < EdgeWidth ? Edge.Left : (location.X >= ClientSize.Width - EdgeWidth ? Edge.Right : Edge.None);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            OnTileMouseLeave();   // F90
            SetHover(Edge.None, false);
            MoveLoupe(null);
        }

        /// <summary>出すボタンが変わったときだけ、ボタンのあたりを描き直す。</summary>
        private void SetHover(Edge edge, bool over)
        {
            if (edge == _hoverEdge && over == _overButton)
            {
                return;
            }
            Invalidate(Rectangle.Inflate(ButtonRect(Edge.Left), 2, 2));
            Invalidate(Rectangle.Inflate(ButtonRect(Edge.Right), 2, 2));
            _hoverEdge = edge;
            _overButton = over;
            if (over)
            {
                Cursor = Cursors.Hand;
            }
            else
            {
                ResetCursor();   // フォームのカーソル（待ちカーソル。F54）を受け継ぐ
            }
        }

        /// <summary>角の丸い半透明の黒に、白の「＜」「＞」を描く。ボタンの上ではもう少し濃くする。</summary>
        private void DrawPageButton(Graphics g)
        {
            if (_hoverEdge == Edge.None)
            {
                return;
            }
            Rectangle rect = ButtonRect(_hoverEdge);
            if (_glyphFont == null)
            {
                _glyphFont = new Font(ToolGlyphs.IconFont.FontFamily, 20f);
            }
            using (var path = new GraphicsPath())
            using (var back = new SolidBrush(Color.FromArgb(_overButton ? 160 : 90, Color.Black)))
            {
                const int r = 16;   // 角の丸みの直径
                path.AddArc(rect.Left, rect.Top, r, r, 180, 90);
                path.AddArc(rect.Right - r, rect.Top, r, r, 270, 90);
                path.AddArc(rect.Right - r, rect.Bottom - r, r, r, 0, 90);
                path.AddArc(rect.Left, rect.Bottom - r, r, r, 90, 90);
                path.CloseFigure();
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(back, path);
                g.SmoothingMode = old;
            }
            string glyph = _hoverEdge == Edge.Left ? ToolGlyphs.PrevPage : ToolGlyphs.NextPage;
            TextRenderer.DrawText(g, glyph, _glyphFont, rect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        #endregion

        /// <summary>矢印キーなどを、フォーカス移動ではなくこのコントロールのキー入力として扱う。</summary>
        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                case Keys.PageUp:
                case Keys.PageDown:
                case Keys.Home:
                case Keys.End:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_tiles == null && HandleZoomKey(e))   // +・-・0・Ctrl+矢印（F61）。タイル表示の間は使わない（F90）
            {
                e.Handled = true;
                base.OnKeyDown(e);
                return;
            }
            PageCommand? command = null;
            switch (e.KeyCode)
            {
                case Keys.Right:
                case Keys.Down:
                case Keys.PageDown:
                    command = PageCommand.Next;
                    break;
                case Keys.Left:
                case Keys.Up:
                case Keys.PageUp:
                    command = PageCommand.Prev;
                    break;
                case Keys.Space:
                    if (SpacePlaysPause && !e.Shift)
                    {
                        e.Handled = true;
                        PlayPauseRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    }
                    // 再生できるファイルでは Shift+Space が次。静止画では Space が次、Shift+Space が前
                    command = (SpacePlaysPause || !e.Shift) ? PageCommand.Next : PageCommand.Prev;
                    break;
                case Keys.Home:
                    command = PageCommand.First;
                    break;
                case Keys.End:
                    command = PageCommand.Last;
                    break;
            }
            if (command.HasValue)
            {
                e.Handled = true;
                PageCommandRequested?.Invoke(this, command.Value);
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (e.Delta != 0 && (ModifierKeys & Keys.Control) != 0)
            {
                if (_tiles != null)
                {
                    base.OnMouseWheel(e);
                    return;   // タイル表示の間は拡大縮小しない（F90）
                }
                ZoomStep(e.Delta > 0, e.Location);   // Ctrl+ホイールはマウスの位置を中心に拡大縮小（F61 の D3）
            }
            else if (e.Delta != 0)
            {
                PageCommandRequested?.Invoke(this, e.Delta < 0 ? PageCommand.Next : PageCommand.Prev);   // ホイールは常にページ送り（D4）
            }
            base.OnMouseWheel(e);
        }
    }
}
