using System;

namespace PontView
{
    /// <summary>画像の破損の種類（B16・F8）。</summary>
    public enum ImageProblem
    {
        None,
        Truncated,     // 途中で切れている（終わりの印まで届かない）
        Undecodable    // デコードできない
    }

    /// <summary>
    /// 画像のバイト列から、途中で切れているかを調べる（B16・F8）。対象は JPEG・PNG・GIF。画面に依存しない。
    /// 終わりの印の後ろの余分なデータは正常とみなす（D2）。中身のデータの化けは調べない（D3）。
    /// </summary>
    public static class ImageIntegrity
    {
        /// <summary>途切れを調べられる形式（JPEG・PNG・GIF）か。</summary>
        public static bool CanCheck(byte[] b)
        {
            return IsJpeg(b) || IsPng(b) || IsGif(b);
        }

        /// <summary>途中で切れていれば Truncated、調べられない形式・正常なら None。</summary>
        public static ImageProblem Check(byte[] b)
        {
            bool complete;
            if (IsJpeg(b))
            {
                complete = JpegComplete(b);
            }
            else if (IsPng(b))
            {
                complete = PngComplete(b);
            }
            else if (IsGif(b))
            {
                complete = GifComplete(b);
            }
            else
            {
                return ImageProblem.None;
            }
            return complete ? ImageProblem.None : ImageProblem.Truncated;
        }

        /// <summary>利用者に見せる理由の文。</summary>
        public static string Describe(ImageProblem problem)
        {
            switch (problem)
            {
                case ImageProblem.Truncated: return "画像が途中で切れています";
                case ImageProblem.Undecodable: return "画像をデコードできません";
                default: return "";
            }
        }

        private static bool IsJpeg(byte[] b) => b != null && b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
        private static bool IsPng(byte[] b) => b != null && b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47
            && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A;
        private static bool IsGif(byte[] b) => b != null && b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8';

        /// <summary>
        /// JPEG のマーカーをたどり、終わりの印（FF D9）まで届くかを見る。区切りは長さで飛ばすので、
        /// EXIF の縮小画像の中の FF D9 には惑わされない。画像データ（SOS のあと）は、次のマーカーまでなめる。
        /// </summary>
        private static bool JpegComplete(byte[] b)
        {
            int pos = 2;
            while (true)
            {
                // 次の FF を探す（区切りの間のごみは、デコーダと同じく読み飛ばす）。FF の連続は詰め物
                while (pos < b.Length && b[pos] != 0xFF)
                {
                    pos++;
                }
                while (pos < b.Length && b[pos] == 0xFF)
                {
                    pos++;
                }
                if (pos >= b.Length)
                {
                    return false;
                }
                byte marker = b[pos++];
                if (marker == 0xD9)
                {
                    return true;   // 終わりの印
                }
                if (marker == 0x00 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    continue;   // 長さを持たないマーカー（00 は画像データの外の FF 00。ごみとして読み飛ばす）
                }
                if (pos + 2 > b.Length)
                {
                    return false;
                }
                int length = (b[pos] << 8) | b[pos + 1];
                pos += length;   // 長さは自分の 2 バイトを含む
                if (length < 2 || pos > b.Length)
                {
                    return false;
                }
                if (marker == 0xDA)
                {
                    pos = SkipEntropyData(b, pos);   // 画像データのあとの、次のマーカーの位置（無ければ末尾）
                }
            }
        }

        /// <summary>画像データ（SOS のあと）を、次のマーカー（FF のあとに 00・D0〜D7・FF 以外）の手前までなめる。</summary>
        private static int SkipEntropyData(byte[] b, int pos)
        {
            for (int i = pos; i + 1 < b.Length; i++)
            {
                if (b[i] != 0xFF)
                {
                    continue;
                }
                byte next = b[i + 1];
                if (next != 0x00 && next != 0xFF && (next < 0xD0 || next > 0xD7))
                {
                    return i;
                }
            }
            return b.Length;
        }

        /// <summary>PNG のチャンクをたどり、最後のチャンク IEND まで届くかを見る。</summary>
        private static bool PngComplete(byte[] b)
        {
            long pos = 8;
            while (pos + 8 <= b.Length)
            {
                long length = ((long)b[pos] << 24) | ((long)b[pos + 1] << 16) | ((long)b[pos + 2] << 8) | b[pos + 3];
                bool iend = b[pos + 4] == 'I' && b[pos + 5] == 'E' && b[pos + 6] == 'N' && b[pos + 7] == 'D';
                long end = pos + 12 + length;   // 長さ・種類・データ・CRC
                if (end > b.Length)
                {
                    return false;
                }
                if (iend)
                {
                    return true;
                }
                pos = end;
            }
            return false;
        }

        /// <summary>
        /// GIF のブロックをたどり、終わりの印（3B）まで届くかを見る。1 枚以上の画像を読み終えたあとに
        /// 分からないバイトがあれば、後ろのごみとみなして正常にする（多くのデコーダと同じ）。
        /// </summary>
        private static bool GifComplete(byte[] b)
        {
            if (b.Length < 13)
            {
                return false;
            }
            long pos = 13 + ColorTableSize(b[10]);   // ヘッダ 6・画面の記述 7・全体の色の表
            bool hasImage = false;
            while (pos < b.Length)
            {
                byte kind = b[pos];
                if (kind == 0x3B)
                {
                    return true;
                }
                if (kind == 0x21)
                {
                    pos = SkipSubBlocks(b, pos + 2);   // 拡張: 印・種類のあとに小ブロックの列
                }
                else if (kind == 0x2C)
                {
                    if (pos + 10 > b.Length)
                    {
                        return false;
                    }
                    pos += 10 + ColorTableSize(b[pos + 9]) + 1;   // 画像の記述・局所の色の表・LZW の最小の符号の長さ
                    pos = SkipSubBlocks(b, pos);
                    if (pos >= 0)
                    {
                        hasImage = true;
                    }
                }
                else
                {
                    return hasImage;
                }
                if (pos < 0)
                {
                    return false;   // 小ブロックの列が途中で切れている
                }
            }
            return false;
        }

        /// <summary>色の表の大きさ（バイト）。flags の最上位ビットが表の有無、下 3 ビットが大きさ。</summary>
        private static int ColorTableSize(byte flags)
        {
            return (flags & 0x80) != 0 ? 3 * (1 << ((flags & 0x07) + 1)) : 0;
        }

        /// <summary>小ブロックの列（長さ・データの繰り返し、長さ 0 で終わり）を飛ばし、次の位置を返す。途中で切れていれば -1。</summary>
        private static long SkipSubBlocks(byte[] b, long pos)
        {
            while (pos < b.Length)
            {
                int size = b[pos];
                pos += 1 + size;
                if (size == 0)
                {
                    return pos;
                }
            }
            return -1;
        }
    }
}
