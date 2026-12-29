using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace LycorisXILauncher
{
    internal enum SessionState { Idle, Starting, Running }

    /// <summary>VanaCore.exeの1回の起動。--pid-fileでゲーム本体のプロセスを知り、終わるまで見守る。</summary>
    internal sealed class GameSession
    {
        private readonly Process _loader;
        private readonly string _pidFile;
        private readonly bool _xiloader;
        private Process? _game;
        private int _graceTicks = 5; // ゲーム終了後、VanaCore.exeの終了コードを待つ回数

        public SessionState State { get; private set; } = SessionState.Starting;
        public string? Error { get; private set; }

        private GameSession(Process loader, string pidFile, bool xiloader)
        {
            _loader = loader;
            _pidFile = pidFile;
            _xiloader = xiloader;
        }

        public static GameSession Start(string id, string arguments, bool admin, bool xiloader)
        {
            var folder = Path.Combine(Path.GetTempPath(), "LycorisXILauncher");
            Directory.CreateDirectory(folder);
            var pidFile = Path.Combine(folder, id + ".pid");
            File.Delete(pidFile);
            // ShellExecute: VanaCore.exeに「管理者として実行」が設定されていてもWindowsの確認が出て起動できる
            var start = new ProcessStartInfo(Store.VanaCoreExe, arguments + " " + Join("--pid-file", pidFile))
            {
                UseShellExecute = true,
                WorkingDirectory = Store.Dir,
            };
            if (admin)
                start.Verb = "runas"; // Windowsの確認（UAC）が出る
            Process? process;
            try
            {
                process = Process.Start(start);
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) // ERROR_CANCELLED
            {
                throw new OperationCanceledException("管理者として実行する確認が、許可されませんでした。");
            }
            return new GameSession(process ?? throw new Win32Exception("VanaCore.exe を起動できませんでした。"), pidFile, xiloader);
        }

        /// <summary>VanaCore.exeの引数。ショートカットもこれを使う。iniはVanaCoreのフォルダからの相対パス。</summary>
        public static string Arguments(string server, string user, string password, string region, string ini) =>
            Join("--server", server, "--user", user, "--password", password, "--lang", region, "--ini", ini);

        private static string Join(params string[] arguments) => string.Join(" ", arguments.Select(Quote));

        /// <summary>1秒ごとに呼ぶ。</summary>
        public void Poll()
        {
            if (State == SessionState.Idle)
                return;
            _game ??= FindGame();
            if (_game != null)
            {
                if (!Exited(_game))
                {
                    State = SessionState.Running;
                    return;
                }
                if (!Exited(_loader) && --_graceTicks > 0)
                    return;
            }
            else if (!Exited(_loader))
            {
                return;
            }
            State = SessionState.Idle;
            if (Exited(_loader))
                Error = Describe(ExitCode(_loader), _xiloader);
            _game?.Dispose();
            _loader.Dispose();
            try { File.Delete(_pidFile); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        private Process? FindGame()
        {
            try
            {
                if (File.Exists(_pidFile) && int.TryParse(File.ReadAllText(_pidFile).Trim(), out var pid))
                    return Process.GetProcessById(pid);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                // まだ書かれていない、またはもう終わっている
            }
            return null;
        }

        private static bool Exited(Process process)
        {
            try
            {
                return process.HasExited;
            }
            catch (Win32Exception) // 管理者権限のプロセスは開けないことがある: 一覧にあるかで見る
            {
                try
                {
                    using var again = Process.GetProcessById(process.Id);
                    return false;
                }
                catch (ArgumentException)
                {
                    return true;
                }
            }
        }

        private static int ExitCode(Process process)
        {
            try { return process.ExitCode; }
            catch (Exception e) when (e is InvalidOperationException || e is Win32Exception) { return 0; }
        }

        // src\shared\vanacore\boot_info.hpp の kExit...
        private static string? Describe(int code, bool xiloader) => code switch
        {
            0 => null,
            // ブートローダーの終了コードはそのまま返ってくる。3～5と7はVanaCore自身のログインだけのもの
            not 6 when xiloader => $"xiloaderでの起動に失敗しました（終了コード {code}）。接続先、ログイン情報、xiloaderのバージョンを確認してください。詳しくは logs\\vanacore.log にあります。",
            3 => "ログインできませんでした。ユーザー名とパスワード、すでにログイン中でないかを確認してください。",
            4 => "サーバに接続できませんでした。接続先とサーバの稼働状況を確認してください。",
            5 => "ログインはできましたが、PlayOnlineまたはFFXIを起動できませんでした。共通設定のクライアントリージョンとフォルダ設定を確認してください。",
            6 => "グラフィックカードの応答が止まったため、ゲームが終了しました。",
            7 => "サーバの鍵が以前の記録と異なるため、接続を中止しました。",
            _ => $"VanaCoreがエラーで終了しました（終了コード {code}）。logs\\vanacore.log を確認してください。",
        };

        /// <summary>CommandLineToArgvWが元の文字列に戻せるように引数を囲む。</summary>
        internal static string Quote(string argument)
        {
            if (argument != "" && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                return argument;
            var text = new StringBuilder("\"");
            var slashes = 0;
            foreach (var c in argument)
            {
                if (c == '\\')
                {
                    slashes++;
                    continue;
                }
                text.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            return text.Append('\\', slashes * 2).Append('"').ToString();
        }
    }
}
