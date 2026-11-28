using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace PontView
{
    /// <summary>
    /// 起動したとき、動画・アニメ画像を再生するか（F18 の 4.2 の c）。ファイルを切り替えたときは、どちらでも前の状態を引き継ぐ。
    /// </summary>
    public enum StartupPlayback
    {
        /// <summary>止めた状態で始める（既定）。</summary>
        Paused,

        /// <summary>前回終了したときの状態（再生中か止めていたか）に合わせる。</summary>
        LastState
    }

    /// <summary>
    /// 再生が終わったときの動き（F37 のループの制御）。
    /// </summary>
    public enum PlaybackLoop
    {
        /// <summary>最後で止まる（既定）。</summary>
        None,

        /// <summary>同じファイルを先頭から再生し続ける。</summary>
        One,

        /// <summary>一覧の次の動画・アニメ画像へ進む。最後のあとは先頭へ戻る。</summary>
        Folder
    }

    /// <summary>
    /// 画像の読み込みモード。高速なページ送り（連続スクロール）で、どの画像を表示するかを決める。
    /// どちらも、同時に読み込むのは1枚だけ（メモリを抑える、B22）。
    /// </summary>
    public enum PictureLoadMode
    {
        /// <summary>
        /// 完了を優先する。読み込みを始めたら必ず完了して表示する。表示したとき、今の選択画像が別のものなら、続けてそれを読み込む。
        /// 連続スクロール中も、読み込めた画像が順に表示される。
        /// </summary>
        CompleteFirst,

        /// <summary>
        /// 最新を優先する。新しい要求が来たら、読み込み中の結果は捨てる。止まるまで表示が変わらないが、最後の画像だけを読む。
        /// </summary>
        LatestFirst,

        /// <summary>
        /// 表示が済むまで次へ送らない（F14）。今の画像を差し替えて描き終えるまで、ページ送りを捨てる（選択も動かさない）。
        /// 続けて送っても、途中の画像を飛ばさず 1 枚ずつ表示する。読み込みは完了優先と同じ道を通る。
        /// </summary>
        WaitShown
    }

    /// <summary>左ペインのツリーの表示（F32）。</summary>
    public enum FilerView
    {
        /// <summary>フォルダ表示（デスクトップ起点のシェルのツリー）。</summary>
        Folder,

        /// <summary>本棚表示。</summary>
        Shelf
    }

    public class AppSettings
    {

        public List<string> ArchveExtentions = new List<string>();

        public List<string> ViewExtentions = new List<string>();

        /// <summary>動画の拡張子（F18）。表示する拡張子（ViewExtentions）とは別に持つ。</summary>
        public List<string> VideoExtentions = new List<string>();

        /// <summary>アニメーション（GIF・アニメ WebP）を再生するか。切ると最初のフレームを静止画で表示する（F35）。</summary>
        public bool PlayAnimation = true;

        /// <summary>動画を VLC で再生するか。切ると Windows の標準（MFPlay）で再生する（F35）。</summary>
        public bool UseVlc = true;

        /// <summary>画像表示部の左右の端に、ページ送りのボタンを出すか（F1）。</summary>
        public bool ShowPageButtons = true;

        /// <summary>起動したときの再生（F18）と、終了したとき止めていたか（StartupPlayback が LastState のときに使う）。</summary>
        public StartupPlayback StartupPlayback = StartupPlayback.Paused;
        public bool LastPlaybackPaused = true;

        /// <summary>ループの制御（F37）。再生が終わったとき、止まる・同じファイルをくり返す・次の再生できるファイルへ進む。</summary>
        public PlaybackLoop PlaybackLoop = PlaybackLoop.None;

        /// <summary>自動ループ（F37）。アニメ画像は、ファイルのループの指定に従ってくり返す（指定が無いときもくり返す）。</summary>
        public bool AutoLoop = true;

        /// <summary>動画の音量（0〜100）とミュート（F18）。</summary>
        public int Volume = 100;
        public bool Muted = false;

        /// <summary>書庫の中の動画を取り出して再生する上限（MB）。非ソリッドは動画の大きさ、ソリッドは前の分を含めて読む量（F18）。</summary>
        public int ArchiveVideoLimitMB = 256;
        public int SolidArchiveVideoLimitMB = 200;

        /// <summary>
        /// 古い版の前回の場所（平文）。読むためだけに残す。起動時に履歴（config/history.dat）へ移して空にする（F9）。
        /// </summary>
        public string LastImagePath = "";

        /// <summary>履歴（最近開いた場所・検索の文字・前回の画像）を記録する。OFF でも前回の場所は覚える（F9 の D4）。</summary>
        public bool RecordHistory = true;

        /// <summary>履歴を再起動後も残す。OFF なら起動中だけ持ち、ファイルには前回の場所だけを書く（F9 の D5）。</summary>
        public bool KeepHistoryAfterRestart = true;

        /// <summary>起動時に前回の画像を表示する（F23）。</summary>
        public bool ShowLastImageAtStartup = true;

        /// <summary>最近開いた場所の件数（F79。1〜100）と、検索の文字の件数（F80。1〜30）。範囲の外は収めて使う（F9 の D17・D19）。</summary>
        public int RecentPlaceLimit = HistoryData.DefaultRecentPlaceLimit;
        public int SearchTextLimit = HistoryData.DefaultSearchTextLimit;

        /// <summary>一覧の並び設定（フォルダ用）。</summary>
        public ListSortSettings SortFolder = new ListSortSettings();

        /// <summary>一覧の並び設定（書庫内用）。</summary>
        public ListSortSettings SortArchive = new ListSortSettings();

        /// <summary>一覧の並び設定（検索用。既定は場所の自然順で、同じ場所の中は名前。F38）。</summary>
        public ListSortSettings SortSearch = new ListSortSettings { Column = SortColumn.Location, FoldersFirst = false };

        /// <summary>一覧の並び設定（本棚の一覧用。フォルダ用・書庫内用に続く 3 つ目。既定は登録順。F40）。</summary>
        public ListSortSettings SortShelf = new ListSortSettings { Column = SortColumn.Order, FoldersFirst = false };

        /// <summary>検索の対象（画像・動画／書庫／フォルダ）と、検索場所を「この場所の下」にするか（F38。場所のパスは保存しない）。</summary>
        public bool SearchPictures = true;
        public bool SearchArchives = true;
        public bool SearchFolders = true;
        public bool SearchUnderLocation = false;

        /// <summary>入力中に自動で検索するか（入力が止まってから少し待つ）と、自動で検索する最小の文字数（F38）。</summary>
        public bool SearchAutoRun = true;
        public int SearchAutoMinLength = 2;

        /// <summary>検索のオプション（F38。Everything の修飾子 case: ww: path: regex: diacritics: として、利用者の文字だけに付ける）。</summary>
        public bool SearchMatchCase = false;
        public bool SearchWholeWord = false;
        public bool SearchMatchPath = false;
        public bool SearchRegex = false;
        public bool SearchDiacritics = false;

        /// <summary>検索表示の「場所」の列の幅（0 は既定。F38）。</summary>
        public int SearchLocationColumnWidth = 0;

        /// <summary>本棚の一覧の登録日時の列の幅（F40）。0 は既定の幅。</summary>
        public int ShelfAddedColumnWidth = 0;

        /// <summary>ページ送りで、端から反対の端へ戻るか（ループ）。</summary>
        public bool PageLoop = false;

        /// <summary>フォルダ・書庫を開いたとき、最初の画像を自動で表示するか（F16）。</summary>
        public bool AutoShowFirstImage = true;

        /// <summary>画像の読み込みモード（連続スクロール中の表示の仕方）。オプション画面ができるまでは、メニュー「表示」で切り替える。</summary>
        public PictureLoadMode PictureLoadMode = PictureLoadMode.CompleteFirst;

        /// <summary>左ペインの希望幅（px、0 は未設定）。ユーザーがスプリッタを動かした値（F25）。</summary>
        public int LeftPaneWidth = 0;

        /// <summary>フォルダのパネルの上（ツリー）の希望高さ（px、0 は未設定）。ユーザーがスプリッタを動かした値（F25）。</summary>
        public int TreeHeight = 0;

        /// <summary>本棚のパネルの上（本棚のツリー）の希望高さ（px、0 は未設定でフォルダの高さを使う。T22）。</summary>
        public int ShelfTreeHeight = 0;

        /// <summary>検索のパネルの上（検索欄）の希望高さ（px、0 は未設定でフォルダの高さを使う。T22）。</summary>
        public int SearchTopHeight = 0;

        /// <summary>本棚のパネルを右ペインに置くか（F56。既定は左＝今までと同じ）。</summary>
        public bool ShelfPanelRight = false;

        /// <summary>検索のパネルを右ペインに置くか（F56）。</summary>
        public bool SearchPanelRight = false;

        /// <summary>右ペインの希望幅（px、0 は未設定。F56）。</summary>
        public int RightPaneWidth = 0;

        /// <summary>本棚・検索の両方を右に置いたとき、右ペインで出しているほう（"Shelf"・"Search"。F56）。</summary>
        public string RightPaneTab = "Shelf";

        /// <summary>左ペインを自動的に隠すか（F57。既定は固定＝今までと同じ）。</summary>
        public bool LeftPaneAutoHide = false;

        /// <summary>右ペインを自動的に隠すか（F57）。</summary>
        public bool RightPaneAutoHide = false;

        /// <summary>ウィンドウの位置・大きさ（通常状態のもの）。幅が 0 のときは未設定（F25）。</summary>
        public int WindowX = 0;
        public int WindowY = 0;
        public int WindowWidth = 0;
        public int WindowHeight = 0;

        /// <summary>最大化で終了したか（F25）。</summary>
        public bool WindowMaximized = false;

        /// <summary>一覧の列幅（列の順）。空のときは既定値を使う（F26）。F87 からはフォルダの一覧（ファイルリスト）だけの幅。</summary>
        public List<int> ColumnWidths = new List<int>();

        /// <summary>
        /// 一覧ごとの列幅と列の並び（F87）。幅は列の番号の順、並びは列の番号ごとの左からの位置（DisplayIndex）。空のときは既定。
        /// 本棚・検索の幅が空のときは、F86 までの共有の幅（ColumnWidths・SearchLocationColumnWidth・ShelfAddedColumnWidth）から始める。
        /// </summary>
        public List<int> FolderListColumnOrder = new List<int>();
        public List<int> ShelfListColumnWidths = new List<int>();
        public List<int> ShelfListColumnOrder = new List<int>();
        public List<int> SearchListColumnWidths = new List<int>();
        public List<int> SearchListColumnOrder = new List<int>();
        public List<int> ParentListColumnOrder = new List<int>();

        /// <summary>書庫内のファイルを外部アプリへ渡すために一時フォルダへ取り出すとき、このサイズ（MB）を超えたら確認する。0 は確認しない（F31）。</summary>
        public int ArchiveExtractWarnMB = 500;

        /// <summary>メニューバーを表示するか（F29）。false のときは隠し、Alt キーで一時的に出す。</summary>
        public bool ShowMenuBar = true;

        /// <summary>Backspace キーで履歴を戻るか（F48）。文字の入力中は、この設定に関係なく文字の削除。</summary>
        public bool BackspaceGoesBack = true;

        /// <summary>Delete キーでファイル・フォルダを削除するか（F51）。false でも、右クリックの「削除」では削除できる。</summary>
        public bool DeleteKeyDeletes = true;

        /// <summary>ツリー・一覧を表示するか（F30。両方 false のときは、左のペインごと隠す）。</summary>
        public bool ShowTreePane = true;
        public bool ShowListPane = true;

        /// <summary>フォルダのパネルの上に、ツリーの代わりに親フォルダの一覧を出すか（F83。既定はツリー）。</summary>
        public bool ShowParentList = false;

        /// <summary>親フォルダの一覧で、書庫の中でも本当の親を出すか（F83 の D26。既定は書庫が置いてあるフォルダを出す）。</summary>
        public bool ParentListIntoArchives = false;

        /// <summary>親フォルダの一覧の並び（F83。下の一覧の並びとは別に 1 つだけ。既定は更新日時の新しい順で、フォルダと書庫を混ぜる）。</summary>
        public ListSortSettings ParentListSort = new ListSortSettings { Column = SortColumn.Updated, Descending = true, FoldersFirst = false };

        /// <summary>親フォルダの一覧の列幅（F83。列の番号の順。空のときは既定値）。</summary>
        public List<int> ParentListColumnWidths = new List<int>();

        /// <summary>アドレスバーを左ペインの幅にするか。false はウィンドウ幅いっぱい（F28）。</summary>
        public bool AddressBarInLeftPane = false;

        /// <summary>アドレスバーを表示するか（F58。メニュー「表示」の「アドレスバー」）。</summary>
        public bool ShowAddressBar = true;

        /// <summary>ページのシークバー（ウィンドウの下部）を表示するか（F53。メニュー「表示」の「シークバー」）。</summary>
        public bool ShowPageSeekBar = true;

        /// <summary>画像表示部をタイル表示にするか（F90。メニュー「表示」の「タイル表示」・イメージバーのボタン）。</summary>
        public bool TileMode = false;

        /// <summary>タイル表示で並べる枚数（F90。2・4・6・9・12。ほかの値なら 4 にする）。</summary>
        public int TileCount = 4;

        /// <summary>タイル表示で右から左へ並べるか（F90。false は左から右へ）。</summary>
        public bool TileRightToLeft = false;

        /// <summary>処理時間を log\perf_*.tsv に記録するか（T7。速さの調べ用。既定は記録しない）。</summary>
        public bool PerfLogEnabled = false;

        /// <summary>画像表示部の背景の色（F64）。「#RRGGBB」。読めない値なら既定の黒にする。</summary>
        public string BackgroundColor = "#000000";

        /// <summary>画像表示部の背景を市松模様にするか（F64）。2 色は背景の色の明るさを ± CheckerContrast % 動かして作る。</summary>
        public bool CheckerBackground = false;
        public int CheckerContrast = 6;

        /// <summary>ルーペの拡大率（F62）。LoupeRenderer.Scales の番号（1.5・2・3・4・6・8 倍）。既定は 2 倍。</summary>
        public int LoupeScale = 1;

        /// <summary>ルーペの窓の大きさ（px、各 100〜1,200。F62）。</summary>
        public int LoupeWidth = 320;
        public int LoupeHeight = 240;

        /// <summary>終了時のツリーの表示。本棚表示で終了したら、本棚表示で起動する（F32）。</summary>
        public FilerView FilerView = FilerView.Folder;

        /// <summary>本棚表示で選んでいた本棚・登録項目の番号（-1 は無し。パスは入れない。F32）。</summary>
        public int LastShelfIndex = -1;
        public int LastShelfEntryIndex = -1;

        /// <summary>異常（例外・OS の API の失敗）と環境の情報を、exe の隣の log に残すか（F52。既定は ON）。</summary>
        public bool LogEnabled = true;

        /// <summary>ログに書くパスの扱い（T23）。0: そのまま（既定）・1: 名前だけ・2: 伏せる。範囲の外は 0 とみなす。</summary>
        public int LogPathMode = 0;

        /// <summary>拡張子の設定の版。後から対応した形式を、既存の設定へ 1 度だけ足すために使う（F13）。</summary>
        public int ExtentionsVersion = 0;

        /// <summary>OS のコーデック（WIC）で読める形式も一覧の対象にするか（B25。既定は ON）。</summary>
        public bool UseWicCodecs = true;

        /// <summary>カメラの RAW は、埋め込みのプレビューが十分大きければそれを出すか（F67 の D2。既定は ON。OFF なら常に現像する）。</summary>
        public bool RawUsePreview = true;

        /// <summary>RAW のプレビューを使う大きさの下限（長辺の px、500〜20,000。F67 の D2）。</summary>
        public int RawPreviewMinSize = 2000;

        /// <summary>画像表示部の表示モードと、倍率を指定のモードの倍率（%、1〜800）（F61 の D1・D17）。</summary>
        public ViewFitMode ViewFitMode = ViewFitMode.Whole;
        public int ViewPercent = 100;

        /// <summary>合わせるモードで、小さい画像は拡大しないか（F61 の D1。既定は OFF＝拡大する）。</summary>
        public bool ViewNoEnlarge = false;

        /// <summary>拡大縮小した倍率を、次の画像でも保つか（F61 の D2。既定は OFF）。</summary>
        public bool KeepZoom = false;

        /// <summary>画像のバイト列のキャッシュの上限（MB、64〜4,096。T21 の D9）。空き実メモリの 1/8 を超えない。</summary>
        public int ByteCacheLimitMB = 512;

        /// <summary>先読みするか（F59 の D9。既定は ON）と、進む向き・戻る向きの枚数、デコードまでする枚数。</summary>
        public bool PrefetchEnabled = true;
        public int PrefetchAhead = 3;
        public int PrefetchBehind = 1;
        public int PrefetchDecode = 2;   // 2 枚は同時にデコードする（T29 の D6・D7。前の既定は 1）

        /// <summary>表示した画像が途中で切れていないかを、表示のあとに背景で調べるか（B16。既定は ON）。</summary>
        public bool CheckImageIntegrity = true;

        /// <summary>設定画面の窓の大きさと、最後に開いた分類の名前（F13。パスは入れない）。</summary>
        public int SettingsWindowWidth = 720;
        public int SettingsWindowHeight = 540;
        public string SettingsLastPage = "";

        /// <summary>既定の拡張子（初回起動と、設定画面の「既定に戻す」で使う）。</summary>
        public static readonly string[] DefaultViewExtentions = { ".avif", ".bmp", ".gif", ".jpe", ".jpeg", ".jpg", ".png", ".tif", ".tiff", ".webp" };
        public static readonly string[] DefaultVideoExtentions = { ".avi", ".flv", ".m4v", ".mkv", ".mov", ".mp4", ".ts", ".webm", ".wmv" };
        public static readonly string[] DefaultArchveExtentions = { ".7z", ".rar", ".zip" };



        [XmlIgnore]
        public static AppSettings Instance { get { return _instance; } }

        /// <summary>
        /// 一覧に出して表示する拡張子（画像か動画）か。ext は小文字の ".jpg" の形。
        /// UseWicCodecs なら、OS の WIC のデコーダが名乗る拡張子（カメラの RAW も。F67）も含める（B25。設定ファイルには書かない）。
        /// </summary>
        public bool IsShowable(string ext)
        {
            return ViewExtentions.Contains(ext) || VideoExtentions.Contains(ext) || (UseWicCodecs && WicCodecs.IsAutoExtension(ext));
        }

        /// <summary>動画のファイル（拡張子で判定）か。</summary>
        public bool IsVideo(string path)
        {
            return VideoExtentions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        [XmlIgnore]
        private static AppSettings _instance = new AppSettings();


        /// <summary>
        /// 設定ファイルディレクトリ
        /// </summary>
        [XmlIgnoreAttribute]
        public string _settingFileDirectory = "";

        /// <summary>
        /// 設定ファイルディレクトリ
        /// </summary>
        [XmlIgnoreAttribute]
        public string SettingFileDirectory
        {
            get { return _settingFileDirectory; }
            set { _settingFileDirectory = value; }
        }

        /// <summary>
        /// 設定ファイル名
        /// </summary>
        [XmlIgnoreAttribute]
        public string _settingFileName = "";

        /// <summary>
        /// 設定ファイル名+拡張子
        /// </summary>
        [XmlIgnoreAttribute]
        public string SettingFileName
        {
            get { return _settingFileName; }
            set { _settingFileName = value; }
        }


        /// <summary>
        /// 設定ファイルパス
        /// </summary>
        [XmlIgnoreAttribute]
        public string SettingFilePath
        {
            get { return Path.Combine(_settingFileDirectory, _settingFileName); }
        }

        private void Normalization()
        {
            if (ViewExtentions.Count <= 0)
            {
                ViewExtentions.AddRange(DefaultViewExtentions);
            }
            // 後から対応した形式は、既存の設定ファイルにも 1 度だけ足す（WebP は SkiaSharp で読む、B10）。
            // 設定画面（F13）で利用者が外したものを、起動のたびに戻さないよう、足したら版を上げる
            if (ExtentionsVersion < 1)
            {
                if (!ViewExtentions.Contains(".webp"))
                {
                    ViewExtentions.Add(".webp");
                    ViewExtentions.Sort();
                }
                ExtentionsVersion = 1;
            }
            // AVIF は OS のコーデック（WIC）で読む（B25）。拡張機能が無い PC でも一覧に出し、開いたら理由を出す
            if (ExtentionsVersion < 2)
            {
                if (!ViewExtentions.Contains(".avif"))
                {
                    ViewExtentions.Add(".avif");
                    ViewExtentions.Sort();
                }
                ExtentionsVersion = 2;
            }

            if (VideoExtentions.Count <= 0)
            {
                VideoExtentions.AddRange(DefaultVideoExtentions);
            }

            if (ArchveExtentions.Count <= 0)
            {
                ArchveExtentions.AddRange(DefaultArchveExtentions);
            }
            for (int i = ViewExtentions.Count - 1; i >= 0; i--)
            {
                if (ViewExtentions.IndexOf(ViewExtentions[i]) != i)
                    ViewExtentions.RemoveAt(i);
            }
            for (int i = ArchveExtentions.Count - 1; i >= 0; i--)
            {
                if (ArchveExtentions.IndexOf(ArchveExtentions[i]) != i)
                    ArchveExtentions.RemoveAt(i);
            }

        }


        /// <summary>
        /// コンストラクタ
        /// </summary>
        public AppSettings()
        {
            SettingFileDirectory = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "config");
            SettingFileName = "settings.xml";

        }


        public static bool SaveFile()
        {
            return SaveFile(_instance, _instance.SettingFilePath);
        }

        /// <summary>
        /// 設定を既定ファイル(SettingFilePath)に保存する
        /// </summary>
        /// <param name="setting"></param>
        /// <returns></returns>
        public static bool SaveFile(AppSettings setting)
        {
            if(SaveFile(setting, setting.SettingFilePath))
            {
                setting.Normalization();
                return true;
            }
            return false;
        }

        /// <summary>
        /// 設定を指定ファイルに保存する
        /// </summary>
        /// <param name="setting"></param>
        /// <param name="fileName"></param>
        /// <returns></returns>
        public static bool SaveFile(AppSettings setting, string filePath)
        {
            // 読めなかった設定ファイルを写せなかった起動では、その中身を上書きしない（B63）
            if (LoadFailure?.SaveBlocked == true)
            {
                if (!_saveBlockedLogged)
                {
                    _saveBlockedLogged = true;
                    AppLog.Warn("AppSettings", "読めなかった設定ファイルを残せていないので、この起動の間は設定を保存しない");
                }
                return false;
            }

            //ディレクトリの自動作成
            if (Directory.Exists(setting.SettingFileDirectory) == false)
            {
                Directory.CreateDirectory(setting.SettingFileDirectory);
            }

            //＜XMLファイルに書き込む＞
            //XmlSerializerオブジェクトを作成
            //書き込むオブジェクトの型を指定する
            System.Xml.Serialization.XmlSerializer serializer1 = new System.Xml.Serialization.XmlSerializer(typeof(AppSettings));
            try
            {
                //ファイルを開く（UTF-8 BOM無し）
                using (System.IO.FileStream fs = new System.IO.FileStream(setting.SettingFilePath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (System.IO.StreamWriter sw = new System.IO.StreamWriter(fs, new System.Text.UTF8Encoding(false)))
                {
                    //シリアル化し、XMLファイルに保存する
                    serializer1.Serialize(sw, setting);
                    //閉じる
                    sw.Close();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("AppSettings", $"設定を保存できません: {setting.SettingFilePath}", ex);
                return false;
            }
            return true;
        }

        public static bool LoadFile()
        {
            return LoadFile(ref _instance, _instance.SettingFilePath);
        }

        /// <summary>
        /// xmlファイルから設定を読み込み
        /// </summary>
        /// <param name="setting"></param>
        /// <param name="filePath">相対パスのときはexe</param>
        /// <returns></returns>
        public static bool LoadFile(ref AppSettings setting, string filePath)
        {
            //＜XMLファイルから読み込む＞
            //XmlSerializerオブジェクトの作成
            System.Xml.Serialization.XmlSerializer serializer2 = new System.Xml.Serialization.XmlSerializer(typeof(AppSettings));
            //ファイルを開く
            try
            {
                using (System.IO.FileStream fs = new System.IO.FileStream(setting.SettingFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (System.IO.StreamReader sr = new System.IO.StreamReader(fs, new System.Text.UTF8Encoding(false)))
                {
                    //XMLファイルから読み込み、逆シリアル化する
                    setting = (AppSettings)serializer2.Deserialize(sr);
                }
                setting.Normalization();
            }
            catch (FileNotFoundException ex)
            {
                Debug.WriteLine(ex.ToString());
                setting.Normalization();   // 初回起動: 既定の拡張子を入れる（B18）
                return false;
            }
            catch (DirectoryNotFoundException ex)
            {
                Debug.WriteLine(ex.ToString());
                setting.Normalization();   // 初回起動: 既定の拡張子を入れる（B18）
                return false;
            }
            catch (Exception ex)
            {
                // 壊れた XML・知らない値・読み取りの失敗: 落とさずに既定の設定で起動し、読めなかったファイルを写して残す（B63）
                LoadFailure = SettingsLoadFailure.Create(setting.SettingFilePath, ex);
                setting = new AppSettings();
                setting.Normalization();
                return false;
            }
            return true;
        }

        /// <summary>設定ファイルを読めなかったときの内容（B63）。読めたときは null。起動の途中で Report して知らせる。</summary>
        internal static SettingsLoadFailure LoadFailure { get; private set; }

        private static bool _saveBlockedLogged;   // 保存を止めたことは 1 度だけログに残す（B63）


    }
}
