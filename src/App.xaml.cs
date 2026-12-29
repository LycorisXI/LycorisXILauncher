using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LycorisXILauncher
{
    public partial class App : Application
    {
        private Mutex? _single;

        [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32")] private static extern bool IsIconic(IntPtr window);

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // 同じフォルダで2つ動くと設定を上書きし合うので、すでにある方を前に出す
            using (var sha = SHA256.Create())
            {
                var folder = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(Store.Dir.ToLowerInvariant()))).Replace('/', '_');
                _single = new Mutex(true, @"Local\" + Branding.AppName + "." + folder, out var first);
                if (!first)
                {
                    ShowOther();
                    Shutdown();
                    return;
                }
            }
            DispatcherUnhandledException += (_, args) =>
            {
                MessageBox.Show("予期しないエラーが発生しました。\n\n" + args.Exception.Message, Branding.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = MainWindow?.IsLoaded == true;
            };
            // 閉じたコンボボックスの上でホイールを回しても値を変えず、ページをスクロールする
            EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((sender, args) =>
            {
                var box = (ComboBox)sender;
                if (box.IsDropDownOpen)
                    return;
                args.Handled = true;
                (VisualTreeHelper.GetParent(box) as UIElement)?.RaiseEvent(
                    new MouseWheelEventArgs(args.MouseDevice, args.Timestamp, args.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
            }));
            try
            {
                MainWindow = new MainWindow();
            }
            catch (Exception error) when (MainVm.IsFileProblem(error))
            {
                MessageBox.Show("設定を読み込めませんでした。\n\n" + error.Message, Branding.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }
            MainWindow.Show();
        }

        private static void ShowOther()
        {
            var me = Process.GetCurrentProcess();
            var window = Process.GetProcessesByName(me.ProcessName).Where(p => p.Id != me.Id).Select(p => p.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero);
            if (window == IntPtr.Zero)
                return;
            if (IsIconic(window))
                ShowWindow(window, 9 /* SW_RESTORE */);
            SetForegroundWindow(window);
        }
    }
}
