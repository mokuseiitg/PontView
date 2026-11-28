using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;

namespace PontView
{
    public struct ByteData
    {

        public static string GetFormatSizeString(float size)
        {
            return GetFormatSizeString(size, 1024);
        }

        private static string GetFormatSizeString(float size, int p)
        {
            return GetFormatSizeString(size, p, "#,##0.##");
        }

        private static string GetFormatSizeString(float size, int p, string specifier)
        {
            string[] suffix = { "", "K", "M", "G", "T", "P", "E", "Z", "Y" };
            int index = 0;

            while (size >= p)
            {
                size /= p;
                index++;
            }

            return string.Format("{0}{1}B", size.ToString(specifier), index < suffix.Length ? suffix[index] : "x");
        }

        /// <summary>
        /// 文字列からLong型に変換（単位:Byte）
        /// </summary>
        /// <param name="str"></param>
        /// <returns></returns>
        public static long ToLong(string str)
        {
            long ret;
            long p;
            string[] s1;
            // ","を削除
            str = str.Replace(",", "");
            s1 = System.Text.RegularExpressions.Regex.Split(str, @"(-?\d+\.?\d*)([KMGTPEZY]?)B");
            if (s1.Length >= 3)
            {
                switch (s1[2])
                {
                    case "K":
                        p = 1;
                        break;
                    case "M":
                        p = 2;
                        break;
                    case "G":
                        p = 3;
                        break;
                    case "T":
                        p = 4;
                        break;
                    case "P":
                        p = 5;
                        break;
                    case "E":
                        p = 6;
                        break;
                    case "Z":
                        p = 7;
                        break;
                    case "Y":
                        p = 8;
                        break;
                    default:
                        p = 0;
                        break;
                }

            }
            else
            {
                p = 0;
            }
            ret = 0;
            try
            {
                if (s1.Length >= 2)
                    ret = (long)(Math.Pow(1024, p) * double.Parse(s1[1]));
            }
            catch (Exception ex)
            {
                MessageBox.Show("ByteData.ToLong\n" + ex.Message, "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return ret;
        }
    }
}
