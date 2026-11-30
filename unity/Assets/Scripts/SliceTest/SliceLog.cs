using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>計測の生データ（CSV）を unity/Logs/SliceTest/ に書く（git に入らない場所）</summary>
    public static class SliceLog
    {
        public static string Folder
        {
            get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "SliceTest")); }
        }

        /// <summary>CSV を書いて、書いたファイルの場所を返す</summary>
        public static string WriteCsv(string fileName, string header, IEnumerable<string> rows)
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, fileName);
            var lines = new List<string> { header };
            lines.AddRange(rows);
            File.WriteAllLines(path, lines);
            return path;
        }

        /// <summary>CSV に行を書き足す（ファイルがなければ見出しから書く）。途中で止まっても、それまでの結果が残るように</summary>
        public static string AppendCsv(string fileName, string header, IEnumerable<string> rows)
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, fileName);
            if (!File.Exists(path)) File.WriteAllLines(path, new[] { header });
            File.AppendAllLines(path, rows);
            return path;
        }

        /// <summary>CSV 用の数字（小数点はいつも「.」）</summary>
        public static string Number(double value, int digits = 3)
        {
            return value.ToString("F" + digits, CultureInfo.InvariantCulture);
        }

        /// <summary>値をカンマでつないで 1 行にする</summary>
        public static string Row(params object[] values)
        {
            var parts = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                parts[i] = System.Convert.ToString(values[i], CultureInfo.InvariantCulture);
            }
            return string.Join(",", parts);
        }
    }
}
