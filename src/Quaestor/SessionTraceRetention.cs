using System;
using System.IO;
using System.Linq;

namespace VagrusQuaestor;

internal static class SessionTraceRetention
{
    internal static int Trim(string directory, long budget)
    {
        var sessions = new DirectoryInfo(directory).EnumerateFiles("*.jsonl")
            .Where(file => Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out _))
            .OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.Name, StringComparer.Ordinal).ToList();
        long bytes = sessions.Sum(file => file.Length);
        int removed = 0;
        foreach (var file in sessions)
        {
            if (bytes <= budget) break;
            try
            {
                // Open writers hold a shared-read handle. A closed file also needs to allow our exclusive open.
                long length;
                using (var closed = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Delete))
                {
                    length = closed.Length;
                    File.Delete(file.FullName);
                }
                bytes -= length;
                removed++;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }
}
