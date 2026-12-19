
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class AdoFilePick
{
    private static bool _detailedLog;

    [STAThread]
    static int Main(string[] args)
    {
        string outFile = null, kind = "file", dir = null, title = null, filter = null, ext = null;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string v = i + 1 < args.Length ? args[i + 1] : null;
            switch (a)
            {
                case "--out": outFile = v; i++; break;
                case "--kind": kind = v ?? "file"; i++; break;
                case "--dir": dir = v; i++; break;
                case "--title": title = v; i++; break;
                case "--filter": filter = v; i++; break;
                case "--ext": ext = v; i++; break;
                case "--detailed-log": _detailedLog = true; break;
            }
        }
        if (string.IsNullOrEmpty(outFile))
        {
            Console.Error.WriteLine("缺少 --out");
            return 2;
        }
        if (!_detailedLog)
        {
            try
            {
                string oldLog = Path.Combine(Path.GetTempPath(), "AdoFilePick.log");
                if (File.Exists(oldLog)) File.Delete(oldLog);
            }
            catch { }
        }

        int hr = CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED);
        string path = null;
        bool canceled = false;
        string err = null;
        try
        {
            StartForegroundWatch();
            int code = ShowDialog(kind == "folder", title, filter, dir, ext, out path, out err);
            canceled = (code == 1);
            if (code == 2 && string.IsNullOrEmpty(err)) err = "未知错误";
            Error("code=" + code + " kind=" + kind + " dir=" + (dir ?? "<null>") + " path=" + (path ?? "<null>") + " err=" + (err ?? "<null>"));
        }
        catch (Exception e)
        {
            err = e.GetType().Name + ": " + e.Message;
        }
        finally
        {
            if (hr == 0 || hr == 1) { try { CoUninitialize(); } catch { } }
        }

        string body;
        if (path != null) body = "OK\n" + path;
        else if (canceled) body = "CANCEL";
        else body = "ERR\n" + (err ?? "unknown");

        try
        {
            string part = outFile + ".part";
            File.WriteAllText(part, body, new UTF8Encoding(false));
            if (File.Exists(outFile)) File.Delete(outFile);
            File.Move(part, outFile);
        }
        catch (Exception e)
        {
            Error("写结果失败(" + outFile + "): " + e.Message);
            return 3;
        }
        return 0;
    }

    static void Error(string msg)
    {
        if (!_detailedLog) return;
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "AdoFilePick.log"),
                DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine,
                new UTF8Encoding(false));
        }
        catch { }
    }


    /// <summary>返回 0=选中 1=取消 2=失败（err 带原因）。</summary>
    static int ShowDialog(bool folder, string title, string filter, string dir, string ext,
                          out string path, out string err)
    {
        path = null; err = null;
        int hr = TryShellDialog(folder, title, filter, dir, ext, out path, out err);
        if (hr == 0) return 0;
        if (hr == 1) return 1;
        if (!folder)
        {
            string p2, e2;
            int r2 = TryComDlg(title, filter, dir, ext, out p2, out e2);
            if (r2 == 0) { path = p2; return 0; }
            if (r2 == 1) return 1;
            err = (err ?? "") + " / comdlg32: " + (e2 ?? "?");
            return 2;
        }
        return 2;
    }


    [ComImport]
    [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogCom { }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FilterSpec
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Spec;
    }

    [ComImport]
    [Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr hwndOwner);
        void SetFileTypes(uint cFileTypes, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] FilterSpec[] rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, uint fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
        void GetResults(out IntPtr ppenum);
        void GetSelectedItems(out IntPtr ppsai);
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath, IntPtr pbc, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

    private static readonly Guid IID_IShellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    private const uint FOS_PICKFOLDERS = 0x20;
    private const uint FOS_FORCEFILESYSTEM = 0x40;
    private const uint FOS_FILEMUSTEXIST = 0x1000;
    private const uint FOS_PATHMUSTEXIST = 0x800;
    private const uint FOS_NOCHANGEDIR = 0x8;
    private const uint SIGDN_FILESYSPATH = 0x80058000;
    private const int HR_CANCELLED = unchecked((int)0x800704C7);

    static int TryShellDialog(bool folder, string title, string filter, string dir, string ext,
                              out string path, out string err)
    {
        path = null; err = null;
        IFileOpenDialog dlg = null;
        try
        {
            dlg = (IFileOpenDialog)new FileOpenDialogCom();
            uint opts = FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_NOCHANGEDIR;
            if (folder) opts |= FOS_PICKFOLDERS;
            else opts |= FOS_FILEMUSTEXIST;
            dlg.SetOptions(opts);
            if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);

            if (!folder && !string.IsNullOrEmpty(filter))
            {
                var list = BuildSpecs(filter);
                if (list.Count > 0) dlg.SetFileTypes((uint)list.Count, list.ToArray());
            }
            if (!folder && !string.IsNullOrEmpty(ext))
                dlg.SetDefaultExtension(ext.TrimStart('.'));

            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                try
                {
                    IShellItem folderItem;
                    Guid iid = IID_IShellItem;
                    SHCreateItemFromParsingName(dir, IntPtr.Zero, ref iid, out folderItem);
                    if (folderItem != null)
                    {
                        dlg.SetFolder(folderItem);
                        Marshal.FinalReleaseComObject(folderItem);
                    }
                }
                catch { }
            }

            int hr = dlg.Show(IntPtr.Zero);
            if (hr == HR_CANCELLED) return 1;
            if (hr != 0) { err = "IFileOpenDialog 0x" + hr.ToString("X8"); return 2; }

            IShellItem item = null;
            try
            {
                dlg.GetResult(out item);
                if (item == null) return 1;
                string p;
                item.GetDisplayName(SIGDN_FILESYSPATH, out p);
                if (string.IsNullOrEmpty(p)) { err = "取不到文件路径"; return 2; }
                path = p.Trim();
                return 0;
            }
            finally
            {
                if (item != null && Marshal.IsComObject(item)) { try { Marshal.FinalReleaseComObject(item); } catch { } }
            }
        }
        catch (Exception e)
        {
            err = "IFileOpenDialog 异常 " + e.GetType().Name + ": " + e.Message;
            return 2;
        }
        finally
        {
            if (dlg != null && Marshal.IsComObject(dlg)) { try { Marshal.FinalReleaseComObject(dlg); } catch { } }
        }
    }

    static System.Collections.Generic.List<FilterSpec> BuildSpecs(string filter)
    {
        var list = new System.Collections.Generic.List<FilterSpec>();
        string[] parts = filter.Split('|');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            if (parts[i].Length == 0 || parts[i + 1].Length == 0) continue;
            list.Add(new FilterSpec { Name = parts[i], Spec = parts[i + 1] });
        }
        if (list.Count == 0) list.Add(new FilterSpec { Name = "所有文件", Spec = "*.*" });
        return list;
    }


    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int lStructSize; public IntPtr hwndOwner; public IntPtr hInstance;
        public IntPtr lpstrFilter; public IntPtr lpstrCustomFilter; public int nMaxCustFilter; public int nFilterIndex;
        public IntPtr lpstrFile; public int nMaxFile; public IntPtr lpstrFileTitle; public int nMaxFileTitle;
        public IntPtr lpstrInitialDir; public IntPtr lpstrTitle; public int Flags;
        public short nFileOffset; public short nFileExtension; public IntPtr lpstrDefExt;
        public IntPtr lCustData; public IntPtr lpfnHook; public IntPtr lpTemplateName;
        public IntPtr pvReserved; public int dwReserved; public int flagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetOpenFileNameW(ref OpenFileName ofn);
    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();

    static int TryComDlg(string title, string filter, string dir, string ext, out string path, out string err)
    {
        path = null; err = null;
        const int bufChars = 2048;
        IntPtr pFilter = IntPtr.Zero, pFile = IntPtr.Zero, pTitle = IntPtr.Zero, pExt = IntPtr.Zero, pDir = IntPtr.Zero;
        try
        {
            var ofn = new OpenFileName();
            ofn.lStructSize = Marshal.SizeOf(typeof(OpenFileName));
            ofn.hwndOwner = IntPtr.Zero;

            pFilter = Marshal.StringToHGlobalUni(BuildFilterString(filter));
            ofn.lpstrFilter = pFilter;
            ofn.nFilterIndex = 1;

            pFile = Marshal.AllocHGlobal(bufChars * 2);
            Marshal.Copy(new byte[bufChars * 2], 0, pFile, bufChars * 2);
            ofn.lpstrFile = pFile;
            ofn.nMaxFile = bufChars;
            if (!string.IsNullOrEmpty(dir))
            {
                var seed = Encoding.Unicode.GetBytes(dir.TrimEnd('\\') + "\\");
                if (seed.Length + 2 <= bufChars * 2) Marshal.Copy(seed, 0, pFile, seed.Length);
            }
            if (!string.IsNullOrEmpty(title)) { pTitle = Marshal.StringToHGlobalUni(title); ofn.lpstrTitle = pTitle; }
            if (!string.IsNullOrEmpty(ext)) { pExt = Marshal.StringToHGlobalUni(ext.TrimStart('.')); ofn.lpstrDefExt = pExt; }
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) { pDir = Marshal.StringToHGlobalUni(dir); ofn.lpstrInitialDir = pDir; }

            ofn.Flags = 0x00001000 | 0x00000800 | 0x00080000 | 0x00000008 | 0x00000004 | 0x02000000;
            if (!GetOpenFileNameW(ref ofn))
            {
                int e = CommDlgExtendedError();
                if (e != 0) { err = "comdlg32 0x" + e.ToString("X"); return 2; }
                return 1;
            }
            string p = Marshal.PtrToStringUni(pFile);
            path = p == null ? null : p.Trim();
            return path == null ? 1 : 0;
        }
        catch (Exception e)
        {
            err = "comdlg32 异常: " + e.Message;
            return 2;
        }
        finally
        {
            if (pFilter != IntPtr.Zero) Marshal.FreeHGlobal(pFilter);
            if (pFile != IntPtr.Zero) Marshal.FreeHGlobal(pFile);
            if (pTitle != IntPtr.Zero) Marshal.FreeHGlobal(pTitle);
            if (pExt != IntPtr.Zero) Marshal.FreeHGlobal(pExt);
            if (pDir != IntPtr.Zero) Marshal.FreeHGlobal(pDir);
        }
    }

    static string BuildFilterString(string filter)
    {
        if (string.IsNullOrEmpty(filter)) return "所有文件 (*.*)\0*.*\0\0";
        var sb = new StringBuilder();
        string[] parts = filter.Split('|');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            if (parts[i].Length == 0 || parts[i + 1].Length == 0) continue;
            sb.Append(parts[i]).Append('\0').Append(parts[i + 1]).Append('\0');
        }
        sb.Append('\0');
        return sb.ToString();
    }


    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr hWnd, StringBuilder buf, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr pvReserved, uint coInit);
    [DllImport("ole32.dll")] static extern void CoUninitialize();

    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_SHOWWINDOW = 0x0040;
    const int SW_SHOWNORMAL = 1;
    const uint COINIT_APARTMENTTHREADED = 0x2;

    static volatile bool _stopWatch;

    static void StartForegroundWatch()
    {
        uint pid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        var t = new Thread(delegate ()
        {
            IntPtr last = IntPtr.Zero;
            for (int i = 0; i < 3000 && !_stopWatch; i++)
            {
                Thread.Sleep(100);
                IntPtr h = FindOwnDialog(pid);
                if (h == IntPtr.Zero || h == last) continue;
                last = h;
                try
                {
                    ShowWindow(h, SW_SHOWNORMAL);
                    SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                    BringWindowToTop(h);
                    SetForegroundWindow(h);
                }
                catch { }
            }
        });
        t.IsBackground = true;
        t.Name = "AdoFilePickForeground";
        t.Start();
    }

    static IntPtr FindOwnDialog(uint pid)
    {
        IntPtr found = IntPtr.Zero;
        try
        {
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                uint wp;
                GetWindowThreadProcessId(h, out wp);
                if (wp != pid) return true;
                var sb = new StringBuilder(64);
                GetClassNameW(h, sb, sb.Capacity);
                if (sb.ToString() != "#32770") return true;
                found = h;
                return false;
            }, IntPtr.Zero);
        }
        catch { }
        return found;
    }
}
