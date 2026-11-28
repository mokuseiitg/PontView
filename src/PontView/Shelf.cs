using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PontView
{
    /// <summary>
    /// 本棚の登録項目 1 件（フォルダまたは書庫。F32）。登録を外しても、フォルダ・書庫そのものは消えない。
    /// </summary>
    public class ShelfEntry
    {
        /// <summary>フォルダ・書庫ファイルのフルパス。</summary>
        [JsonPropertyName("path")]
        public string Path { get; set; } = "";

        /// <summary>表示名。null・空のときは、パスの末尾の名前を表示する。</summary>
        [JsonPropertyName("name")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Name { get; set; }

        /// <summary>登録した日時（F41）。移動・並べ替え・表示名の変更では変えない。登録日時の無い古い項目・読めない値は null。</summary>
        [JsonPropertyName("added")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        [JsonConverter(typeof(ShelfDateConverter))]
        public DateTimeOffset? Added { get; set; }

        /// <summary>今の日時（秒まで）。登録日時に使う。</summary>
        public static DateTimeOffset Now()
        {
            DateTimeOffset now = DateTimeOffset.Now;
            return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        }

        /// <summary>ツリーに出す名前。</summary>
        [JsonIgnore]
        public string DisplayName
        {
            get { return string.IsNullOrEmpty(Name) ? DefaultName(Path) : Name; }
        }

        /// <summary>パスの末尾の名前（"D:\a\b.zip" → "b.zip"）。</summary>
        public static string DefaultName(string path)
        {
            string name = System.IO.Path.GetFileName((path ?? "").TrimEnd('\\'));
            return name.Length == 0 ? path : name;
        }
    }

    /// <summary>名前つきの本棚 1 つ。登録項目を、登録した順（並べ替えた順）に持つ。</summary>
    public class Shelf
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("entries")]
        public List<ShelfEntry> Entries { get; set; } = new List<ShelfEntry>();

        /// <summary>同じパスの登録項目（大文字・小文字を区別しない）。無ければ null。</summary>
        public ShelfEntry FindEntry(string path)
        {
            return Entries.Find(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>本棚の保存形式（config/shelf.json）。</summary>
    public class ShelfDocument
    {
        [JsonPropertyName("shelves")]
        public List<Shelf> Shelves { get; set; } = new List<Shelf>();

        /// <summary>最後にテキストの書き出し・取り込みに使ったフォルダ（F39）。パスなので settings.xml ではなくここに置く。</summary>
        [JsonPropertyName("textFolder")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string TextFolder { get; set; }

        /// <summary>同じ名前の本棚（大文字・小文字を区別しない）。無ければ null。</summary>
        public Shelf FindShelf(string name)
        {
            return Shelves.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 登録日時（F41）の JSON の読み書き。ローカル時刻の ISO 8601・秒まで・時差つき（"2026-10-29T14:05:31+09:00"）。
    /// 手で書き換えて読めない値は、ファイル全体を壊れた扱いにせず、null（空欄）として読む。
    /// </summary>
    public sealed class ShelfDateConverter : JsonConverter<DateTimeOffset?>
    {
        private const string Format = "yyyy-MM-dd'T'HH:mm:sszzz";

        public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                reader.Skip();   // 数値・オブジェクトなどは読み飛ばす
                return null;
            }
            return DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset value)
                ? value
                : null;
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
        {
            if (value.HasValue)
            {
                writer.WriteStringValue(value.Value.ToString(Format, CultureInfo.InvariantCulture));
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }

    /// <summary>
    /// 本棚を、本体の設定（settings.xml）とは別のファイル（config/shelf.json、平文）に読み書きする（F32）。
    /// 日本語などは \uXXXX に変えずにそのまま書き、人が読んで直せるようにする。
    /// </summary>
    public static class ShelfStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping   // ファイルに保存するだけなので、HTML 向けのエスケープは要らない
        };

        // エスケープされたサロゲートペア（\uD83D\uDE00 など）。直前の \ が偶数個（エスケープされた \ ではない）ときだけ
        private static readonly Regex EscapedSurrogatePair = new Regex(
            @"(?<=(?:^|[^\\])(?:\\\\)*)\\u(D[89AB][0-9A-F]{2})\\u(D[C-F][0-9A-F]{2})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string FilePath
        {
            get { return Path.Combine(AppSettings.Instance.SettingFileDirectory, "shelf.json"); }
        }

        /// <summary>
        /// 読み込む。ファイルが無いときは空の本棚。壊れているときは、元のファイルを .bad に残して空の本棚を返し、
        /// error に理由を入れる（呼び出し側が利用者に知らせる）。
        /// </summary>
        public static ShelfDocument Load(out string error)
        {
            error = null;
            string path = FilePath;
            if (!File.Exists(path))
            {
                return new ShelfDocument();
            }
            try
            {
                var document = JsonSerializer.Deserialize<ShelfDocument>(File.ReadAllText(path, Encoding.UTF8), Options) ?? new ShelfDocument();
                Normalize(document);
                return document;
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                AppLog.Error("Shelf", "shelf.json を読めません", ex);
                error = ex.Message;
                try { File.Copy(path, path + ".bad", true); } catch (IOException) { }
                return new ShelfDocument();
            }
        }

        /// <summary>
        /// 保存する。一時ファイルに書いてから置き換え、途中で落ちてもファイルを壊さない。
        /// 失敗したときは例外を呼び出し側へ返す（呼び出し側が利用者に知らせる）。
        /// </summary>
        public static void Save(ShelfDocument document)
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string json = JsonSerializer.Serialize(document, Options);
            json = EscapedSurrogatePair.Replace(json, m =>
                new string(new[] { (char)Convert.ToInt32(m.Groups[1].Value, 16), (char)Convert.ToInt32(m.Groups[2].Value, 16) }));
            string temp = path + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, true);
        }

        /// <summary>手で書き換えたファイルの欠け（null・空のパス）を補う。</summary>
        private static void Normalize(ShelfDocument document)
        {
            document.Shelves ??= new List<Shelf>();
            document.Shelves.RemoveAll(s => s == null);
            foreach (Shelf shelf in document.Shelves)
            {
                shelf.Name ??= "";
                shelf.Entries ??= new List<ShelfEntry>();
                shelf.Entries.RemoveAll(e => e == null || string.IsNullOrWhiteSpace(e.Path));
            }
        }
    }
}
