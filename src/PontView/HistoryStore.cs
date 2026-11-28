using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PontView
{
    /// <summary>
    /// 履歴（F9）を config/history.dat に読み書きする。中身は JSON を DPAPI（現在の Windows ユーザー）で暗号化したもので、
    /// ファイルを開いてもパスは読めない。別の PC・別のユーザーでは読めず、そのときは空の履歴で始める（要件 D2・D11）。
    /// 形: 印「PVH1」（4 バイト）＋版（1 バイト）＋暗号化したバイト列。
    /// </summary>
    public static class HistoryStore
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("PVH1");
        private const byte FormatVersion = 1;

        // DPAPI に渡す追加のエントロピー。ほかのアプリが同じユーザーで DPAPI を使っても、取り違えないため
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PontView.History.v1");

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public static string FilePath
        {
            get { return Path.Combine(AppSettings.Instance.SettingFileDirectory, "history.dat"); }
        }

        /// <summary>
        /// 読み込む。ファイルが無いときは空の履歴。読めない（壊れている・別のユーザーの鍵）ときは、元のファイルを .bad に移して
        /// 空の履歴を返し、problem に利用者向けの理由を入れる（呼び出し側が知らせる）。
        /// </summary>
        public static HistoryData Load(out string problem)
        {
            problem = null;
            string path = FilePath;
            if (!File.Exists(path))
            {
                return new HistoryData();
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLog.Warn("HistoryStore", "履歴のファイルを読めません（そのまま残し、空の履歴で始める）", ex);
                problem = "履歴のファイルを読めませんでした。空の履歴で始めます";
                return new HistoryData();
            }

            try
            {
                HistoryData data = Decode(bytes);
                data.Normalize();
                return data;
            }
            catch (Exception ex) when (ex is CryptographicException || ex is JsonException || ex is InvalidDataException)
            {
                // 別の PC・別のユーザーの履歴もここに来る。そのまま置くと次の保存で消えるので、.bad に移して残す
                AppLog.Warn("HistoryStore", "履歴のファイルを戻せません（history.dat.bad に移し、空の履歴で始める）", ex);
                problem = "履歴を読めませんでした（別の PC・別のユーザーで作られたか、壊れています）。空の履歴で始めます";
                MoveToBad(path);
                return new HistoryData();
            }
        }

        /// <summary>
        /// 保存する。一時ファイルに書いてから置き換え、途中で落ちてもファイルを壊さない。
        /// 失敗したときは例外を呼び出し側へ返す（呼び出し側がログに残し、知らせる）。
        /// </summary>
        public static void Save(HistoryData data)
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(data, Options);
            byte[] sealedBytes = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);
            string temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(Magic);
                stream.WriteByte(FormatVersion);
                stream.Write(sealedBytes);
            }
            File.Move(temp, path, true);
        }

        /// <summary>ファイルを消す（「履歴を消す」。要件 D14）。0 での上書きはしない。無ければ何もしない。</summary>
        public static void Delete()
        {
            File.Delete(FilePath);
        }

        /// <summary>印・版を確かめ、暗号を戻して JSON を読む。</summary>
        private static HistoryData Decode(byte[] bytes)
        {
            int head = Magic.Length + 1;
            if (bytes.Length <= head || !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            {
                throw new InvalidDataException("history.dat の印が違います");
            }
            if (bytes[Magic.Length] != FormatVersion)
            {
                throw new InvalidDataException($"history.dat の版 {bytes[Magic.Length]} は読めません");
            }
            byte[] json = ProtectedData.Unprotect(bytes.AsSpan(head).ToArray(), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<HistoryData>(json, Options) ?? new HistoryData();
        }

        private static void MoveToBad(string path)
        {
            try
            {
                File.Move(path, path + ".bad", true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLog.Warn("HistoryStore", "読めない履歴のファイルを history.dat.bad に移せません", ex);
            }
        }
    }
}
