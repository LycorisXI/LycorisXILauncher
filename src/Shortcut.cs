using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace LycorisXILauncher
{
    /// <summary>デスクトップに置く、VanaCore.exeを直接実行するショートカット（.lnk）。</summary>
    internal static class Shortcut
    {
        public static string DesktopPath(string title)
        {
            var name = Branding.ShortcutPrefix + Store.SafeName(title) + ".lnk";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name);
        }

        /// <summary>
        /// Windowsはショートカットの引数にある「%環境変数名%」を起動時に展開し、これを止める書き方はない。
        /// 展開で変わってしまう引数はショートカットでは正しく渡せない。
        /// </summary>
        public static bool CanCarry(string arguments) => Environment.ExpandEnvironmentVariables(arguments) == arguments;

        public static void Create(string file, string target, string arguments, string folder, string icon, string description, bool admin)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(target);
                link.SetArguments(arguments);
                link.SetWorkingDirectory(folder);
                link.SetIconLocation(icon, 0);
                link.SetDescription(description);
                if (admin)
                {
                    var data = (IShellLinkDataList)link;
                    data.GetFlags(out var flags);
                    data.SetFlags(flags | 0x2000); // SLDF_RUNAS_USER: プロパティの「管理者として実行」
                }
                ((IPersistFile)link).Save(file, true);
            }
            catch (COMException e)
            {
                throw new IOException(e.Message, e);
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, Guid("45E2B4AE-B1C3-11D0-B92F-00A0C90312E1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkDataList
        {
            void AddDataBlock(IntPtr block);
            void CopyDataBlock(uint signature, out IntPtr block);
            void RemoveDataBlock(uint signature);
            void GetFlags(out uint flags);
            void SetFlags(uint flags);
        }

        // メソッドの順番はCOMの定義どおりでなければならない。使わないものも省けない
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder icon, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icon, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
