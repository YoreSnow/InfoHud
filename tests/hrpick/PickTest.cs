using System;
using System.Runtime.InteropServices;

class PickTest
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OpenFileName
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
    static extern bool GetOpenFileNameW(ref OpenFileName ofn);

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int CommDlgExtendedError();

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    static extern IntPtr GetModuleHandleA(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    const int OFN_HIDEREADONLY = 0x00000004;
    const int OFN_NOCHANGEDIR = 0x00000008;
    const int OFN_PATHMUSTEXIST = 0x00000800;
    const int OFN_FILEMUSTEXIST = 0x00001000;
    const int OFN_EXPLORER = 0x00080000;
    const int OFN_DONTADDTORECENT = 0x02000000;

    static int fail = 0;
    static void Check(string label, bool ok, string detail)
    {
        if (!ok) fail++;
        Console.WriteLine((ok ? "  OK   " : "  FAIL ") + label + " -> " + detail);
    }

    static void Main()
    {
        int size = Marshal.SizeOf(typeof(OpenFileName));
        int expect = IntPtr.Size == 8 ? 152 : 76;
        Check("Marshal.SizeOf(OpenFileName)", size == expect, size + " (expected " + expect + " for " + (IntPtr.Size * 8) + "-bit)");

        // --- bogus lStructSize: Windows must reject instantly with CDERR_STRUCTSIZE(0x1), no UI ---
        OpenFileName bad = new OpenFileName();
        bad.lStructSize = 0;
        bool okBad = GetOpenFileNameW(ref bad);
        int err = CommDlgExtendedError();
        Check("bogus lStructSize rejected w/o UI", !okBad && err == 0x0001, "returned=" + okBad + " CommDlgExtendedError=0x" + err.ToString("X4"));

        IntPtr h = GetModuleHandleA("comdlg32.dll");
        Check("comdlg32.dll loaded by the call", h != IntPtr.Zero, "0x" + h.ToString("X"));
        IntPtr fnW = h == IntPtr.Zero ? IntPtr.Zero : GetProcAddress(h, "GetOpenFileNameW");
        Check("exports GetOpenFileNameW", fnW != IntPtr.Zero, "0x" + fnW.ToString("X"));

        // --- real argument block (built exactly like Hr.PickReplayFile), no dialog shown ---
        const int bufChars = 1024;
        const string ext = ".hrplay";
        IntPtr pFilter = IntPtr.Zero, pFile = IntPtr.Zero, pTitle = IntPtr.Zero, pDefExt = IntPtr.Zero;
        try
        {
            OpenFileName ofn = new OpenFileName();
            ofn.lStructSize = Marshal.SizeOf(typeof(OpenFileName));
            pFilter = Marshal.StringToHGlobalUni("心率回放文件 (*" + ext + ")\0*" + ext + "\0所有文件 (*.*)\0*.*\0\0");
            ofn.lpstrFilter = pFilter;
            ofn.nFilterIndex = 1;
            pFile = Marshal.AllocHGlobal(bufChars * 2);
            Marshal.Copy(new byte[bufChars * 2], 0, pFile, bufChars * 2);
            ofn.lpstrFile = pFile;
            ofn.nMaxFile = bufChars;
            pTitle = Marshal.StringToHGlobalUni("选择心率回放文件");
            ofn.lpstrTitle = pTitle;
            pDefExt = Marshal.StringToHGlobalUni(ext.TrimStart('.'));
            ofn.lpstrDefExt = pDefExt;
            ofn.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_EXPLORER | OFN_NOCHANGEDIR | OFN_HIDEREADONLY | OFN_DONTADDTORECENT;

            string filter = Marshal.PtrToStringUni(pFilter);
            Check("filter starts with human label", filter.StartsWith("心率回放文件"), filter.Replace("\0", "|"));
            Check("filter has double-null terminator", Marshal.ReadInt16(pFilter, System.Text.Encoding.Unicode.GetByteCount("心率回放文件 (*" + ext + ")\0*" + ext + "\0所有文件 (*.*)\0*.*\0") ) == 0
                && Marshal.ReadInt16(pFilter, System.Text.Encoding.Unicode.GetByteCount("心率回放文件 (*" + ext + ")\0*" + ext + "\0所有文件 (*.*)\0*.*\0") - 2) == 0,
                "trailing WORDs are 0");
            Check("file buffer readable as empty string", Marshal.PtrToStringUni(pFile) == "", "''");
            Check("nMaxFile set", ofn.nMaxFile == 1024, ofn.nMaxFile.ToString());
            Check("title marshaled", Marshal.PtrToStringUni(pTitle) == "选择心率回放文件", Marshal.PtrToStringUni(pTitle));
            Check("defExt marshaled", Marshal.PtrToStringUni(pDefExt) == "hrplay", Marshal.PtrToStringUni(pDefExt));
            Check("flags set", ofn.Flags == (OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_EXPLORER | OFN_NOCHANGEDIR | OFN_HIDEREADONLY | OFN_DONTADDTORECENT), "0x" + ofn.Flags.ToString("X8"));
        }
        finally
        {
            if (pFilter != IntPtr.Zero) Marshal.FreeHGlobal(pFilter);
            if (pFile != IntPtr.Zero) Marshal.FreeHGlobal(pFile);
            if (pTitle != IntPtr.Zero) Marshal.FreeHGlobal(pTitle);
            if (pDefExt != IntPtr.Zero) Marshal.FreeHGlobal(pDefExt);
        }

        Console.WriteLine(fail == 0 ? "ALL CHECKS PASSED" : (fail + " CHECK(S) FAILED"));
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
