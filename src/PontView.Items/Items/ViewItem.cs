using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// ツリー・一覧で扱う場所と項目（T16）。フォルダ・書庫・書庫の中・シェルの最上位を同じ型で扱う。
    /// 名前・パス・種類・親は作ったら変えない。表示名だけは、あとから分かったもの（desktop.ini の名前など）に差し替えてよい。
    /// </summary>
    public abstract class ViewItem
    {
        private string _displayName;

        protected ViewItem(ItemContext context, ViewItem parent, string name, string fullPath, ViewItemKind kind, ItemInfo info)
        {
            Context = context;
            Parent = parent;
            Name = name ?? "";
            FullPath = fullPath ?? "";
            Kind = kind;
            Info = info;
        }

        /// <summary>項目が共有する設定と部品（書庫の拡張子・目録の覚え・シェルの作業スレッド）。</summary>
        public ItemContext Context { get; }

        /// <summary>親。ツリーの最上位と、パスから単独で作った項目は null のことがある。</summary>
        public ViewItem Parent { get; }

        /// <summary>ファイル名（書庫の中は項目の名前）。パスの組み立てと照合に使う。</summary>
        public string Name { get; }

        /// <summary>表示名。既定は Name。シェルの名前（ドライブの「DATA (D:)」・ローカライズされたフォルダ名）に差し替えることがある。</summary>
        public string DisplayName
        {
            get => _displayName ?? Name;
            set => _displayName = value;
        }

        /// <summary>
        /// 場所を表す文字列。ファイルシステムはフルパス、書庫の中は「書庫のパス\内部パス」、シェルの仮想フォルダは解析名（::{GUID} など）。
        /// 同じ項目かどうかは、この値を大文字・小文字を区別せずに比べて決める。
        /// </summary>
        public string FullPath { get; }

        public ViewItemKind Kind { get; }

        /// <summary>サイズ・日時・属性。</summary>
        public ItemInfo Info { get; }

        /// <summary>
        /// アイコン・表示名をシェルに 1 件ずつ聞くべき項目か。シェルの列挙から作った項目（PC の下のダウンロード・デスクトップなどの
        /// 既知のフォルダ、クイック アクセスの子）は、属性が分からず、専用のアイコンを持つことが多いので true にする。
        /// </summary>
        public bool PreferShellIcon { get; internal set; }

        /// <summary>中を開ける（ツリーに出る）項目か。</summary>
        public bool IsContainer => Kind == ViewItemKind.ShellRoot || Kind == ViewItemKind.Folder
            || Kind == ViewItemKind.Archive || Kind == ViewItemKind.ArchiveFolder;

        /// <summary>書庫の中の項目か（書庫の中の書庫を含む）。</summary>
        public virtual bool IsInArchive => false;

        /// <summary>ネットワーク越しの場所か。アイコンの問い合わせ・展開の印の確かめを省く目安にする。</summary>
        public virtual bool IsRemote => false;

        /// <summary>拡張子（".jpg" の形、小文字にしない）。入れ物と、拡張子の無い名前は ""。</summary>
        public string Extension => IsContainer && Kind != ViewItemKind.Archive ? "" : Path.GetExtension(Name);

        /// <summary>
        /// 子を読む。背景のスレッドで読み、UI スレッドを止めない。取り消されたら OperationCanceledException。
        /// 並べ替えはしない（使う側が並べる）。読めないとき（権限・存在しない・壊れた書庫）は例外を投げる。
        /// </summary>
        public abstract Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, CancellationToken token);

        /// <summary>
        /// 子を読む。読み終える前に、届いた分を partial に知らせることがある（ネットワークの探索。T20）。
        /// partial には、それまでに届いた子の全部（毎回、先頭から）を渡す。既定では知らせずに、ふつうの GetChildrenAsync を呼ぶ。
        /// </summary>
        public virtual Task<IReadOnlyList<ViewItem>> GetChildrenAsync(ChildFilter filter, IProgress<IReadOnlyList<ViewItem>> partial, CancellationToken token)
        {
            return GetChildrenAsync(filter, token);
        }

        /// <summary>
        /// 同じ項目かを FullPath（大文字・小文字を区別しない）で決める（T16 段階 3）。開くたびに作り直す項目を、
        /// 作り直しの前後・履歴・選択の復元で同じものとして扱うため。== 演算子は参照の比較のまま。
        /// </summary>
        public override bool Equals(object obj)
        {
            return obj is ViewItem other && string.Equals(FullPath, other.FullPath, StringComparison.OrdinalIgnoreCase);
        }

        public override int GetHashCode()
        {
            return StringComparer.OrdinalIgnoreCase.GetHashCode(FullPath);
        }

        public override string ToString()
        {
            return FullPath;
        }
    }
}
