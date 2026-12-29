using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace LycorisXILauncher
{
    public partial class MainWindow : Window
    {
        private readonly MainVm _vm = new MainVm();
        private bool _common;          // 共通設定を開いている
        private bool _showingPassword; // 欄に表示しているだけで、利用者の入力ではない
        private Action? _confirmed;
        private IInputElement? _focusBefore;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = _vm;
            StateChanged += (_, _) =>
            {
                // 最大化すると枠の分だけ画面の外に出るので、その分を内側に寄せる
                var border = SystemParameters.WindowResizeBorderThickness;
                Root.Margin = WindowState == WindowState.Maximized
                    ? new Thickness(border.Left + 4, border.Top + 4, border.Right + 4, border.Bottom + 4) : new Thickness(0);
                MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            };
            Activated += (_, _) =>
            {
                _vm.Updater.Refresh();
                _vm.Refresh();
                Account?.RefreshBootloader();
                if (PivotPage.IsVisible)
                    Account?.Pivot.Rescan(); // エクスプローラーでフォルダを増減して戻ってきたとき
            };
            var installed = _vm.Updater.IsInstalled;
            _vm.Updater.PropertyChanged += (_, _) =>
            {
                if (_vm.Updater.IsInstalled == installed)
                    return;
                installed = _vm.Updater.IsInstalled;
                ShowPage();
            };
            Loaded += async (_, _) => await _vm.Updater.Check();
            ShowPage();
        }

        private AccountVm? Account => _vm.Selected;

        // --- ページ ---

        private void ShowPage()
        {
            CommonPage.Visibility = Shown(_common);
            var installed = _vm.Updater.IsInstalled;
            InstallPage.Visibility = Shown(!_common && !installed);
            AccountPage.Visibility = Shown(!_common && installed && Account != null);
            EmptyPage.Visibility = Shown(!_common && installed && Account == null);
            CommonButton.Background = (System.Windows.Media.Brush)FindResource(_common ? "Hover" : "Side");
            var core = CoreTab.IsChecked == true;
            var settings = core || GameTab.IsChecked == true;
            var pivot = PivotTab.IsChecked == true;
            LoginPage.Visibility = Shown(!settings && !pivot);
            SettingsPage.Visibility = Shown(settings);
            PivotPage.Visibility = Shown(pivot);
            if (_common)
                _vm.Refresh();
            else if (Account != null && settings)
                Account.LoadSettings(core);
            else if (Account != null && pivot)
                Account.Pivot.Load();
            _showingPassword = true;
            PasswordInput.Password = Account == null ? "" : Store.Unseal(Account.Data.SealedPassword) ?? "";
            _showingPassword = false;

            static Visibility Shown(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        }

        // もう一度押すと、元のページに戻る
        private void ShowCommon(object sender, RoutedEventArgs e) { _common = !_common; ShowPage(); }

        private void TabPicked(object sender, RoutedEventArgs e) 
        {
            if (!IsInitialized)
                return;
            SettingsPage.ScrollToTop();
            ShowPage();
        }

        private void AccountPicked(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized)
                return;
            _common = false;
            SettingsPage.ScrollToTop();
            PivotPage.ScrollToTop();
            ShowPage();
        }

        // 選択中のアカウントをもう一度押しても、共通設定から戻る
        private void AccountClicked(object sender, MouseButtonEventArgs e)
        {
            if (_common && Account != null && ItemsControl.ContainerFromElement(AccountList, (DependencyObject)e.OriginalSource) is ListBoxItem)
            {
                _common = false;
                ShowPage();
            }
        }

        private void AccountKey(object sender, KeyEventArgs e)
        {
            if (_common && Account != null && (e.Key == Key.Enter || e.Key == Key.Space))
            {
                _common = false;
                ShowPage();
                e.Handled = true;
            }
        }

        // --- アカウント ---

        private void AddAccount(object sender, RoutedEventArgs e)
        {
            LoginTab.IsChecked = true;
            var account = _vm.AddAccount();
            _common = false;
            ShowPage();
            AccountList.ScrollIntoView(account);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ServerBox.Focus()));
        }

        private void AccountUp(object sender, RoutedEventArgs e) => MoveAccount(-1);
        private void AccountDown(object sender, RoutedEventArgs e) => MoveAccount(1);

        private void MoveAccount(int by)
        {
            _vm.MoveSelected(by);
            if (_vm.Selected != null)
                AccountList.ScrollIntoView(_vm.Selected);
            // 端に着いて押せなくなったら、キーボードで続けられるように反対のボタンへフォーカスを移す
            var (same, other) = by < 0 ? (AccountUpButton, AccountDownButton) : (AccountDownButton, AccountUpButton);
            (same.IsEnabled ? same : other).Focus();
        }

        private void PasswordEdited(object sender, RoutedEventArgs e)
        {
            if (!_showingPassword)
                Account?.SetPassword(PasswordInput.Password);
        }

        private void DeleteAccount(object sender, RoutedEventArgs e)
        {
            var account = Account;
            if (account == null)
                return;
            Ask($"「{account.Title}」を削除しますか？", "保存したログイン情報を削除し、ゲーム設定のファイルをごみ箱に移します。サーバ上のアカウントは削除されません。",
                "削除する", () => { _vm.DeleteAccount(account); ShowPage(); });
        }

        private void Launch(object sender, RoutedEventArgs e)
        {
            CommitFocused();
            Account?.Launch();
        }

        private void CreateShortcut(object sender, RoutedEventArgs e)
        {
            CommitFocused();
            var account = Account;
            if (account == null)
                return;
            if (System.IO.File.Exists(account.ShortcutPath))
                Ask("ショートカットを置き換えますか？", $"デスクトップに「{System.IO.Path.GetFileNameWithoutExtension(account.ShortcutPath)}」がすでにあります。いまの設定で作り直します。",
                    "置き換える", Create, "Primary");
            else
                Create();

            void Create()
            {
                account.CreateShortcut();
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ShortcutPanel.BringIntoView())); // 結果の文が画面の外に出ないように
            }
        }

        private void DismissNotice(object sender, RoutedEventArgs e) => Account?.DismissNotice();
        private void DismissWarning(object sender, RoutedEventArgs e) => _vm.Warning = null;

        private void BrowseBootloader(object sender, RoutedEventArgs e)
        {
            if (Account == null)
                return;
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "xiloader.exeを選択", Filter = "実行ファイル (*.exe)|*.exe", InitialDirectory = Store.Dir };
            if (Account.HasBootloader && Account.BootloaderError == null)
                dialog.InitialDirectory = System.IO.Path.GetDirectoryName(Store.FullPath(Account.Bootloader));
            if (dialog.ShowDialog(this) == true)
                Account.Bootloader = dialog.FileName;
        }

        private void ClearBootloader(object sender, RoutedEventArgs e) { if (Account != null) Account.Bootloader = ""; }

        // --- Pivot ---

        private void OverlayUp(object sender, RoutedEventArgs e) => MoveOverlay(sender, -1);
        private void OverlayDown(object sender, RoutedEventArgs e) => MoveOverlay(sender, 1);

        private void MoveOverlay(object sender, int by)
        {
            var button = (Button)sender;
            var overlay = (OverlayVm)button.DataContext;
            Account?.Pivot.Move(overlay, by);
            // 行が動くと部品が作り直されるので、続けて押せるように同じ行の同じボタンへフォーカスを戻す（端に着いたら反対のボタン）
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (OverlayList.ItemContainerGenerator.ContainerFromItem(overlay) is not ContentPresenter row)
                    return;
                var same = (UIElement)row.ContentTemplate.FindName(button.Name, row);
                (same.IsEnabled ? same : (UIElement)row.ContentTemplate.FindName(button.Name == "Up" ? "Down" : "Up", row)).Focus();
            }));
        }

        // --- ゲーム設定、VanaCore ---

        private void ResetSettings(object sender, RoutedEventArgs e)
        {
            var account = Account;
            if (account != null)
                Ask($"「{(CoreTab.IsChecked == true ? CoreTab : GameTab).Content}」の設定をすべて既定に戻しますか？", $"「{account.Title}」のこのタブの設定をすべて取り消します。ほかのタブやアカウントには影響しません。",
                    "既定に戻す", account.ResetSettings);
        }

        private void ImportGamepad(object sender, RoutedEventArgs e) => Account?.ImportGamepad();

        private void OpenIni(object sender, RoutedEventArgs e) => Account?.Attempt("iniを開けませんでした", () =>
            Process.Start(new ProcessStartInfo("notepad.exe", GameSession.Quote(Account.EnsureIni())) { UseShellExecute = false })?.Dispose());

        private void OpenBoot(object sender, RoutedEventArgs e)
        {
            var item = (BootItem)((FrameworkElement)sender).DataContext;
            if (item.FileToEdit() is { } file)
                Account?.Attempt("ファイルを開けませんでした", () =>
                    Process.Start(new ProcessStartInfo("notepad.exe", GameSession.Quote(file)) { UseShellExecute = false })?.Dispose());
        }

        private void BrowseSetting(object sender, RoutedEventArgs e)
        {
            var item = (FolderItem)((FrameworkElement)sender).DataContext;
            if (FolderPicker.Pick(this, item.Label, item.Start) is { } path)
                item.Text = path;
        }

        // --- VanaCoreのインストールと更新 ---

        private async void CheckUpdate(object sender, RoutedEventArgs e) => await _vm.Updater.Check();
        private void CancelUpdate(object sender, RoutedEventArgs e) => _vm.Updater.Cancel();
        private void DismissUpdate(object sender, RoutedEventArgs e) => _vm.Updater.Dismiss();

        private void ShowChanges(object sender, RoutedEventArgs e)
        {
            if (_vm.Updater.PageUrl is { } url) // GitHubのページであることは読み取ったときに確かめてある
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }

        private void UpdateVanaCore(object sender, RoutedEventArgs e) =>
            Ask($"VanaCoreを {_vm.Updater.LatestText} に更新しますか？",
                $"{_vm.Updater.InstalledText} から更新します（{_vm.Updater.SizeText}）。アカウント、設定、アドオンの設定、scripts\\boot.txt はそのまま残ります。更新が終わるまでゲームは起動できません。",
                "更新する", async () => await _vm.Updater.Install(), "Primary");

        private async void InstallVanaCore(object sender, RoutedEventArgs e)
        {
            // ダウンロードフォルダなどで実行すると、VanaCoreのファイルがほかのファイルと混ざってしまう
            if (Store.HasOtherFiles())
                Ask("このフォルダにインストールしますか？",
                    $"{Store.Dir} には、ほかのファイルがあります。VanaCoreのファイルがその中に加わります。新しいフォルダを作り、{Branding.AppName}.exe をそこへ移してから実行することをおすすめします。",
                    "ここにインストール", async () => await _vm.Updater.Install(), "Primary");
            else
                await _vm.Updater.Install();
        }

        // --- 共通設定 ---

        private void BrowsePol(object sender, RoutedEventArgs e)
        {
            if (FolderPicker.Pick(this, "PlayOnline Viewerのフォルダを選択", _vm.PolFolder) is { } path)
                _vm.PolFolder = path;
        }

        private void BrowseFfxi(object sender, RoutedEventArgs e)
        {
            if (FolderPicker.Pick(this, "FINAL FANTASY XIのフォルダを選択", _vm.FfxiFolder) is { } path)
                _vm.FfxiFolder = path;
        }

        private void ResetPol(object sender, RoutedEventArgs e) => _vm.ResetPol();
        private void ResetFfxi(object sender, RoutedEventArgs e) => _vm.ResetFfxi();

        // --- 入力の確定 ---

        private void CommitOnEnter(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                Commit((DependencyObject)sender);
        }

        private void CommitOnClose(object sender, EventArgs e) => Commit((DependencyObject)sender);

        private static void Commit(DependencyObject? box)
        {
            if (box is ComboBox)
                BindingOperations.GetBindingExpression(box, ComboBox.TextProperty)?.UpdateSource();
            else if (box is TextBox)
                BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateSource();
        }

        /// <summary>入力中の欄を確定する（コンボボックスの中の入力欄なら、その親を）。</summary>
        private static void CommitFocused()
        {
            var focused = Keyboard.FocusedElement as FrameworkElement;
            Commit(focused);
            Commit(focused?.TemplatedParent);
        }

        // --- 確認 ---

        private void Ask(string title, string text, string yes, Action confirmed, string style = "Danger")
        {
            ConfirmYes.Style = (Style)FindResource(style);
            ConfirmTitle.Text = title;
            ConfirmText.Text = text;
            ConfirmYes.Content = yes;
            _confirmed = confirmed;
            _focusBefore = Keyboard.FocusedElement;
            Confirm.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ConfirmNo.Focus()));
        }

        private void CloseConfirm()
        {
            Confirm.Visibility = Visibility.Collapsed;
            _confirmed = null;
            _focusBefore?.Focus();
        }

        private void ConfirmCancel(object sender, RoutedEventArgs e) => CloseConfirm();

        private void ConfirmAccept(object sender, RoutedEventArgs e)
        {
            var action = _confirmed;
            CloseConfirm();
            action?.Invoke();
        }

        private void ConfirmKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
                CloseConfirm();
        }

        // --- ウィンドウ ---

        private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void Maximize(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void CloseWindow(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_vm.Updater.Installing) // ファイルの入れ替え中。数秒で終わる
            {
                e.Cancel = true;
                return;
            }
            CommitFocused();
            if (!_vm.SaveNow())
                MessageBox.Show(this, _vm.Warning, Branding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            base.OnClosing(e);
        }
    }
}
