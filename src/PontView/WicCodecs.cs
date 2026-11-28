using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace PontView
{
    /// <summary>
    /// OS に入っている WIC のデコーダの一覧と、デコーダが名乗る拡張子の表（B25）。起動時に 1 度だけ列挙する（約 20 ms）。
    /// 設定ファイルには書かないので、OS に拡張機能を入れる・外すと、起動し直しで追従する。
    /// カメラの RAW のデコーダの拡張子も自動の対象に入れ、RAW の経路（WicRawDecoder）で読む（F67 の D4）。
    /// </summary>
    internal static class WicCodecs
    {
        /// <summary>1 つのデコーダ。拡張子は小文字の ".avif" の形。</summary>
        public sealed class Codec
        {
            public string Name;
            public string Author;
            public string[] Extensions;
            public bool IsRaw;
            public Guid Clsid;
        }

        /// <summary>
        /// 今の経路（SkiaSharp・GDI+）で読む拡張子。WIC のデコーダが名乗っても、これらは WIC に回さない（表示の色・速さを変えない。D5）。
        /// 中身が JPEG・BMP の別名（.jfif・.exif・.dib・.rle）も、EXIF の向きを今の経路で見るため、ここに入れる。
        /// </summary>
        private static readonly HashSet<string> NativeExtensions = new HashSet<string>(StringComparer.Ordinal)
        {
            ".bmp", ".gif", ".jpe", ".jpeg", ".jpg", ".png", ".tif", ".tiff", ".webp", ".ico", ".jfif", ".exif", ".dib", ".rle"
        };

        private static List<Codec> _codecs = new List<Codec>();
        private static Dictionary<string, Codec> _byExtension = new Dictionary<string, Codec>(StringComparer.Ordinal);
        private static HashSet<string> _rawExtensions = new HashSet<string>(StringComparer.Ordinal);
        private static Codec _rawImageDecoder;   // Raw Image Extension のデコーダ。無ければ null（F67 の D3）

        /// <summary>見つかったデコーダ（設定画面の「WIC で読める形式...」で見せる）。</summary>
        public static IReadOnlyList<Codec> Codecs => _codecs;

        /// <summary>
        /// デコーダを列挙して表を作る。起動時に 1 度だけ呼ぶ。COM は背景のスレッド（MTA）で使い、終わるまで待つ（約 20 ms）。
        /// 列挙できなくても起動は続ける（WIC の形式が自動の対象にならないだけ）。
        /// </summary>
        public static void Load()
        {
            var watch = Stopwatch.StartNew();
            try
            {
                List<Codec> codecs = Task.Run(Enumerate).GetAwaiter().GetResult();
                var rawExtensions = new HashSet<string>(codecs.Where(c => c.IsRaw).SelectMany(c => c.Extensions), StringComparer.Ordinal);
                Codec rawImageDecoder = codecs.FirstOrDefault(c => c.Clsid == WicNative.CLSID_RawImageDecoder);
                var byExtension = new Dictionary<string, Codec>(StringComparer.Ordinal);
                // Raw Image Decoder が名乗る拡張子は、それで読むので先に登録する（名前の表示もそろえる）。ほかは、先に見つかったデコーダ
                foreach (Codec codec in codecs.OrderBy(c => c == rawImageDecoder ? 0 : 1))
                {
                    foreach (string ext in codec.Extensions)
                    {
                        byExtension.TryAdd(ext, codec);
                    }
                }
                _codecs = codecs;
                _rawExtensions = rawExtensions;
                _rawImageDecoder = rawImageDecoder;
                _byExtension = byExtension;
                Debug.WriteLine($"[B25] WIC のデコーダ {codecs.Count} 個・拡張子 {byExtension.Count} 個（RAW {rawExtensions.Count} 個。Raw Image Decoder: {(rawImageDecoder != null ? "あり" : "なし")}）・{watch.ElapsedMilliseconds} ms");
            }
            catch (Exception ex)
            {
                AppLog.Warn("WicCodecs", "WIC のデコーダを列挙できません。OS のコーデックで読む形式は、一覧の対象になりません", ex);
            }
        }

        /// <summary>WIC のデコーダを列挙し、名前・作者・拡張子を読む。RAW のデコーダは名前で見分ける。</summary>
        private static List<Codec> Enumerate()
        {
            var codecs = new List<Codec>();
            IEnumUnknown items = WicNative.Factory.CreateComponentEnumerator(WicNative.WICDecoder, WicNative.WICComponentEnumerateDefault);
            try
            {
                while (items.Next(1, out object item, out uint fetched) == 0 && fetched == 1)
                {
                    try
                    {
                        var info = (IWICBitmapCodecInfo)item;
                        string name = WicNative.ReadString(info.GetFriendlyName);
                        codecs.Add(new Codec
                        {
                            Name = name,
                            Author = WicNative.ReadString(info.GetAuthor),
                            Extensions = WicNative.ReadString(info.GetFileExtensions)
                                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                                .Select(e => "." + e.Trim().TrimStart('.').ToLowerInvariant()).Distinct().ToArray(),
                            IsRaw = name.IndexOf("Raw", StringComparison.OrdinalIgnoreCase) >= 0,
                            Clsid = info.GetCLSID()
                        });
                    }
                    finally
                    {
                        WicNative.Release(item);
                    }
                }
            }
            finally
            {
                WicNative.Release(items);
            }
            return codecs;
        }

        /// <summary>WIC のデコーダが名乗る拡張子か（RAW を含む。F67）。一覧の対象に足すかは、呼ぶ側が設定で決める。ext は小文字の ".avif" の形。</summary>
        public static bool IsAutoExtension(string ext)
        {
            return ext != null && _byExtension.ContainsKey(ext);
        }

        /// <summary>WIC で読む拡張子か（WIC が名乗り、今の経路で読まない拡張子）。</summary>
        public static bool IsWicOnly(string ext)
        {
            return IsAutoExtension(ext) && !NativeExtensions.Contains(ext);
        }

        /// <summary>RAW のデコーダが名乗る拡張子か（RAW の経路で読む。F67）。</summary>
        public static bool IsRawExtension(string ext)
        {
            return ext != null && _rawExtensions.Contains(ext);
        }

        /// <summary>この拡張子を、Raw Image Decoder（Raw Image Extension）で読めるか。読めるなら名指しで作る（F67 の D3）。</summary>
        public static bool RawImageDecoderReads(string ext)
        {
            Codec codec = _rawImageDecoder;
            return codec != null && ext != null && Array.IndexOf(codec.Extensions, ext) >= 0;
        }

        /// <summary>その拡張子を読むデコーダの名前。無ければ null。</summary>
        public static string DecoderName(string ext)
        {
            return ext != null && _byExtension.TryGetValue(ext, out Codec codec) ? codec.Name : null;
        }
    }
}
