using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LycorisXILauncher
{
    [DataContract]
    internal sealed class LauncherConfig
    {
        /// <summary>インストールされているクライアントのリージョン: JP / US / EU（VanaCore.exeの--lang）</summary>
        [DataMember(Name = "region")] public string? Region { get; set; }
        /// <summary>nullはレジストリの値に従う</summary>
        [DataMember(Name = "pol_folder")] public string? PolFolder { get; set; }
        [DataMember(Name = "ffxi_folder")] public string? FfxiFolder { get; set; }
        /// <summary>VanaCore.exeを管理者として実行するか: always / never / null（FFXIがProgram Filesの下にあるときだけ）</summary>
        [DataMember(Name = "run_as_admin", EmitDefaultValue = false)] public string? RunAsAdmin { get; set; }
        [DataMember(Name = "last_account")] public string? LastAccount { get; set; }
        [DataMember(Name = "accounts")] public List<AccountData>? Accounts { get; set; }
    }

    [DataContract]
    internal sealed class AccountData
    {
        /// <summary>12桁の16進数</summary>
        [DataMember(Name = "id")] public string Id { get; set; } = "";
        /// <summary>iniフォルダの中のファイル名（Store.EnsureIniが決める）</summary>
        [DataMember(Name = "ini", EmitDefaultValue = false)] public string? Ini { get; set; }
        /// <summary>表示言語が「既定」のときに、ランチャーがiniに書いた値。iniの値がこれと違えば、利用者が選んだもの</summary>
        [DataMember(Name = "auto_language", EmitDefaultValue = false)] public string? AutoLanguage { get; set; }
        [DataMember(Name = "name")] public string? Name { get; set; }
        [DataMember(Name = "server")] public string? Server { get; set; }
        [DataMember(Name = "user")] public string? User { get; set; }
        /// <summary>xiloader.exeのパス。空ならVanaCore内蔵のブートローダー（[client] bootloader）</summary>
        [DataMember(Name = "bootloader", EmitDefaultValue = false)] public string? Bootloader { get; set; }
        /// <summary>DPAPIで暗号化したパスワード（このPCのこのWindowsユーザーだけが復号できる）</summary>
        [DataMember(Name = "password")] public string? SealedPassword { get; set; }
    }

    /// <summary>exeと同じフォルダに置くファイル: lycorisxilauncher.json と、iniフォルダ（アカウントごとのini）。</summary>
    internal static class Store
    {
        public static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static readonly string VanaCoreExe = Path.Combine(Dir, "VanaCore.exe");
        private static readonly string IniDir = Path.Combine(Dir, "ini");
        private static readonly string ConfigFile = Path.Combine(Dir, "lycorisxilauncher.json");

        /// <summary>このフォルダに、ランチャーやVanaCoreと関係のないファイルがあるか。</summary>
        public static bool HasOtherFiles()
        {
            var own = Path.GetFileName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            return Directory.EnumerateFileSystemEntries(Dir).Select(Path.GetFileName).Any(name =>
                !string.Equals(name, own, StringComparison.OrdinalIgnoreCase) && name != "pivot" && name != "ini" && name != "logs" && name != ".vanacore-update" && name != "desktop.ini"
                && !name.StartsWith("lycorisxilauncher.json", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("vanacore", StringComparison.OrdinalIgnoreCase)
                && name.IndexOf("xiloader", StringComparison.OrdinalIgnoreCase) < 0);
        }

        public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 12);

        private static bool ValidId(string? id) => id != null && id.Length == 12 && id.All(Uri.IsHexDigit);

        /// <summary>設定を読む。壊れていれば退避して新しく始め、warningに理由を入れる。</summary>
        public static LauncherConfig Load(out string? warning)
        {
            warning = null;
            LauncherConfig config = new LauncherConfig();
            if (File.Exists(ConfigFile))
            {
                try
                {
                    using var stream = File.OpenRead(ConfigFile);
                    config = (LauncherConfig)new DataContractJsonSerializer(typeof(LauncherConfig)).ReadObject(stream)
                             ?? throw new SerializationException();
                }
                catch (SerializationException)
                {
                    var kept = ConfigFile + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
                    File.Copy(ConfigFile, kept, true);
                    warning = "lycorisxilauncher.json を読み取れなかったため、新しい設定で開始しました。元のファイルは " + Path.GetFileName(kept) + " に残してあります。";
                }
            }
            if (!PlayOnlineRegistry.Regions.Contains(config.Region))
                config.Region = PlayOnlineRegistry.DetectRegion();
            // idとiniはファイル名になるので、手で編集されたおかしな値は使わない
            config.Accounts = (config.Accounts ?? new List<AccountData>()).Where(a => a != null && ValidId(a.Id)).ToList();
            foreach (var account in config.Accounts)
                if (account.Ini != null && (account.Ini != SafeName(account.Ini) || !account.Ini.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)))
                    account.Ini = null;
            return config;
        }

        public static void Save(LauncherConfig config)
        {
            var partial = ConfigFile + ".tmp";
            using (var stream = File.Create(partial))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, new UTF8Encoding(false), false, true, "  "))
                new DataContractJsonSerializer(typeof(LauncherConfig)).WriteObject(writer, config);
            if (File.Exists(ConfigFile))
                File.Replace(partial, ConfigFile, null);
            else
                File.Move(partial, ConfigFile);
        }

        // 相対パスはVanaCoreと同じく、VanaCore.exeのフォルダから見る。使えない文字を含むパスは「ない」とする
        public static string FullPath(string path)
        {
            try { return Path.GetFullPath(Path.Combine(Dir, path)); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException) { return path; }
        }

        /// <summary>
        /// WindowsのProgram Filesの下か。一般ユーザーは書き込めないので、FFXIはUSERフォルダ（コンフィグ、マクロなど）を保存できない。
        /// </summary>
        public static bool InProgramFiles(string path) => path != "" &&
            new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(Environment.GetFolderPath)
                .Any(root => root != "" && (FullPath(path) + "\\").StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase));

        public static bool FolderExists(string path) => Directory.Exists(FullPath(path));
        public static bool FileExists(string path) => File.Exists(FullPath(path));

        /// <summary>ファイル名に使えない文字を「_」にする。</summary>
        public static string SafeName(string text)
        {
            var bad = Path.GetInvalidFileNameChars();
            return new string(text.Select(c => bad.Contains(c) ? '_' : c).ToArray());
        }

        // ユーザー名が未入力の間は、idを代わりに使う
        private static string IniStem(AccountData data) => Branding.IniPrefix + SafeName(string.IsNullOrEmpty(data.User) ? data.Id : data.User!);

        // 別のサーバに同じユーザー名のアカウントがあるときは「-2」「-3」…を付ける
        private static string Numbered(string stem, int number) => stem + (number == 1 ? "" : "-" + number) + ".ini";

        /// <summary>いまのファイル名が、いまのユーザー名に合っているか。</summary>
        public static bool IniNameIsCurrent(AccountData data)
        {
            var stem = IniStem(data);
            return data.Ini != null && data.Ini.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(data.Ini.Substring(stem.Length), @"^(-\d+)?\.ini$", RegexOptions.IgnoreCase);
        }

        /// <summary>アカウントのiniのフルパス。まだ決まっていなければnull。</summary>
        public static string? IniPath(AccountData data) => data.Ini == null ? null : Path.Combine(IniDir, data.Ini);

        /// <summary>VanaCore.exeの--iniに渡す、VanaCoreのフォルダからの相対パス。</summary>
        public static string IniArgument(string path) => path.Substring(Dir.Length + 1);

        /// <summary>
        /// アカウントのiniのフルパスを返す。ユーザー名が変わっていればファイル名を合わせ（ゲームが使っている間はそのまま）、なければ作る。
        /// 新しく作るときは、共有のvanacore.iniがあればその複製から始める（描画やアドオンの設定を引き継ぐ）。
        /// ただし別のサーバやほかのランチャーのもの（接続先、ログイン情報、ブートローダー）は持ち込まない。
        /// </summary>
        public static string EnsureIni(AccountData data, IEnumerable<AccountData> all, Func<bool> playing)
        {
            var current = IniPath(data);
            var exists = current != null && File.Exists(current);
            if (!exists || (!IniNameIsCurrent(data) && !playing()))
            {
                Directory.CreateDirectory(IniDir);
                var taken = all.Where(a => a != data).Select(a => a.Ini).ToList();
                var stem = IniStem(data);
                var number = 1;
                // 持ち主のいないファイルは、上書きしない。自分のファイルがまだなければ、それを引き継ぐ
                while (taken.Contains(Numbered(stem, number), StringComparer.OrdinalIgnoreCase)
                       || (exists && File.Exists(Path.Combine(IniDir, Numbered(stem, number)))))
                    number++;
                var name = Numbered(stem, number);
                var next = Path.Combine(IniDir, name);
                if (exists)
                    File.Move(current!, next);
                data.Ini = name;
                current = next;
            }
            if (File.Exists(current))
                Ini.EnsureUnicode(current!);
            else
                CreateIni(current!);
            return current!;
        }

        private static void CreateIni(string path)
        {
            var shared = Path.Combine(Dir, "vanacore.ini");
            if (!File.Exists(shared))
            {
                Ini.CreateEmpty(path);
                return;
            }
            var partial = path + ".tmp";
            File.Copy(shared, partial, true);
            File.SetAttributes(partial, FileAttributes.Normal);
            Ini.EnsureUnicode(partial);
            foreach (var section in Ini.Sections(partial))
                if (Is(section, "server") || Is(section, "app") || section.StartsWith("app.", StringComparison.OrdinalIgnoreCase))
                    Ini.RemoveSection(partial, section);
            Ini.Write(partial, "client", "bootloader", null);
            Ini.Write(partial, "client", "retail", null);
            File.Move(partial, path);

            static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        public static string Seal(string password) => password == "" ? "" : Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));

        /// <summary>復号できなければnull（別のPCや別のWindowsユーザーで保存したもの）。</summary>
        public static string? Unseal(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return "";
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception e) when (e is CryptographicException || e is FormatException)
            {
                return null;
            }
        }
    }
}
