using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace LycorisXILauncher
{
    /// <summary>VanaCoreのインストールと更新の画面側。確認は自動、入れるのは利用者がボタンを押したときだけ。</summary>
    internal sealed class Updater : Observable
    {
        private readonly Func<bool> _playing;
        private VanaCoreRelease? _release;
        private CancellationTokenSource? _cancel;
        private Version? _installed;
        private bool _checking, _busy, _installing, _failed;
        private double _progress;
        private string? _message, _checkResult;

        public Updater(Func<bool> playing)
        {
            _playing = playing;
            try
            {
                VanaCorePackage.Recover(Store.Dir);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Tell("前回の更新が途中で終わっています。ゲームを終了してから、もう一度更新してください。（" + e.Message + "）", true);
            }
            _installed = VanaCorePackage.Installed(Store.Dir);
        }

        public bool IsInstalled => _installed != null;
        public string InstalledText => _installed == null ? "インストールされていません" : _installed.Major + _installed.Minor == 0 && _installed.Build < 0 ? "バージョン不明" : "v" + _installed;
        public bool HasUpdate => _installed != null && _release != null && _release.Version > _installed;
        public string LatestText => _release == null ? "" : "v" + _release.Version;
        public string SizeText => _release == null ? "約100MB" : $"約{Math.Max(1, _release.Size / 1000000)}MB";
        public string? PageUrl => _release?.PageUrl;
        public string Folder => Store.Dir;
        public string Source => "GitHub（" + Branding.VanaCoreRepository + "）";

        public bool Checking => _checking;
        public bool CanCheck => !_checking && !_busy;
        /// <summary>ダウンロード中または入れ替え中</summary>
        public bool Busy => _busy;
        public bool NotBusy => !_busy;
        /// <summary>入れ替え中（中止も終了もできない）</summary>
        public bool Installing => _installing;
        public bool CanCancel => _busy && !_installing;
        public double Progress => _progress;
        public string ProgressText => _installing ? "インストールしています…" : $"ダウンロードしています… {Math.Floor(_progress * 100)}%";
        public string? Message => _message;
        public bool Failed => _failed;
        /// <summary>左下のお知らせ: 更新がある、作業中、結果</summary>
        public bool ShowCard => IsInstalled && (HasUpdate || _busy || _message != null);
        public bool OfferUpdate => HasUpdate && !_busy;
        public string CheckText => _checking ? "確認しています…" : _checkResult ?? (HasUpdate ? LatestText + " に更新できます。" : _release != null && IsInstalled ? "最新版です。" : "");

        private void Tell(string? message, bool failed)
        {
            _message = message;
            _failed = failed;
            Raise("");
        }

        public void Dismiss() => Tell(null, false);

        public void Refresh()
        {
            if (_busy)
                return;
            var installed = VanaCorePackage.Installed(Store.Dir);
            if (Equals(installed, _installed))
                return;
            _installed = installed;
            Raise("");
        }

        /// <summary>新しい版があるか調べる。できなくても、VanaCoreがあれば遊べるので画面の邪魔はしない。</summary>
        public async Task Check()
        {
            if (!CanCheck)
                return;
            _checking = true;
            _checkResult = null;
            Raise("");
            try
            {
                _release = await VanaCorePackage.Latest(CancellationToken.None);
            }
            catch (PackageException e)
            {
                _checkResult = e.Message;
            }
            _checking = false;
            Raise("");
        }

        public async Task Install()
        {
            if (_busy)
                return;
            if (_playing() || VanaCorePackage.InUse(Store.Dir))
            {
                Tell("ゲームをすべて終了してから、更新してください。", true);
                return;
            }
            var had = _installed != null;
            _cancel = new CancellationTokenSource();
            _busy = true;
            _progress = 0;
            Tell(null, false);
            try
            {
                // 画面を開いたままの間に次の版が出ていることがあるので、直前に確かめる
                _release = await VanaCorePackage.Latest(_cancel.Token);
                var release = _release;
                await VanaCorePackage.Install(release, Store.Dir, new Progress<double>(Report), () => { _installing = true; Raise(""); }, _cancel.Token);
                Tell(had ? $"VanaCoreを v{release.Version} に更新しました。" : null, false);
            }
            catch (OperationCanceledException)
            {
                Tell(null, false);
            }
            catch (PackageException e)
            {
                Tell(e.Message, true);
            }
            catch (IOException e)
            {
                Tell((had ? "更新できませんでした。元のVanaCoreはそのまま使えます。（" : "インストールできませんでした。（") + e.Message + "）", true);
            }
            finally
            {
                _busy = _installing = false;
                _cancel.Dispose();
                _cancel = null;
                _installed = VanaCorePackage.Installed(Store.Dir);
                Raise("");
            }
        }

        private void Report(double progress)
        {
            _progress = progress;
            Raise(nameof(Progress));
            Raise(nameof(ProgressText));
        }

        public void Cancel()
        {
            if (CanCancel)
                _cancel?.Cancel();
        }
    }
}
