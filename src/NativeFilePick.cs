
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

namespace AdoNativePick
{
    internal enum PickPhase { Warm, InProc, Helper, Finished }

    /// <summary>一次选择请求。</summary>
    public sealed class PickRequest
    {
        /// <summary>选中的绝对路径；null = 用户取消或失败（看 Failed / Error）。</summary>
        public string Path;
        /// <summary>线程已结束（成功/取消/失败都算）。</summary>
        public bool Done;
        /// <summary>真出错（不是用户取消）。</summary>
        public bool Failed;
        /// <summary>出错原因 / 诊断信息（给日志和设置页看）。</summary>
        public string Error;

        public bool Canceled { get { return Done && !Failed && string.IsNullOrEmpty(Path); } }

        internal string Kind;
        internal string Title;
        internal string Filter;
        internal string InitialDir;
        internal string DefaultExt;
        internal PickPhase Phase;
        internal Thread Worker;
        internal volatile bool StopWatcher;
        internal bool LeftFullscreen;
        internal FullScreenMode PrevMode;
        internal float BeginTime;
        internal float WarmUntil;
        internal float DialogStart;
        internal int Frames;
        internal bool InProcTried;
        internal bool HelperTried;
        internal Process Helper;
        internal string HelperResult;
        internal string HelperError;
    }

    public static class NativeFilePick
    {
        /// <summary>切窗口模式再弹框（独占全屏下对话框会被压在游戏后面）。</summary>
        public static bool ForceWindowed = true;

        /// <summary>可选日志出口（mod 里接上自己的 Logger，排查时能看到每一步）。</summary>
        public static Action<string> Log;

        /// <summary>mod 自己的目录（mod 启动时用 modEntry.Path 设进来，找 AdoFilePick.exe 最可靠）。</summary>
        public static string ModDir;

        private const int WatchMs = 15000;


        /// <summary>选文件。</summary>
        public static PickRequest BeginFile(string title, string filter, string initialDir, string defaultExt)
        {
            PickRequest req = new PickRequest
            {
                Kind = "file",
                Title = title,
                Filter = filter,
                InitialDir = initialDir,
                DefaultExt = defaultExt
            };
            Begin(req);
            return req;
        }

        /// <summary>选目录（视频输出目录之类）。</summary>
        public static PickRequest BeginFolder(string title, string initialDir)
        {
            PickRequest req = new PickRequest { Kind = "folder", Title = title, InitialDir = initialDir };
            Begin(req);
            return req;
        }

        /// <summary>请求是否还没结束。</summary>
        public static bool Busy(PickRequest req)
        {
            return req != null && !req.Done;
        }

        /// <summary>每帧（主线程）调用。</summary>
        public static bool Poll(PickRequest req)
        {
            if (req == null) return false;
            if (req.Done)
            {
                Cleanup(req);
                return true;
            }

            switch (req.Phase)
            {
                case PickPhase.Warm:
                    {
                        req.Frames++;
                        bool windowed = true;
                        try { windowed = Screen.fullScreenMode == FullScreenMode.Windowed; } catch { }
                        if (req.Frames >= 4 && (windowed || !req.LeftFullscreen) &&
                            Time.realtimeSinceStartup >= req.WarmUntil)
                        {
                            Dispatch(req);
                        }
                        else if (Time.realtimeSinceStartup - req.BeginTime > 2.5f)
                        {
                            Dispatch(req);
                        }
                        return false;
                    }

                case PickPhase.InProc:
                    {
                        if (!req.Done) return false;
                        if (!req.Failed || !string.IsNullOrEmpty(req.Path))
                        {
                            req.Phase = PickPhase.Finished;
                            break;
                        }
                        Note(req, "进程内对话框失败：" + req.Error);
                        if (!StartHelper(req)) req.Phase = PickPhase.Finished;
                        return false;
                    }

                case PickPhase.Helper:
                    {
                        if (!PollHelper(req)) return false;
                        break;
                    }

                case PickPhase.Finished:
                    break;
            }

            Cleanup(req);
            return true;
        }

        /// <summary>放弃这次请求（比如 mod 被关掉 / 换场景）。</summary>
        public static void Abandon(PickRequest req)
        {
            if (req == null) return;
            req.StopWatcher = true;
            try { if (req.Helper != null && !req.Helper.HasExited) req.Helper.Kill(); } catch { }
            if (req.HelperResult != null) { try { File.Delete(req.HelperResult); } catch { } }
            RestoreFullscreen(req);
            req.Done = true;
            req.Phase = PickPhase.Finished;
        }


