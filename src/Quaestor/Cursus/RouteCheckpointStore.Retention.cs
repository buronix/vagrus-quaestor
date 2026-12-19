using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VagrusQuaestor;

internal sealed partial class RouteCheckpointStore
{
    private static readonly TimeSpan OrphanGrace = TimeSpan.FromDays(30);
    private string Orphans => Path.Combine(directory, "orphans");
    private readonly record struct NativeSave(string Path, long Bytes, DateTime Modified);
    internal readonly record struct Reconciliation(int Native, int Archived, int Restored, int Expired);

    /**
        <summary>Reconciles sidecar checkpoints against existing native saves, retaining recoverable entries during the archive period.</summary>
    */
    internal Reconciliation? Reconcile(string dataDirectory, DateTime now)
    {
        var before = ReadNativeInventory(dataDirectory);
        if (before == null) return null;
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var save in before) hashes.Add(FingerprintFile(save.Path));
        if (ReadNativeInventory(dataDirectory) is not { } after || !before.SequenceEqual(after)) return null;

        lock (gate)
        {
            int archived = 0, restored = 0, expired = 0;
            foreach (string orphan in CheckpointFiles(Orphans))
            {
                string path = Path.Combine(directory, Path.GetFileName(orphan));
                if (hashes.Contains(Path.GetFileNameWithoutExtension(orphan)))
                {
                    if (!File.Exists(path))
                    {
                        File.Move(orphan, path);
                        restored++;
                    }
                    else if (IsReadableCheckpoint(path)) File.Delete(orphan);
                }
                else if (before.Length > 0 && now - File.GetLastWriteTimeUtc(orphan) >= OrphanGrace)
                {
                    File.Delete(orphan);
                    expired++;
                }
            }
            foreach (string path in CheckpointFiles(directory))
            {
                if (hashes.Contains(Path.GetFileNameWithoutExtension(path))) continue;
                Directory.CreateDirectory(Orphans);
                string orphan = Path.Combine(Orphans, Path.GetFileName(path));
                if (File.Exists(orphan)) continue;
                // Date the start of the grace period rather than using the age of the route itself.
                File.SetLastWriteTimeUtc(path, now);
                File.Move(path, orphan);
                archived++;
            }
            return new Reconciliation(before.Length, archived, restored, expired);
        }
    }

    /**
        <summary>Reads the native save inventory for fingerprint reconciliation without changing campaign files.</summary>
    */
    private static NativeSave[] ReadNativeInventory(string dataDirectory)
    {
        if (!Directory.Exists(dataDirectory)) return null;
        var roots = Directory.GetDirectories(dataDirectory, "SaveGame", SearchOption.AllDirectories);
        if (roots.Length == 0) return null;
        var files = new List<NativeSave>();
        foreach (string root in roots)
            foreach (var file in new DirectoryInfo(root).EnumerateFiles())
                files.Add(new NativeSave(file.FullName, file.Length, file.LastWriteTimeUtc));
        return files.OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<string> CheckpointFiles(string folder) => Directory.Exists(folder)
        ? Directory.GetFiles(folder, "*.json").Where(file => IsFingerprint(Path.GetFileNameWithoutExtension(file)) &&
            IsReadableCheckpoint(file)) : Array.Empty<string>();

    private static bool IsReadableCheckpoint(string path)
    {
        try { return ReadFile(path) != null; }
        catch (InvalidDataException) { return false; }
        catch (JsonException) { return false; }
    }
}
