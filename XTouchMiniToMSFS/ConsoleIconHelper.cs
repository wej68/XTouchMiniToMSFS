using Microsoft.Win32.SafeHandles;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;


namespace XTouchMiniToMSFS
{

    public static class ConsoleIconHelper
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetStdHandle(int nStdHandle, IntPtr hHandle);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CreateFile(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleIcon(IntPtr hIcon);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint PrivateExtractIcons(
            string szFileName, int nIconIndex, int cxIcon, int cyIcon,
            IntPtr[] phicon, uint[] piconid, uint nIcons, uint flags);

        private const int STD_INPUT_HANDLE = -10;
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;

        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;

        private const uint WM_SETICON = 0x0080;
        private static readonly IntPtr ICON_SMALL = new IntPtr(0);
        private static readonly IntPtr ICON_BIG = new IntPtr(1);

        private static IntPtr _hSmallIcon = IntPtr.Zero;
        private static IntPtr _hBigIcon = IntPtr.Zero;

        public static void Initialize()
        {
            AllocConsole();

            // 1. Overwrite the redirected VS debugger standard handles with real console handles
            IntPtr stdOut = CreateFile("CONOUT$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            IntPtr stdIn = CreateFile("CONIN$", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

            SetStdHandle(STD_OUTPUT_HANDLE, stdOut);
            SetStdHandle(STD_ERROR_HANDLE, stdOut);
            SetStdHandle(STD_INPUT_HANDLE, stdIn);

            // 2. Re-bind .NET's managed Console streams to those real handles
            var writer = new StreamWriter(new FileStream(new SafeFileHandle(stdOut, ownsHandle: false), FileAccess.Write)) { AutoFlush = true };
            var reader = new StreamReader(new FileStream(new SafeFileHandle(stdIn, ownsHandle: false), FileAccess.Read));

            Console.SetOut(writer);
            Console.SetError(writer);
            Console.SetIn(reader);

            // 3. Apply the high-res taskbar icon
            try
            {
                string looseIco = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "favicon.ico");
                string sourcePath = File.Exists(looseIco)
                    ? looseIco
                    : Assembly.GetEntryAssembly().Location;

                IntPtr[] smallIcons = new IntPtr[1];
                uint[] smallIds = new uint[1];
                if (PrivateExtractIcons(sourcePath, 0, 16, 16, smallIcons, smallIds, 1, 0) > 0)
                    _hSmallIcon = smallIcons[0];

                IntPtr[] bigIcons = new IntPtr[1];
                uint[] bigIds = new uint[1];
                if (PrivateExtractIcons(sourcePath, 0, 256, 256, bigIcons, bigIds, 1, 0) > 0)
                    _hBigIcon = bigIcons[0];

                if (_hBigIcon != IntPtr.Zero)
                    SetConsoleIcon(_hBigIcon);

                IntPtr consoleHwnd = GetConsoleWindow();
                if (consoleHwnd != IntPtr.Zero)
                {
                    if (_hSmallIcon != IntPtr.Zero)
                        SendMessage(consoleHwnd, WM_SETICON, ICON_SMALL, _hSmallIcon);
                    if (_hBigIcon != IntPtr.Zero)
                        SendMessage(consoleHwnd, WM_SETICON, ICON_BIG, _hBigIcon);
                }
            }
            catch { }
        }
    }



}
