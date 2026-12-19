using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class PickerTest
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public IntPtr lpstrFilter;
        public IntPtr lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;
        public IntPtr lpstrInitialDir;
        public IntPtr lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public IntPtr lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int flagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetOpenFileNameW(ref OpenFileName ofn);

    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string cls, string title);

    private const int OFN_HIDEREADONLY = 0x00000004;
    private const int OFN_NOCHANGEDIR = 0x00000008;
    private const int OFN_PATHMUSTEXIST = 0x00000800;
    private const int OFN_FILEMUSTEXIST = 0x00001000;
    private const int OFN_EXPLORER = 0x00080000;
    private const int OFN_DONTADDTORECENT = 0x02000000;

    private static int Main(string[] args)
    {
        bool seed = args.Length > 0 && args[0] == "seed";
        bool owner = args.Length > 1 && args[1] == "owner";
        string dir = Path.Combine(
            @"C:\Game\Mods\InfoHud", "HrRecords");

        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("mode: seed=" + seed + " owner=" + owner);
        Console.WriteLine("dir exists: " + Directory.Exists(dir) + "  ->  " + dir);
        Console.WriteLine("struct size: " + Marshal.SizeOf(typeof(OpenFileName)));

        const int bufChars = 1024;
        IntPtr pFilter = IntPtr.Zero, pFile = IntPtr.Zero, pTitle = IntPtr.Zero, pDefExt = IntPtr.Zero, pInitDir = IntPtr.Zero;
        try
        {
            OpenFileName ofn = new OpenFileName();
            ofn.lStructSize = Marshal.SizeOf(typeof(OpenFileName));
            ofn.hwndOwner = owner ? GetActiveWindow() : IntPtr.Zero;

            pFilter = Marshal.StringToHGlobalUni(
                "心率回放文件 (*.hrplay)\0*.hrplay\0所有文件 (*.*)\0*.*\0\0");
            ofn.lpstrFilter = pFilter;
            ofn.nFilterIndex = 1;

            pFile = Marshal.AllocHGlobal(bufChars * 2);
            Marshal.Copy(new byte[bufChars * 2], 0, pFile, bufChars * 2);
            ofn.lpstrFile = pFile;
            ofn.nMaxFile = bufChars;

            if (seed)
            {
                byte[] s = Encoding.Unicode.GetBytes(dir.TrimEnd('\\') + "\\" + "\0");
                Marshal.Copy(s, 0, pFile, s.Length);
                Console.WriteLine("seed bytes: " + s.Length + " / cap " + (bufChars * 2));
            }

            pTitle = Marshal.StringToHGlobalUni("选择心率回放文件");
            ofn.lpstrTitle = pTitle;

            pDefExt = Marshal.StringToHGlobalUni("hrplay");
            ofn.lpstrDefExt = pDefExt;

            if (Directory.Exists(dir))
            {
                pInitDir = Marshal.StringToHGlobalUni(dir);
                ofn.lpstrInitialDir = pInitDir;
            }

            ofn.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_EXPLORER | OFN_NOCHANGEDIR | OFN_HIDEREADONLY | OFN_DONTADDTORECENT;

            new Thread(delegate ()
            {
                Thread.Sleep(3000);
                IntPtr h = FindWindowW(null, "选择心率回放文件");
                Console.WriteLine("[probe] dialog hwnd=" + h + "  (0 = 没找到窗口)");
            }) { IsBackground = true }.Start();

            bool ok = GetOpenFileNameW(ref ofn);
            int err = ok ? 0 : CommDlgExtendedError();
            Console.WriteLine("result=" + ok + " CommDlgExtendedError=" + err + " (0=用户取消)");
            if (ok) Console.WriteLine("picked=" + Marshal.PtrToStringUni(pFile));
            return 0;
        }
        finally
        {
            if (pFilter != IntPtr.Zero) Marshal.FreeHGlobal(pFilter);
            if (pFile != IntPtr.Zero) Marshal.FreeHGlobal(pFile);
            if (pTitle != IntPtr.Zero) Marshal.FreeHGlobal(pTitle);
            if (pDefExt != IntPtr.Zero) Marshal.FreeHGlobal(pDefExt);
            if (pInitDir != IntPtr.Zero) Marshal.FreeHGlobal(pInitDir);
        }
    }
}
