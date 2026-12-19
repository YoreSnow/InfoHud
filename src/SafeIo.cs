using System;
using System.IO;
using System.Text;

namespace InfoHud
{
    /// <summary>原子写文件。</summary>
    internal static class SafeIo
    {
        /// <summary>UTF-8 无 BOM。</summary>
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        internal static void WriteAllText(string path, string contents)
        {
            string tmp = path + ".tmp";
            try
            {
                using (FileStream stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(stream, Utf8NoBom))
                {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(true);
                }
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, null);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Copy(tmp, path, true);
                        try { File.Delete(tmp); } catch { }
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }
    }
}
