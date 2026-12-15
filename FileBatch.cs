#nullable enable

using System;
using System.Collections.Generic;
using System.IO;

namespace SilverpineMods.QOLNPCSelector;

// Keep all staging files beside their targets, outside the *.silc / *.json scans.
// Only publish after every transformation and temporary write has succeeded.
internal sealed class FileBatch : IDisposable
{
    private sealed class Change
    {
        internal readonly string Target, Temp, Backup;
        internal readonly (long size, DateTime written)? Original;

        internal Change(string target)
        {
            Target = target;
            string prefix = Path.Combine(Path.GetDirectoryName(target)!, ".qol-" + Guid.NewGuid().ToString("N"));
            Temp = prefix + ".tmp";
            Backup = prefix + ".bak";
            Original = Stamp();
        }

        internal (long, DateTime)? Stamp()
        {
            var info = new FileInfo(Target);
            return info.Exists ? (info.Length, info.LastWriteTimeUtc) : null;
        }
    }

    private readonly List<Change> changes = new();
    private readonly Action<string> warn;

    internal FileBatch(Action<string> warn) => this.warn = warn;

    internal void Stage(string path, Func<byte[], byte[]> transform)
    {
        var change = new Change(path);
        if (change.Original == null)
            throw new FileNotFoundException("Missing definition. Refresh the list before retrying: " + path);
        byte[] original = File.ReadAllBytes(path);
        byte[] updated = transform(original);
        if (!ReferenceEquals(original, updated)) WriteTemp(change, updated);
    }

    internal void Export(string path, byte[] contents) => WriteTemp(new Change(path), contents);

    private void WriteTemp(Change change, byte[] contents)
    {
        using var stream = new FileStream(change.Temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        changes.Add(change);
        stream.Write(contents, 0, contents.Length);
    }

    internal void Commit()
    {
        int committed = 0;
        try
        {
            foreach (var change in changes)
            {
                if (change.Original != change.Stamp())
                    throw new IOException("File changed during update: " + change.Target);
                if (change.Original.HasValue)
                    File.Replace(change.Temp, change.Target, change.Backup);
                else
                    File.Move(change.Temp, change.Target);
                committed++;
            }
        }
        catch (Exception failure)
        {
            var errors = new List<string>();
            while (committed > 0)
            {
                var change = changes[--committed];
                try
                {
                    if (change.Original.HasValue)
                        File.Replace(change.Backup, change.Target, null);
                    else
                        File.Delete(change.Target);
                }
                catch (Exception rollback)
                {
                    errors.Add(change.Target + " (backup " + change.Backup + "): " + rollback.Message);
                }
            }
            if (errors.Count > 0)
                throw new IOException("Rollback incomplete. Check " + string.Join(", ", errors), failure);
            throw;
        }
        foreach (var change in changes)
            if (change.Original.HasValue) Clean(change.Backup);
        changes.Clear();
    }

    public void Dispose()
    {
        foreach (var change in changes) Clean(change.Temp);
    }

    private void Clean(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) { warn("Could not remove temporary file " + path + ": " + ex.Message); }
    }
}
