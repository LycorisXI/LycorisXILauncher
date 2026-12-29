using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LycorisXILauncher
{
    /// <summary>利用者にそのまま見せる理由つきの失敗。</summary>
    internal sealed class PackageException : Exception
    {
        public PackageException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>GitHubで公開されているVanaCoreの1つの版。</summary>
    internal sealed class VanaCoreRelease
    {
        public Version Version { get; private set; } = new Version(0, 0);
        public string PageUrl { get; private set; } = "";
        public string ZipUrl { get; private set; } = "";
        public long Size { get; private set; }
        public string Sha256 { get; private set; } = "";

        [DataContract]
        private sealed class ReleaseJson
        {
            [DataMember(Name = "tag_name")] public string? Tag { get; set; }
            [DataMember(Name = "html_url")] public string? Url { get; set; }
            [DataMember(Name = "assets")] public List<AssetJson>? Assets { get; set; }
        }

        [DataContract]
        private sealed class AssetJson
        {
            [DataMember(Name = "name")] public string? Name { get; set; }
            [DataMember(Name = "size")] public long Size { get; set; }
            [DataMember(Name = "digest")] public string? Digest { get; set; }
            [DataMember(Name = "browser_download_url")] public string? Url { get; set; }
        }

        /// <summary>GitHubの「最新リリース」の応答を読む。</summary>
        public static VanaCoreRelease Parse(Stream json)
        {
            ReleaseJson? release;
            try { release = (ReleaseJson?)new DataContractJsonSerializer(typeof(ReleaseJson)).ReadObject(json); }
            catch (SerializationException e) { throw new PackageException("配布元の情報を読み取れませんでした。", e); }
            var site = "https://github.com/" + Branding.VanaCoreRepository + "/releases/";
            var zip = release?.Assets?.FirstOrDefault(a => a?.Name != null && Regex.IsMatch(a.Name, @"^VanaCore-[0-9.]+\.zip$"));
            var digest = Regex.Match(zip?.Digest ?? "", "^sha256:([0-9a-fA-F]{64})$");
            if (!Version.TryParse((release?.Tag ?? "").TrimStart('v'), out var version) || zip == null || !digest.Success || zip.Size <= 0
                || !(zip.Url ?? "").StartsWith(site + "download/", StringComparison.OrdinalIgnoreCase)
                || !(release!.Url ?? "").StartsWith(site, StringComparison.OrdinalIgnoreCase))
                throw new PackageException("配布元に、このランチャーで扱えるVanaCoreが見つかりませんでした。");
            return new VanaCoreRelease { Version = version, PageUrl = release.Url!, ZipUrl = zip.Url!, Size = zip.Size, Sha256 = digest.Groups[1].Value };
        }
    }

    /// <summary>
    /// VanaCoreの取得と入れ替え。公式のGitHub Releasesにある VanaCore-(版).zip を使う。
    /// 作業はすべて同じドライブの作業フォルダで済ませ、確認が終わってから最後にまとめて入れ替える。
    /// </summary>
    internal static class VanaCorePackage
    {
        private const string BootScript = @"scripts\boot.txt"; // 利用者が書き換えるファイル。あれば残す（公式のインストーラと同じ）
        private const long MostUnpacked = 4L << 30;
        private static readonly TimeSpan Stall = TimeSpan.FromSeconds(30);
        private static readonly HttpClient Http = MakeClient();

        private static HttpClient MakeClient()
        {
            var http = new HttpClient { Timeout = Stall };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ffxi-launcher"); // GitHubのAPIはUser-Agentがないと断る
            return http;
        }

        private static string Work(string dir) => Path.Combine(dir, ".vanacore-update");

        /// <summary>入っているVanaCoreの版。なければnull、版が読めなければ0.0。</summary>
        public static Version? Installed(string dir)
        {
            var core = Path.Combine(dir, "VanaCore.Core.dll");
            if (!File.Exists(core) || !File.Exists(Path.Combine(dir, "VanaCore.exe")))
                return null;
            return Version.TryParse(System.Diagnostics.FileVersionInfo.GetVersionInfo(core).FileVersion ?? "", out var version) ? version : new Version(0, 0);
        }

        public static async Task<VanaCoreRelease> Latest(CancellationToken cancel)
        {
            try
            {
                using var response = await Http.GetAsync("https://api.github.com/repos/" + Branding.VanaCoreRepository + "/releases/latest", cancel);
                if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                    throw new PackageException("GitHubへの問い合わせ回数の上限に達しました。1時間ほど待ってからやり直してください。");
                response.EnsureSuccessStatusCode();
                using var json = await response.Content.ReadAsStreamAsync();
                return VanaCoreRelease.Parse(json);
            }
            catch (HttpRequestException e) { throw NoConnection(e); }
            catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) { throw NoConnection(e); } // 時間切れ
        }

        private static PackageException NoConnection(Exception e) =>
            new PackageException("GitHubに接続できませんでした。インターネット接続を確認して、やり直してください。", e);

        /// <summary>ダウンロードして入れ替える。installingは、中止できない入れ替えの直前に呼ばれる。</summary>
        public static async Task Install(VanaCoreRelease release, string dir, IProgress<double> progress, Action installing, CancellationToken cancel)
        {
            var work = Work(dir);
            try
            {
                await Task.Run(() => { Recover(dir); Directory.CreateDirectory(work); File.SetAttributes(work, FileAttributes.Hidden | FileAttributes.Directory); });
                var zip = Path.Combine(work, "package.zip");
                await Download(release, zip, progress, cancel);
                installing();
                await Task.Run(() => Apply(zip, release.Sha256, dir, Branding.VanaCoreSigner));
            }
            catch (UnauthorizedAccessException e)
            {
                throw new PackageException("このフォルダに書き込めません。C:\\FFXI\\ のような、Program Files以外のフォルダにランチャーを置いてください。", e);
            }
            finally
            {
                await Task.Run(() => Clean(dir));
            }
        }

        private static async Task Download(VanaCoreRelease release, string file, IProgress<double> progress, CancellationToken cancel)
        {
            try
            {
                using var response = await Http.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead, cancel);
                response.EnsureSuccessStatusCode();
                using var from = await response.Content.ReadAsStreamAsync();
                using var to = File.Create(file);
                var buffer = new byte[1 << 17];
                long done = 0;
                while (true)
                {
                    // 応答が途切れたまま待ち続けないように、読み取りにも時間の上限を付ける
                    var read = from.ReadAsync(buffer, 0, buffer.Length, cancel);
                    if (await Task.WhenAny(read, Task.Delay(Stall, cancel)) != read)
                    {
                        _ = read.ContinueWith(t => t.Exception, TaskScheduler.Default); // 捨てる読み取りの例外は見ない
                        cancel.ThrowIfCancellationRequested();
                        throw new HttpRequestException("stalled");
                    }
                    var count = await read;
                    if (count == 0)
                        break;
                    if ((done += count) > release.Size)
                        throw Damaged();
                    await to.WriteAsync(buffer, 0, count, cancel);
                    progress.Report((double)done / release.Size);
                }
                if (done != release.Size)
                    throw new HttpRequestException("short");
            }
            catch (Exception e) when (cancel.IsCancellationRequested) { throw new OperationCanceledException("cancelled", e, cancel); }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e.InnerException is WebException || e.InnerException is System.Net.Sockets.SocketException)
            {
                throw new PackageException("ダウンロードが途中で止まりました。インターネット接続を確認して、やり直してください。", e);
            }
        }

        private static PackageException Damaged(Exception? e = null) =>
            new PackageException("ダウンロードしたファイルが配布元のものと一致しないため、インストールを中止しました。時間をおいてやり直してください。", e);

        /// <summary>zipを確かめて展開し、dirのVanaCoreと入れ替える。失敗したら元の状態に戻す。</summary>
        internal static void Apply(string zip, string sha256, string dir, string signer)
        {
            using (var stream = File.OpenRead(zip))
            using (var sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""), sha256, StringComparison.OrdinalIgnoreCase))
                    throw Damaged();
            var fresh = Path.Combine(Work(dir), "new");
            Unpack(zip, fresh);
            foreach (var name in new[] { "VanaCore.exe", "VanaCore.Core.dll" })
            {
                var file = Path.Combine(fresh, name);
                if (!File.Exists(file))
                    throw Damaged();
                if (signer != "" && !Signature.IsBy(file, signer))
                    throw new PackageException($"ダウンロードした {name} の署名を確認できないため、インストールを中止しました。");
            }
            if (InUse(dir))
                throw new PackageException("VanaCoreが使用中です。ゲームをすべて終了してから、やり直してください。");
            Swap(fresh, Path.Combine(Work(dir), "old"), dir);
        }

        private static void Unpack(string zip, string folder)
        {
            const string top = "VanaCore/";
            try
            {
                using var archive = ZipFile.OpenRead(zip);
                if (archive.Entries.Sum(e => e.Length) > MostUnpacked)
                    throw Damaged();
                foreach (var entry in archive.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (!name.StartsWith(top, StringComparison.Ordinal))
                        throw Damaged();
                    if (name.EndsWith("/"))
                        continue;
                    var path = Path.GetFullPath(Path.Combine(folder, name.Substring(top.Length)));
                    if (!path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)) // 「..」などで外に出るもの
                        throw Damaged();
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                }
            }
            catch (Exception e) when (e is InvalidDataException || e is ArgumentException || e is NotSupportedException)
            {
                throw Damaged(e);
            }
        }

        /// <summary>このフォルダのVanaCoreが動いているか。読み込まれているだけのDLLは、書き込みで開こうとすると断られる。</summary>
        public static bool InUse(string dir)
        {
            foreach (var name in new[] { "VanaCore.exe", "VanaCore.Core.dll", "LuaCore.dll" })
            {
                try { using (new FileStream(Path.Combine(dir, name), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
                catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException || e is UnauthorizedAccessException) { }
                catch (IOException) { return true; }
            }
            return false;
        }

        private static void Swap(string fresh, string old, string dir)
        {
            var added = new List<string>();
            try
            {
                foreach (var file in Files(fresh))
                {
                    var name = file.Substring(fresh.Length + 1);
                    var target = Path.Combine(dir, name);
                    var exists = File.Exists(target);
                    if (exists && string.Equals(name, BootScript, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (exists)
                    {
                        var kept = Path.Combine(old, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                        File.Move(target, kept);
                    }
                    else
                    {
                        added.Add(target);
                    }
                    File.Move(file, target);
                }
            }
            catch
            {
                foreach (var file in added)
                    File.Delete(file);
                Restore(old, dir);
                throw;
            }
            // この名前の変更が「入れ替え完了」の印になる: oldが残っていれば、途中で終わったということ
            if (Directory.Exists(old))
                Directory.Move(old, Path.Combine(Path.GetDirectoryName(old)!, "done"));
        }

        private static List<string> Files(string folder) =>
            Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToList() : new List<string>();

        private static void Restore(string old, string dir)
        {
            foreach (var file in Files(old))
            {
                var target = Path.Combine(dir, file.Substring(old.Length + 1));
                if (File.Exists(target))
                    File.Delete(target);
                File.Move(file, target);
            }
        }

        /// <summary>前回、入れ替えの途中で電源が切れるなどしていたら、元の版に戻して片付ける。</summary>
        public static void Recover(string dir)
        {
            Restore(Path.Combine(Work(dir), "old"), dir);
            Clean(dir);
        }

        private static void Clean(string dir)
        {
            var work = Work(dir);
            try
            {
                // 戻しきれなかったファイルがあるうちは消さない（次の起動でもう一度戻す）
                if (Directory.Exists(work) && Files(Path.Combine(work, "old")).Count == 0)
                    Directory.Delete(work, true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // ウイルス対策ソフトなどが開いている: 次の起動で消す
            }
        }
    }

    /// <summary>exeやDLLのコード署名（Authenticode）の確認。</summary>
    internal static class Signature
    {
        /// <summary>改ざんされておらず、Windowsが信頼する署名で、署名者の名前がsignerか。</summary>
        public static bool IsBy(string file, string signer)
        {
            if (!Trusted(file))
                return false;
            try
            {
                using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
                return certificate.GetNameInfo(X509NameType.SimpleName, false) == signer;
            }
            catch (CryptographicException)
            {
                return false;
            }
        }

        private static bool Trusted(string file)
        {
            var info = new FileInfoData { Size = (uint)Marshal.SizeOf<FileInfoData>(), Path = file };
            var memory = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoData>());
            Marshal.StructureToPtr(info, memory, false);
            var data = new TrustData
            {
                Size = (uint)Marshal.SizeOf<TrustData>(), Ui = 2 /* 画面なし */, Choice = 1 /* ファイル */, File = memory, State = 1, /* 確認 */
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            try
            {
                var trusted = WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0;
                data.State = 2; // 後始末
                WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                return trusted;
            }
            finally
            {
                Marshal.DestroyStructure<FileInfoData>(memory);
                Marshal.FreeHGlobal(memory);
            }
        }

        [DllImport("wintrust", CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfoData
        {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)] public string Path;
            public IntPtr Handle, KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr PolicyCallback, SipClient;
            public uint Ui, Revocation, Choice;
            public IntPtr File;
            public uint State;
            public IntPtr StateData, UrlReference;
            public uint Flags, UiContext;
            public IntPtr SignatureSettings;
        }
    }
}
