using System;
using System.IO;

namespace PontView
{
    /// <summary>
    /// 利用者の PC にある VLC（64 ビット版）のフォルダを探す（F18）。指定された場所（config/apps.xml）を先に見て、
    /// 無ければ既定のインストール先を見る。32 ビット版しか無いときは、その理由を返す。
    /// </summary>
    public static class VlcLocator
    {
        /// <summary>
        /// VLC のフォルダを返す。見つからないときは null を返し、reason に利用者向けの理由を入れる。
        /// </summary>
        public static string Find(out string reason)
        {
            reason = null;
            bool found32 = false;

            // 指定された場所 → 既定の場所（64 ビット版・32 ビット版）の順に見る
            string chosen = ExternalAppStore.LoadVlcDirectory();
            string[] candidates =
            {
                chosen,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "VideoLAN", "VLC")
            };
            foreach (string dir in candidates)
            {
                if (string.IsNullOrEmpty(dir))
                {
                    continue;
                }
                bool? x64 = IsX64Library(Path.Combine(dir, "libvlc.dll"));
                if (x64 == true)
                {
                    return dir;
                }
                found32 |= x64 == false;
            }
            reason = found32
                ? "VLC は 32 ビット版しか見つかりません。64 ビット版の VLC が要ります"
                : "VLC が見つかりません";
            return null;
        }

        /// <summary>
        /// 探し直す（F35）。指定の場所が使えなければ（無い・32 ビット版）指定を消してから、既定の場所を探す。
        /// 結果の文（見つかった場所、または見つからない理由）を返す。指定を保存できないときは例外を呼び出し側へ返す。
        /// </summary>
        public static string Rescan()
        {
            string chosen = ExternalAppStore.LoadVlcDirectory();
            string note = "";
            if (!string.IsNullOrEmpty(chosen) && IsX64Library(Path.Combine(chosen, "libvlc.dll")) != true)
            {
                ExternalAppStore.SaveVlcDirectory("");
                note = $"指定の場所（{chosen}）は使えないので、指定を消しました。\n";
            }
            return note + Describe();
        }

        /// <summary>今の VLC の状態の文（見つかった場所、または見つからない理由）。</summary>
        public static string Describe()
        {
            string dir = Find(out string reason);
            return dir != null ? $"VLC（64 ビット版）: {dir}" : $"{reason}。64 ビット版の VLC を入れるか、「場所を指定」で選んでください。";
        }

        /// <summary>DLL が x64 か（PE ヘッダーのマシンの種類）。ファイルが無い・読めないときは null。</summary>
        private static bool? IsX64Library(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                using (var reader = new BinaryReader(File.OpenRead(path)))
                {
                    reader.BaseStream.Seek(0x3C, SeekOrigin.Begin);
                    int peOffset = reader.ReadInt32();
                    reader.BaseStream.Seek(peOffset + 4, SeekOrigin.Begin);   // "PE\0\0" の次がマシンの種類
                    return reader.ReadUInt16() == 0x8664;                     // IMAGE_FILE_MACHINE_AMD64
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLog.Warn("VlcLocator", $"VLC の DLL を確かめられません: {path}", ex);
                return null;
            }
        }
    }
}
