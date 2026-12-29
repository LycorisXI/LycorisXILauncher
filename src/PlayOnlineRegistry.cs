using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace LycorisXILauncher
{
    /// <summary>レジストリに記録されたPlayOnlineとFFXIのインストール情報（読み取りのみ）。</summary>
    internal static class PlayOnlineRegistry
    {
        public static readonly string[] Regions = { "JP", "US", "EU" };

        private static string Root(string region) => @"SOFTWARE\PlayOnline" + (region == "JP" ? "" : region);

        public static string PolFolder(string region) => Folder(region, "1000");
        public static string FfxiFolder(string region) => Folder(region, "0001");

        /// <summary>レジストリに見つかった最初の地域。なければJP。</summary>
        public static string DetectRegion() => Regions.FirstOrDefault(r => PolFolder(r) != "" && FfxiFolder(r) != "") ?? "JP";

        /// <summary>FFXI Gamepad Configが保存した設定を、iniの[ffxi]のキー名で返す。</summary>
        public static Dictionary<string, string> Gamepad(string region)
        {
            var key = Root(region) + (region == "JP" ? @"\Square" : @"\SquareEnix") + @"\FinalFantasyXI";
            var found = new Dictionary<string, string>();
            foreach (var (name, value) in new[]
                     {
                         ("gamepad.mode", "padmode000"), ("gamepad.buttons", "padsin000"),
                         ("gamepad.buttons_ex", "padexsin000"), ("gamepad.guid", "padguid000"),
                     })
            {
                var text = Read(key, value);
                if (text != "")
                    found[name] = text;
            }
            return found;
        }

        private static string Folder(string region, string value) =>
            Read(Root(region) + @"\InstallFolder", value).TrimEnd('\\', '/');

        // PlayOnlineは32ビットなので、32ビット側のレジストリを見る
        private static string Read(string key, string value)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
                using var opened = root.OpenSubKey(key);
                return (opened?.GetValue(value) as string)?.Trim() ?? "";
            }
            catch (System.Exception e) when (e is System.Security.SecurityException || e is System.IO.IOException || e is System.UnauthorizedAccessException)
            {
                return "";
            }
        }
    }
}
