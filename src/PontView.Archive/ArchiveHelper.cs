using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PontView.Archive
{
    /// <summary>
    /// 書庫内の1項目（ファイルまたはフォルダ）の目録情報。
    /// </summary>
    public class ArchiveInfo
    {
        /// <summary>書庫内の項目の番号（取り出しに使う）。目録に無い補った（推測した）フォルダは負の値。</summary>
        public int Index { get; set; }
        public DateTime LastWriteTime { get; set; }
        public DateTime CreationTime { get; set; }
        public DateTime LastAccessTime { get; set; }
        public ulong Size { get; set; }
        public bool IsDirectory { get; set; }

        /// <summary>
        /// ファイル・フォルダ名
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 書庫内の絶対パス（区切りは \）
        /// </summary>
        public string Path { get; set; }

        /// <summary>
        /// 親フォルダの書庫内の絶対パス（直下の項目は空文字）
        /// </summary>
        public string ParentFolder { get; set; }

        /// <summary>親フォルダの Index。書庫の直下は -1。</summary>
        public int ParentIndex { get; set; }

        /// <summary>圧縮の方式（7z.dll の値。例 Store・Deflate・LZMA:24）。補ったフォルダは空。処理時間の記録に使う（T7）。</summary>
        public string Method { get; set; } = "";

        /// <summary>暗号化されているか（T7 の記録用）。</summary>
        public bool Encrypted { get; set; }

        public ArchiveInfo(SevenZip.ArchiveFileInfo src)
        {
            Index = src.Index;
            Path = Normalize(src.FileName);
            SplitPath(Path, out string parent, out string name);
            Name = name;
            ParentFolder = parent;
            LastWriteTime = src.LastWriteTime;
            CreationTime = src.CreationTime;
            LastAccessTime = src.LastAccessTime;
            IsDirectory = src.IsDirectory;
            Size = src.Size;
            ParentIndex = -1;
            Method = src.Method ?? "";
            Encrypted = src.Encrypted;
        }

        /// <summary>
        /// 目録にフォルダ項目の無い書庫で、パスから推測して補うフォルダ。
        /// </summary>
        private ArchiveInfo(int index, string path)
        {
            Index = index;
            Path = path;
            SplitPath(path, out string parent, out string name);
            Name = name;
            ParentFolder = parent;
            IsDirectory = true;
            ParentIndex = -1;
        }

        internal static ArchiveInfo CreateInferredFolder(int index, string path)
        {
            return new ArchiveInfo(index, path);
        }

        public static explicit operator ArchiveInfo(SevenZip.ArchiveFileInfo src)
        {
            return new ArchiveInfo(src);
        }

        /// <summary>区切りを \ にそろえ、先頭と末尾の区切りを取り除く。</summary>
        internal static string Normalize(string fileName)
        {
            return (fileName ?? "").Replace('/', '\\').Trim('\\');
        }

        /// <summary>パスを、親フォルダのパスと名前に分ける（Path クラスの検証・特殊扱いを避ける）。</summary>
        internal static void SplitPath(string path, out string parent, out string name)
        {
            int i = path.LastIndexOf('\\');
            if (i < 0)
            {
                parent = "";
                name = path;
            }
            else
            {
                parent = path.Substring(0, i);
                name = path.Substring(i + 1);
            }
        }
    }

    /// <summary>
    /// 書庫の目録（項目の一覧と階層）を読み、書庫内の1ファイルを取り出す。
    /// 目録は辞書で階層を組み立てるので、数千件でも速い。フォルダ項目の無い書庫（zip など）でも、
    /// ファイルのパスから親フォルダを補って階層を作る（B5）。書庫のファイルは、目録の読み込み・取り出しのたびに開いて閉じる。
    /// </summary>
    public class ArchiveHelper : IDisposable
    {
        /// <summary>取り出す1項目の大きさの上限（メモリに展開するため）。</summary>
        public const long MaxEntryBytes = 1L << 30;

        /// <summary>
        /// 7z.dll のパス。既定は exe のフォルダ（作業フォルダに左右されないよう、絶対パスにする。B41）。
        /// </summary>
        public static string LibraryPath = Path.Combine(AppContext.BaseDirectory, "7z.dll");

        public static void InitializeLibrary()
        {
            SevenZip.SevenZipExtractor.SetLibraryPath(LibraryPath);
        }

        /// <summary>
        /// 7z.dll を使う処理（目録の読み込み・取り出し）を、書庫の違いを問わず1つずつにする。
        /// SevenZipSharp はライブラリの読み込み・解放がプロセス全体で共有されるため、複数のスレッドが同時に
        /// 書庫を開閉すると、ネイティブのメモリが壊れてアクセス違反（AccessViolationException）で落ちる。
        /// 高速なページ送りで、取り消した取り出しが背景で動き続ける間に、次の取り出しが始まるときに起きた。
        /// </summary>
        private static readonly object s_sevenZipLock = new object();

        private readonly string m_path;
        private readonly byte[] m_data;   // 書庫内書庫: 親の書庫から取り出した内容（メモリに保持する）

        private List<ArchiveInfo> m_ArchiveInfos = null;
        private List<ArchiveInfo> m_ArchiveInfoFolders = null;
        private List<ArchiveInfo> m_ArchiveInfoFiles = null;
        private Dictionary<int, ArchiveInfo> m_ByIndex = null;

        // 親フォルダのパス（書庫の直下は ""）→ 直下のフォルダ・ファイル
        private Dictionary<string, List<ArchiveInfo>> m_ChildFolders = null;
        private Dictionary<string, List<ArchiveInfo>> m_ChildFiles = null;

        /// <summary>書庫のファイルのパス。</summary>
        public string ArchivePath { get { return m_path; } }

        /// <summary>ソリッド書庫か（その項目まで先頭から展開するので、後ろの項目ほど取り出しが重い）。目録を読んだあとに有効。</summary>
        public bool IsSolid { get; private set; }

        /// <summary>書庫の形式（7z.dll の判定。例 Zip・SevenZip・Rar）。目録を読んだあとに有効（T7 の記録用）。</summary>
        public string Format { get; private set; } = "";

        /// <summary>番号の項目の目録の情報。無ければ null（T7 の記録用）。</summary>
        public ArchiveInfo GetInfo(int index)
        {
            EnsureOpened();
            return m_ByIndex.TryGetValue(index, out ArchiveInfo info) ? info : null;
        }

        /// <summary>
        /// 1つのファイルを取り出すのに、展開が必要な大きさ（バイト）の見積もり。
        /// 非ソリッドは、その項目の大きさ。ソリッドは、その項目より前（書庫内の項目の順）のファイルの大きさの合計と、その項目の大きさ。
        /// 項目が無い・フォルダなら 0。
        /// </summary>
        public long EstimateExtractCost(int index)
        {
            EnsureOpened();
            if (!m_ByIndex.TryGetValue(index, out ArchiveInfo target) || target.IsDirectory)
            {
                return 0;
            }
            if (!IsSolid)
            {
                return (long)target.Size;
            }
            long total = (long)target.Size;
            foreach (ArchiveInfo info in m_ArchiveInfoFiles)
            {
                if (info.Index < index)
                {
                    total += (long)info.Size;
                }
            }
            return total;
        }

        public ArchiveHelper(string path)
        {
            m_path = path;
        }

        /// <summary>
        /// 書庫内書庫を、親の書庫から取り出したバイト列から開く。内容はメモリに保持する。
        /// </summary>
        /// <param name="data">書庫の内容</param>
        /// <param name="displayPath">表示用のパス（書庫のパス＋内部パス）</param>
        public ArchiveHelper(byte[] data, string displayPath)
        {
            m_data = data;
            m_path = displayPath;
        }

        /// <summary>目録の読み込みや取り出しの対象の書庫を開く（ファイルまたはメモリ上の内容）。</summary>
        private SevenZip.SevenZipExtractor OpenExtractor()
        {
            InitializeLibrary();
            return m_data != null
                ? new SevenZip.SevenZipExtractor(new MemoryStream(m_data, false))
                : new SevenZip.SevenZipExtractor(m_path);
        }

        /// <summary>
        /// 目録を読み込み、階層を組み立てる。
        /// </summary>
        public bool OpenFile(string path)
        {
            var entries = new List<ArchiveInfo>();
            bool solid = false;
            string format = "";
            lock (s_sevenZipLock)
            {
                using (var extractor = OpenExtractor())
                {
                    solid = extractor.IsSolid;
                    format = extractor.Format.ToString();
                    foreach (SevenZip.ArchiveFileInfo src in extractor.ArchiveFileData)
                    {
                        var info = new ArchiveInfo(src);
                        if (info.Name.Length > 0)
                        {
                            entries.Add(info);
                        }
                    }
                }
            }
            IsSolid = solid;
            Format = format;
            BuildTree(entries);
            return true;
        }

        /// <summary>
        /// 各項目の親パスをたどり、足りないフォルダを補いながら、フォルダごとの子の一覧を作る。
        /// </summary>
        private void BuildTree(List<ArchiveInfo> entries)
        {
            // 目録にあるフォルダ項目を、パスで引けるようにする
            var folderByPath = new Dictionary<string, ArchiveInfo>(StringComparer.Ordinal);
            foreach (ArchiveInfo e in entries)
            {
                if (e.IsDirectory && !folderByPath.ContainsKey(e.Path))
                {
                    folderByPath.Add(e.Path, e);
                }
            }

            var all = new List<ArchiveInfo>(entries.Count + 16);
            var childFolders = new Dictionary<string, List<ArchiveInfo>>(StringComparer.Ordinal);
            var childFiles = new Dictionary<string, List<ArchiveInfo>>(StringComparer.Ordinal);
            var folders = new List<ArchiveInfo>();
            var files = new List<ArchiveInfo>();
            int inferredIndex = -2;   // -1 は書庫の直下の意味で使う

            // 親フォルダが目録に無ければ、祖先まで補って登録する
            Action<string> ensureFolder = null;
            ensureFolder = (folderPath) =>
            {
                if (folderPath.Length == 0 || folderByPath.ContainsKey(folderPath))
                {
                    return;
                }
                ArchiveInfo inferred = ArchiveInfo.CreateInferredFolder(inferredIndex--, folderPath);
                folderByPath.Add(folderPath, inferred);
                ensureFolder(inferred.ParentFolder);
                all.Add(inferred);
                folders.Add(inferred);
                AddChild(childFolders, inferred.ParentFolder, inferred);
            };

            foreach (ArchiveInfo e in entries)
            {
                ensureFolder(e.ParentFolder);
                all.Add(e);
                if (e.IsDirectory)
                {
                    folders.Add(e);
                    AddChild(childFolders, e.ParentFolder, e);
                }
                else
                {
                    files.Add(e);
                    AddChild(childFiles, e.ParentFolder, e);
                }
            }

            // 親の Index と、Index から引く辞書
            var byIndex = new Dictionary<int, ArchiveInfo>(all.Count);
            foreach (ArchiveInfo e in all)
            {
                if (e.ParentFolder.Length > 0 && folderByPath.TryGetValue(e.ParentFolder, out ArchiveInfo parent))
                {
                    e.ParentIndex = parent.Index;
                }
                byIndex[e.Index] = e;
            }

            m_ArchiveInfos = all;
            m_ArchiveInfoFolders = folders;
            m_ArchiveInfoFiles = files;
            m_ChildFolders = childFolders;
            m_ChildFiles = childFiles;
            m_ByIndex = byIndex;
        }

        private static void AddChild(Dictionary<string, List<ArchiveInfo>> map, string parentPath, ArchiveInfo child)
        {
            if (!map.TryGetValue(parentPath, out List<ArchiveInfo> list))
            {
                list = new List<ArchiveInfo>();
                map.Add(parentPath, list);
            }
            list.Add(child);
        }

        private void EnsureOpened()
        {
            if (m_ArchiveInfos == null)
            {
                OpenFile(m_path);
            }
        }

        public void Close()
        {
            // 書庫のファイルは開きっぱなしにしない（目録の読み込み・取り出しのたびに開いて閉じる）
        }

        public List<string> GetContentsPath()
        {
            EnsureOpened();
            return m_ArchiveInfos.Select((p) => p.Path).ToList();
        }

        /// <summary>
        /// 指定フォルダ直下のフォルダとファイル。null なら書庫内のすべて。存在しないフォルダは空。
        /// </summary>
        public List<ArchiveInfo> GetContents(string curArchiveFolder = null)
        {
            EnsureOpened();
            if (curArchiveFolder == null)
            {
                return m_ArchiveInfos;
            }
            var list = new List<ArchiveInfo>(GetChildren(m_ChildFolders, curArchiveFolder));
            list.AddRange(GetChildren(m_ChildFiles, curArchiveFolder));
            return list;
        }

        /// <summary>
        /// 指定フォルダ直下のフォルダ。null なら書庫内のすべてのフォルダ。
        /// </summary>
        public List<ArchiveInfo> GetFolders(string curArchiveFolder = null)
        {
            EnsureOpened();
            return curArchiveFolder == null ? m_ArchiveInfoFolders : new List<ArchiveInfo>(GetChildren(m_ChildFolders, curArchiveFolder));
        }

        /// <summary>
        /// 指定フォルダ直下のファイル。null なら書庫内のすべてのファイル。
        /// </summary>
        public List<ArchiveInfo> GetNonfolders(string curArchiveFolder = null)
        {
            EnsureOpened();
            return curArchiveFolder == null ? m_ArchiveInfoFiles : new List<ArchiveInfo>(GetChildren(m_ChildFiles, curArchiveFolder));
        }

        private static List<ArchiveInfo> GetChildren(Dictionary<string, List<ArchiveInfo>> map, string folderPath)
        {
            string key = ArchiveInfo.Normalize(folderPath);
            return map.TryGetValue(key, out List<ArchiveInfo> list) ? list : new List<ArchiveInfo>(0);
        }

        /// <summary>
        /// 書庫内の1ファイルを取り出して、バイト列で返す。書庫は開いて、取り出したら閉じる。
        /// ソリッド書庫は、その項目まで先頭から展開するので、後ろの項目ほど時間がかかる。
        /// </summary>
        /// <param name="index">書庫内の項目の番号</param>
        /// <param name="token">待っている間・展開の途中で取り消されたら、null を返す（古いページの取り出しを省く）。
        /// 展開の途中で止まるのは、目的のファイルを書き出している間だけ（ソリッドの前の分の展開は止まらない）</param>
        /// <param name="progress">展開の割合（F65）。7z.dll のスレッドから呼ばれる。ソリッドの前の分の展開の間は届かない</param>
        /// <exception cref="InvalidOperationException">項目が無い・フォルダ・大きすぎるとき</exception>
        public byte[] ReadAllBytes(int index, CancellationToken token = default(CancellationToken), IProgress<ReadProgress> progress = null)
        {
            EnsureOpened();
            if (!m_ByIndex.TryGetValue(index, out ArchiveInfo info) || info.IsDirectory)
            {
                throw new InvalidOperationException("書庫内にファイルが見つかりません。");
            }
            if (info.Size > (ulong)MaxEntryBytes)
            {
                throw new InvalidOperationException("書庫内のファイルが大きすぎて展開できません。");
            }

            lock (s_sevenZipLock)
            {
                if (token.IsCancellationRequested)
                {
                    return null;
                }
                using (var extractor = OpenExtractor())
                using (var stream = new CancellableWriteStream((int)Math.Min(info.Size, (ulong)int.MaxValue), token))
                {
                    if (progress != null)
                    {
                        // 割合が変わったときだけ知らせる（同じ値が何度も届くため）
                        int last = -1;
                        extractor.Extracting += (sender, e) =>
                        {
                            if (e.PercentDone != last)
                            {
                                last = e.PercentDone;
                                progress.Report(new ReadProgress(e.PercentDone, 100));
                            }
                        };
                    }
                    try
                    {
                        extractor.ExtractFile(index, stream);
                    }
                    catch (Exception ex) when (token.IsCancellationRequested)
                    {
                        // 書き込みで止めた取り消し（7z.dll が SevenZipException に包んで返す）。失敗ではないので、
                        // 計測の出力（イシューの ID の頭）にし、異常の記録（F52。[部品名] の頭は警告になる）には入れない
                        System.Diagnostics.Debug.WriteLine($"[F65] 展開を取り消した: {index} {ex.GetType().Name}");
                        return null;
                    }
                    return stream.ToArray();
                }
            }
        }

        /// <summary>
        /// 書庫を 1 回だけ開いて、いくつかのファイルを順に取り出す（先読み。F59 の D3）。書庫は取り出したら閉じる。
        /// 非ソリッドの書庫のためのもの（ソリッドでは、それぞれ先頭から展開し直すので速くならない）。
        /// 取り消されたら、そこまでに取り出せた分を返す（ファイルの途中では止めない）。項目が無い・大きすぎるものは飛ばす。
        /// </summary>
        /// <param name="timings">渡せば、項目ごとの取り出しの時間（ms）を入れる（処理時間の記録。T7）</param>
        /// <param name="received">渡せば、1 件取り出すごとに（番号, 中身）で呼ぶ（タイルのまとめ読み。最初のマスを待たせない。T33）。
        /// 7z.dll の排他の中・背景のスレッドで呼ぶので、短く済ませる</param>
        public Dictionary<int, byte[]> ReadManyBytes(IReadOnlyList<int> indices, CancellationToken token = default(CancellationToken),
            IDictionary<int, double> timings = null, Action<int, byte[]> received = null)
        {
            EnsureOpened();
            var result = new Dictionary<int, byte[]>();
            lock (s_sevenZipLock)
            {
                if (token.IsCancellationRequested)
                {
                    return result;
                }
                using (var extractor = OpenExtractor())
                {
                    foreach (int index in indices)
                    {
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }
                        if (!m_ByIndex.TryGetValue(index, out ArchiveInfo info) || info.IsDirectory || info.Size > (ulong)MaxEntryBytes)
                        {
                            continue;
                        }
                        long started = System.Diagnostics.Stopwatch.GetTimestamp();
                        using (var stream = new MemoryStream((int)Math.Min(info.Size, (ulong)int.MaxValue)))
                        {
                            extractor.ExtractFile(index, stream);
                            result[index] = stream.ToArray();
                        }
                        if (timings != null)
                        {
                            timings[index] = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                        }
                        received?.Invoke(index, result[index]);
                    }
                }
            }
            return result;
        }

        public void Dispose()
        {
            // 保持しているネイティブのリソースは無い（書庫は都度開いて閉じる）
            GC.SuppressFinalize(this);
        }
    }
}