        private static void Begin(PickRequest req)
        {
            req.Phase = PickPhase.Warm;
            req.Frames = 0;
            try { req.BeginTime = Time.realtimeSinceStartup; } catch { }
            req.WarmUntil = req.BeginTime + 0.35f;
            LeaveFullscreen(req);
        }

        /// <summary>等窗口模式生效后：优先独立进程（稳），其次进程内 COM。</summary>
        private static void Dispatch(PickRequest req)
        {
            if (StartHelper(req)) return;
            StartInProc(req);
        }

        internal static void Note(PickRequest req, string text)
        {
            if (!InfoHud.Main.DetailedLogEnabled) return;
            try
            {
                if (Log != null) Log("[pick] " + text);
            }
            catch { }
        }


        /// <summary>找 AdoFilePick.exe：mod 目录 → 上一级（Mods 根）。</summary>
        private static string FindHelperExe()
        {
            try
            {
                string dir = null;
                try { dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); } catch { }
                var dirs = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrEmpty(ModDir)) dirs.Add(ModDir);
                if (!string.IsNullOrEmpty(dir)) dirs.Add(dir);
                foreach (string d in dirs)
                {
                    try
                    {
                        string c = Path.Combine(d, "AdoFilePick.exe");
                        if (File.Exists(c)) return Path.GetFullPath(c);
                    }
                    catch { }
                    try
                    {
                        string c = Path.Combine(Path.Combine(d, ".."), "AdoFilePick.exe");
                        if (File.Exists(c)) return Path.GetFullPath(c);
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        /// <summary>拉起 AdoFilePick.exe。</summary>
        private static bool StartHelper(PickRequest req)
        {
            if (req.HelperTried) return false;
            req.HelperTried = true;

            string exe = FindHelperExe();
            if (exe == null)
            {
                Note(req, "没找到 AdoFilePick.exe，退回进程内对话框");
                return false;
            }

            try
            {
                string tmp = Path.Combine(Path.GetTempPath(), "AdoFilePickMods");
                Directory.CreateDirectory(tmp);
                string result = Path.Combine(tmp, "pick_" + Guid.NewGuid().ToString("N") + ".txt");
                req.HelperResult = result;

                var sb = new StringBuilder();
                sb.Append("--kind ").Append(req.Kind == "folder" ? "folder" : "file");
                sb.Append(" --out ").Append(Quote(result));
                if (!string.IsNullOrEmpty(req.InitialDir)) sb.Append(" --dir ").Append(Quote(req.InitialDir));
                if (!string.IsNullOrEmpty(req.Title)) sb.Append(" --title ").Append(Quote(req.Title));
                if (!string.IsNullOrEmpty(req.Filter)) sb.Append(" --filter ").Append(Quote(req.Filter));
                if (!string.IsNullOrEmpty(req.DefaultExt)) sb.Append(" --ext ").Append(Quote(req.DefaultExt.TrimStart('.')));
                if (InfoHud.Main.DetailedLogEnabled) sb.Append(" --detailed-log");

                var psi = new ProcessStartInfo(exe, sb.ToString())
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                };
                req.Helper = Process.Start(psi);
                req.Phase = PickPhase.Helper;
                Note(req, "已拉起 " + exe + " dir=" + (req.InitialDir ?? "<null>"));
                return true;
            }
            catch (Exception e)
            {
                req.HelperError = e.GetType().Name + ": " + e.Message;
                Note(req, "拉起 AdoFilePick.exe 失败：" + req.HelperError);
                return false;
            }
        }

        /// <summary>收独立进程的结果。</summary>
        private static bool PollHelper(PickRequest req)
        {
            Process p = req.Helper;
            if (p == null)
            {
                req.Failed = true;
                req.Error = "helper 未启动";
                req.Done = true;
                return true;
            }

            bool exited = false;
            int exitCode = 0;
            try { exited = p.HasExited; if (exited) exitCode = p.ExitCode; }
            catch { exited = true; }

            string text = null;
            if (req.HelperResult != null)
            {
                try { if (File.Exists(req.HelperResult)) text = File.ReadAllText(req.HelperResult, Encoding.UTF8); }
                catch { }
            }
            if (!exited && text == null) return false;

            if (text == null && req.HelperResult != null)
            {
                try { if (File.Exists(req.HelperResult)) text = File.ReadAllText(req.HelperResult, Encoding.UTF8); }
                catch { }
            }
            string cleanupPath = req.HelperResult;
            Process cleanupProc = exited ? null : p;
            if (cleanupPath != null || cleanupProc != null)
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try { if (cleanupProc != null) cleanupProc.WaitForExit(1500); } catch { }
                    if (cleanupPath != null)
                    {
                        try { File.Delete(cleanupPath); } catch { }
                    }
                });
            }

