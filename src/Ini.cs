using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace LycorisXILauncher
{
    /// <summary>
    /// iniファイルの読み書き。VanaCoreと同じWindowsのプロファイルAPIを使い、指定したキーだけを書き換える
    /// （コメントや、このアプリが知らないキーは残る）。
    /// </summary>
    internal static class Ini
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetPrivateProfileStringW(string? section, string? key, string? fallback, [Out] char[] buffer, uint size, string file);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetPrivateProfileSectionW(string section, [Out] char[] buffer, uint size, string file);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WritePrivateProfileStringW(string section, string? key, string? value, string file);

        public static string Read(string file, string section, string key)
        {
            var buffer = new char[4096];
            var length = GetPrivateProfileStringW(section, key, "", buffer, (uint)buffer.Length, file);
            return new string(buffer, 0, (int)length).Trim();
        }

        /// <summary>空文字またはnullならキーを取り除く（VanaCoreの既定値に戻る）。</summary>
        public static void Write(string file, string section, string key, string? value)
        {
            var text = string.IsNullOrEmpty(value) ? null : value;
            if (Read(file, section, key) == (text ?? ""))
                return;
            if (!WritePrivateProfileStringW(section, key, text, file))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static void RemoveSection(string file, string section)
        {
            if (!WritePrivateProfileStringW(section, null, null, file))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static IEnumerable<string> Sections(string file)
        {
            var buffer = new char[32767];
            var length = GetPrivateProfileStringW(null, null, null, buffer, (uint)buffer.Length, file);
            return new string(buffer, 0, (int)length).Split('\0').Where(s => s.Length > 0).ToList();
        }

        /// <summary>セクションの「キー=値」の行（コメント行は除く）</summary>
        public static List<KeyValuePair<string, string>> ReadSection(string file, string section)
        {
            var buffer = new char[32767];
            var length = GetPrivateProfileSectionW(section, buffer, (uint)buffer.Length, file);
            return new string(buffer, 0, (int)length).Split('\0')
                .Where(l => l.IndexOf('=') > 0 && l.TrimStart()[0] != ';' && l.TrimStart()[0] != '#')
                .Select(l => new KeyValuePair<string, string>(l.Substring(0, l.IndexOf('=')).Trim(), l.Substring(l.IndexOf('=') + 1).Trim())).ToList();
        }

        /// <summary>
        /// BOMのないiniをUTF-16にする。そのままではWindowsが既定の文字コードで書き、そこにない文字のフォルダ名が「?」になるため。
        /// </summary>
        public static void EnsureUnicode(string file)
        {
            using (var stream = File.OpenRead(file))
                if (stream.ReadByte() == 0xFF && stream.ReadByte() == 0xFE)
                    return;
            var bytes = File.ReadAllBytes(file);
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { text = Encoding.Default.GetString(bytes); }
            var partial = file + ".utf16";
            File.WriteAllText(partial, text, Encoding.Unicode);
            File.Replace(partial, file, null);
        }

        /// <summary>空のiniをUTF-16で作る。BOMがあるとWindowsはUTF-16のまま書き足すので、日本語のパスも壊れない。</summary>
        public static void CreateEmpty(string file) => File.WriteAllText(file, "", Encoding.Unicode);
    }
}
