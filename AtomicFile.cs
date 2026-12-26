using System.IO;

namespace Scribo;

internal static class AtomicFile
{
    // Keep the previous file intact until encoding and flushing have both succeeded.
    public static void Write(string path, Action<Stream> write, bool overwrite = true)
    {
        string target = Path.GetFullPath(path);
        string temp = Path.Combine(Path.GetDirectoryName(target)!, Path.GetRandomFileName());
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}
