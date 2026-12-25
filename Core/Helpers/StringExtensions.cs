using System;
using System.Text;
using System.Text.RegularExpressions;

namespace MT3CardTools.Src.Helpers
{
    static class StringExtensions
    {
        private static readonly string GAME_CHARS =
            "アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨ゛゜ラリルレロワヲン　ッァィゥェォャュョーあいうえおかきくけこさしすせそたちつてとなにぬねのはひふへほまみむめもやゆよ゛" +
            "゜らりるれろわをん　っぁぃぅぇぉゃゅょーＡＢＣＤＥＦＧＨＩＪＫＬＭＮＯＰＱＲＳＴＵＶＷＸＹＺ１２３４５６７８９０＜＞＋－＊÷＝；：／＼＿｜・＠！？＆★（）＾◇ａｂｃｄｅｆｇｈｉｊｋｌｍｎｏｐｑｒｓ" +
            "ｔｕｖｗｘｙｚガギグゲゴザジズゼゾダヂヅデドバビブベボパピプペポがぎぐげござじずぜぞだぢづでどばびぶべぼぱぴぷぺぽヴ　 ";

        private static string ToWideChar(string str)
        {
            if (string.IsNullOrEmpty(str)) return "";
            var sb = new StringBuilder(str.Length);
            foreach (var ch in str)
            {
                if (ch == ' ') sb.Append('　');
                else if (ch >= '!' && ch <= '~') sb.Append((char)(ch - '!' + '！'));
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        public static string ToFullWidth(this string str) => Regex.Replace(ToWideChar(str), $"[^{Regex.Escape(GAME_CHARS)}]", "");
        public static string MakeGameFriendly(this string str) => (str ?? "").Replace(".", "・");
    }
}