            if (!string.IsNullOrEmpty(text))
            {
                string first = text.Trim();
                string rest = "";
                int nl = first.IndexOf('\n');
                if (nl >= 0) { rest = first.Substring(nl + 1).Trim(); first = first.Substring(0, nl).Trim(); }

                if (first == "OK" && rest.Length > 0)
                {
                    req.Path = rest;
                    req.Done = true;
                    req.Phase = PickPhase.Finished;
                    Note(req, "选中 " + rest);
                    return true;
                }
                if (first == "CANCEL")
                {
                    req.Done = true;
                    req.Phase = PickPhase.Finished;
                    Note(req, "用户取消");
                    return true;
                }
                req.Failed = true;
                req.Error = "AdoFilePick: " + (rest.Length > 0 ? rest : "未知错误");
            }
            else
            {
                req.Failed = true;
                req.Error = "AdoFilePick 退出但没有结果（exit " + exitCode + "）";
            }

            Note(req, req.Error + "，退回进程内对话框");
            StartInProc(req);
            return req.Done;
        }

        private static string Quote(string s)
        {
            if (s == null) return "\"\"";
            return "\"" + s.Replace("\"", "'") + "\"";
        }


        private static void StartInProc(PickRequest req)
        {
            if (req.InProcTried)
            {
                req.Done = true;
                req.Phase = PickPhase.Finished;
                if (string.IsNullOrEmpty(req.Error)) req.Error = "对话框打不开";
                if (req.Path == null && !string.IsNullOrEmpty(req.Error)) req.Failed = true;
                return;
            }
            req.InProcTried = true;
            req.Phase = PickPhase.InProc;
            req.Done = false;
            req.Failed = false;
            req.Path = null;
            try { req.DialogStart = Time.realtimeSinceStartup; } catch { }
            StartWorker(req);
        }

        private static void StartWorker(PickRequest req)
        {
            try
            {
                Thread th = new Thread(delegate ()
                {
                    int hr = -1;
                    try
                    {
                        hr = CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED);
                        string path = req.Kind == "folder"
                            ? RunPickFolder(req.Title, req.InitialDir, req)
                            : RunDialog(req);
                        if (path != null) req.Path = path;
                    }
                    catch (Exception e)
                    {
                        req.Failed = true;
                        req.Error = e.GetType().Name + ": " + e.Message;
                    }
                    finally
                    {
                        if (hr == 0 || hr == 1) { try { CoUninitialize(); } catch { } }
                        req.Done = true;
                    }
                });
                th.IsBackground = true;
                th.Name = "NativeFilePick";
                try { th.SetApartmentState(ApartmentState.STA); } catch { }
                req.Worker = th;
                th.Start();
                StartWatcher(req);
            }
            catch (Exception e)
            {
                req.Failed = true;
                req.Error = "起选择线程失败：" + e.Message;
                req.Done = true;
            }
        }

        /// <summary>文件对话框：先 COM 的 IFileOpenDialog（现代资源管理器样式），失败退 comdlg32。</summary>
        private static string RunDialog(PickRequest req)
        {
            string comErr;
            bool comCanceled;
            string path = RunComFile(req.Title, req.Filter, req.InitialDir, req.DefaultExt, req, out comErr, out comCanceled);
            if (path != null) return path;
            if (comCanceled) return null;
            if (comErr != null) Note(req, "IFileOpenDialog 失败：" + comErr);

            string dlgErr;
            bool dlgCanceled;
            path = RunOpenFile(req.Title, req.Filter, req.InitialDir, req.DefaultExt, req, out dlgErr, out dlgCanceled);
            if (path != null) return path;
            if (dlgCanceled) return null;
            req.Failed = true;
            req.Error = (comErr ?? "?") + " / " + (dlgErr ?? "?");
            return null;
        }


        private static void LeaveFullscreen(PickRequest req)
        {
            if (!ForceWindowed) return;
            try
            {
                FullScreenMode mode = Screen.fullScreenMode;
                if (mode == FullScreenMode.Windowed) return;
                req.PrevMode = mode;
                req.LeftFullscreen = true;
                Screen.fullScreenMode = FullScreenMode.Windowed;
                Note(req, "临时切窗口模式（原 " + mode + "）");
            }
            catch (Exception e)
            {
                Note(req, "切窗口模式失败：" + e.Message);
            }
        }

        private static void RestoreFullscreen(PickRequest req)
        {
            if (req == null || !req.LeftFullscreen) return;
            req.LeftFullscreen = false;
            try { Screen.fullScreenMode = req.PrevMode; }
            catch { }
        }

        private static void Cleanup(PickRequest req)
        {
            req.StopWatcher = true;
            try { if (req.Helper != null && !req.Helper.HasExited) req.Helper.Kill(); } catch { }
            if (req.HelperResult != null) { try { File.Delete(req.HelperResult); } catch { } }
            RestoreFullscreen(req);
        }


        /// <summary>把本进程的对话框窗口抢到前台（#32770 = 标准对话框类）。</summary>
        private static void StartWatcher(PickRequest req)
        {
            req.StopWatcher = false;
            Thread w = new Thread(delegate ()
            {
                uint pid;
                try { pid = (uint)Process.GetCurrentProcess().Id; }
                catch { return; }
                IntPtr last = IntPtr.Zero;
                for (int i = 0; i < WatchMs / 100 && !req.StopWatcher; i++)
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
            w.IsBackground = true;
            w.Name = "NativeFilePickWatch";
            w.Start();
        }

        private static IntPtr FindOwnDialog(uint pid)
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
                    StringBuilder sb = new StringBuilder(32);
                    GetClassNameW(h, sb, sb.Capacity);
                    if (sb.ToString() != "#32770") return true;
                    found = h;
                    return false;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }


        [ComImport]
        [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialogCom
        {
        }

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
            void SetFileTypes(uint cFileTypes, FilterSpec[] rgFilterSpec);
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
        private const uint FOS_PATHMUSTEXIST = 0x800;
        private const uint FOS_FILEMUSTEXIST = 0x1000;
        private const uint SIGDN_FILESYSPATH = 0x80058000;
        private const int HR_CANCELLED = unchecked((int)0x800704C7);

        /// <summary>文件选择（COM）。</summary>
        private static string RunComFile(string title, string filter, string initialDir, string defaultExt,
                                         PickRequest req, out string err, out bool canceled)
        {
            err = null; canceled = false;
            IFileOpenDialog dlg = null;
            try
            {
                dlg = (IFileOpenDialog)new FileOpenDialogCom();
                dlg.SetOptions(FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_FILEMUSTEXIST);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);

                FilterSpec[] specs = BuildSpecs(filter);
                if (specs.Length > 0)
                {
                    dlg.SetFileTypes((uint)specs.Length, specs);
                    try { dlg.SetFileTypeIndex(1); } catch { }
                }
                if (!string.IsNullOrEmpty(defaultExt))
                {
                    try { dlg.SetDefaultExtension(defaultExt.TrimStart('.')); } catch { }
                }
                SetFolderIfExists(dlg, initialDir);

                int hr = dlg.Show(IntPtr.Zero);
                if (hr == HR_CANCELLED) { canceled = true; return null; }
                if (hr != 0) { err = "IFileOpenDialog 0x" + hr.ToString("X8"); return null; }

                IShellItem item = null;
                try
                {
                    dlg.GetResult(out item);
                    if (item == null) { canceled = true; return null; }
                    string p;
                    item.GetDisplayName(SIGDN_FILESYSPATH, out p);
                    if (string.IsNullOrEmpty(p)) { err = "取不到文件路径"; return null; }
                    return p.Trim();
                }
                finally { ReleaseCom(item); }
            }
            catch (Exception e)
            {
                err = "IFileOpenDialog 异常 " + e.GetType().Name + ": " + e.Message;
                return null;
            }
            finally { ReleaseCom(dlg); }
        }

        private static FilterSpec[] BuildSpecs(string filter)
        {
            if (string.IsNullOrEmpty(filter)) return new FilterSpec[0];
            System.Collections.Generic.List<FilterSpec> list = new System.Collections.Generic.List<FilterSpec>();
            string[] parts = filter.Split('|');
            for (int i = 0; i + 1 < parts.Length; i += 2)
            {
                if (parts[i].Length == 0 || parts[i + 1].Length == 0) continue;
                list.Add(new FilterSpec { Name = parts[i], Spec = parts[i + 1] });
            }
            return list.ToArray();
        }

        private static void SetFolderIfExists(IFileOpenDialog dlg, string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                IShellItem folder;
                Guid iid = IID_IShellItem;
                SHCreateItemFromParsingName(dir, IntPtr.Zero, ref iid, out folder);
                if (folder != null)
                {
                    dlg.SetFolder(folder);
                    ReleaseCom(folder);
                }
            }
            catch { }
        }

        private static void ReleaseCom(object o)
        {
            try
            {
                if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
            }
            catch { }
        }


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

        private const int OFN_HIDEREADONLY = 0x00000004;
        private const int OFN_NOCHANGEDIR = 0x00000008;
        private const int OFN_PATHMUSTEXIST = 0x00000800;
        private const int OFN_FILEMUSTEXIST = 0x00001000;
        private const int OFN_EXPLORER = 0x00080000;
        private const int OFN_DONTADDTORECENT = 0x02000000;

        private static string RunOpenFile(string title, string filter, string initialDir, string defaultExt,
                                          PickRequest req, out string err, out bool canceled)
        {
            err = null; canceled = false;
            const int bufChars = 1024;
            IntPtr pFilter = IntPtr.Zero, pFile = IntPtr.Zero, pTitle = IntPtr.Zero, pDefExt = IntPtr.Zero, pInitDir = IntPtr.Zero;
            try
            {
                OpenFileName ofn = new OpenFileName();
                ofn.lStructSize = Marshal.SizeOf(typeof(OpenFileName));
                ofn.hwndOwner = IntPtr.Zero;

                pFilter = Marshal.StringToHGlobalUni(BuildFilter(filter));
                ofn.lpstrFilter = pFilter;
                ofn.nFilterIndex = 1;

                pFile = Marshal.AllocHGlobal(bufChars * 2);
                Marshal.Copy(new byte[bufChars * 2], 0, pFile, bufChars * 2);
                ofn.lpstrFile = pFile;
                ofn.nMaxFile = bufChars;
                if (!string.IsNullOrEmpty(initialDir))
                {
                    try
                    {
                        byte[] seed = Encoding.Unicode.GetBytes(initialDir.TrimEnd('\\') + "\\");
                        if (seed.Length <= bufChars * 2) Marshal.Copy(seed, 0, pFile, seed.Length);
                    }
                    catch { }
                }

                if (!string.IsNullOrEmpty(title))
                {
                    pTitle = Marshal.StringToHGlobalUni(title);
                    ofn.lpstrTitle = pTitle;
                }
                if (!string.IsNullOrEmpty(defaultExt))
                {
                    pDefExt = Marshal.StringToHGlobalUni(defaultExt.TrimStart('.'));
                    ofn.lpstrDefExt = pDefExt;
                }
                try
                {
                    if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir))
                    {
                        pInitDir = Marshal.StringToHGlobalUni(initialDir);
                        ofn.lpstrInitialDir = pInitDir;
                    }
                }
                catch { }

                ofn.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_EXPLORER | OFN_NOCHANGEDIR | OFN_HIDEREADONLY | OFN_DONTADDTORECENT;
                if (!GetOpenFileNameW(ref ofn))
                {
                    int e = 0;
                    try { e = CommDlgExtendedError(); } catch { }
                    if (e != 0) { err = "comdlg32 0x" + e.ToString("X"); return null; }
                    canceled = true;
                    return null;
                }
                string p = Marshal.PtrToStringUni(pFile);
                return p == null ? "" : p.Trim();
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

        private static string BuildFilter(string filter)
        {
            if (string.IsNullOrEmpty(filter)) return "所有文件 (*.*)\0*.*\0\0";
            string[] parts = filter.Split('|');
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i + 1 < parts.Length; i += 2)
            {
                if (parts[i].Length == 0 || parts[i + 1].Length == 0) continue;
                sb.Append(parts[i]).Append('\0').Append(parts[i + 1]).Append('\0');
            }
            sb.Append('\0');
            return sb.ToString();
        }


        private static string RunPickFolder(string title, string initialDir, PickRequest req)
        {
            IFileOpenDialog dlg = null;
            try
            {
                dlg = (IFileOpenDialog)new FileOpenDialogCom();
                dlg.SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                SetFolderIfExists(dlg, initialDir);

                int hr = dlg.Show(IntPtr.Zero);
                if (hr != 0)
                {
                    if (hr != HR_CANCELLED && hr != 1)
                    {
                        req.Failed = true;
                        req.Error = "IFileOpenDialog 0x" + hr.ToString("X8");
                    }
                    return null;
                }
                IShellItem item = null;
                try
                {
                    dlg.GetResult(out item);
                    if (item == null) return null;
                    string path;
                    item.GetDisplayName(SIGDN_FILESYSPATH, out path);
                    return string.IsNullOrEmpty(path) ? null : path.Trim();
                }
                finally { ReleaseCom(item); }
            }
            finally { ReleaseCom(dlg); }
        }


        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hWnd, StringBuilder buf, int max);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint coInit);
        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const int SW_SHOWNORMAL = 1;
        private const uint COINIT_APARTMENTTHREADED = 0x2;
    }
}
