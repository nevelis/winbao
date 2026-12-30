using System.Buffers;
using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace WinBao;

/// <summary>
/// Walks a folder tree and builds the Node tree. Junctions and symbolic links are not
/// followed, and on NTFS a file with several hard links is counted once.
/// </summary>
public sealed class Scanner
{
    public long Files, Dirs, Bytes, Errors;
    public volatile string Current = "";

    readonly string rootPath;
    readonly HashSet<string> excluded;
    readonly CancellationToken ct;
    readonly bool dedup;
    readonly HashSet<long>[] seen = new HashSet<long>[64];
    readonly long cluster;
    readonly ParallelOptions parallel = new() { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) };

    const int Ok = 0, Failed = 1, Unsupported = 2;

    public Scanner(string root, IEnumerable<string> excludedPaths, CancellationToken token)
    {
        rootPath = root;
        ct = token;
        excluded = new HashSet<string>(excludedPaths.Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
        excluded.Remove(root.TrimEnd('\\'));
        cluster = Native.ClusterSize(root);
        try
        {
            string? pr = Path.GetPathRoot(root);
            dedup = pr != null && !pr.StartsWith(@"\\") &&
                    string.Equals(new DriveInfo(pr).DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch { dedup = false; }
        for (int i = 0; i < seen.Length; i++) seen[i] = new HashSet<long>();
        Root = new Node { Name = root, Flags = NodeFlags.Dir };
    }

    /// <summary>
    /// The tree being built. It can be read while the scan runs: a folder's Children array is
    /// published once the folder has been listed, and totals grow as deeper folders are read.
    /// </summary>
    public Node Root { get; private set; } = null!;

    public Node Scan()
    {
        Node root = Root;
        try { root.MTime = Directory.GetLastWriteTimeUtc(rootPath).ToFileTimeUtc(); } catch { }
        ScanDir(root, rootPath, 0);
        ct.ThrowIfCancellationRequested();
        return root;
    }

    static string Combine(string path, string name) =>
        path.EndsWith('\\') ? path + name : path + "\\" + name;

    void ScanDir(Node node, string path, int depth)
    {
        if (ct.IsCancellationRequested) { node.Children = Array.Empty<Node>(); return; }
        Current = path;

        var kids = new List<Node>();
        List<Node>? subdirs = null;
        int status = EnumerateFast(node, path, kids, ref subdirs);
        if (status == Unsupported)
        {
            kids.Clear();
            subdirs = null;
            status = EnumerateSlow(node, path, kids, ref subdirs);
        }
        if (status == Failed)
        {
            node.Flags |= NodeFlags.Error;
            Interlocked.Increment(ref Errors);
        }

        // Publish this folder's entries straight away so the UI can show them while the scan runs.
        // Subfolders are still empty here, so their sizes are stable while sorting.
        Node[] arr = kids.ToArray();
        Array.Sort(arr, Node.BySizeDesc);
        node.Children = arr;

        long alloc = 0, apparent = 0;
        foreach (Node k in kids)
        {
            alloc += k.Alloc;
            apparent += k.Apparent;
        }
        // Add this folder's own files to it and to every ancestor.
        for (Node? a = node; a != null; a = a.Parent)
        {
            Interlocked.Add(ref a.Alloc, alloc);
            Interlocked.Add(ref a.Apparent, apparent);
            Interlocked.Add(ref a.Elements, arr.Length);
        }
        Interlocked.Add(ref Files, kids.Count - (subdirs?.Count ?? 0));
        Interlocked.Add(ref Bytes, Node.UseApparent ? apparent : alloc);
        Interlocked.Increment(ref Dirs);

        if (subdirs == null) goto done;

        if (depth < 5 && subdirs.Count > 1)
            Parallel.ForEach(subdirs, parallel, d => ScanDir(d, Combine(path, d.Name), depth + 1));
        else
            foreach (Node d in subdirs) ScanDir(d, Combine(path, d.Name), depth + 1);

        // Everything below is final now: put the children in their definitive order.
        // A sorted copy replaces the array so that a reader never sees it half sorted.
        var sorted = (Node[])arr.Clone();
        Array.Sort(sorted, Node.BySizeDesc);
        node.Children = sorted;

    done:
        long mtime = node.MTime;
        foreach (Node k in kids)
            if (k.MTime > mtime) mtime = k.MTime;
        node.MTime = mtime;
    }

    void AddEntry(Node parent, string path, string name, uint attr, uint reparseTag, long eof, long alloc,
        long mtime, long fileId, bool haveTag, List<Node> kids, ref List<Node>? subdirs)
    {
        const uint Directory = 0x10, ReparsePoint = 0x400, NameSurrogate = 0x20000000;
        if ((attr & Directory) != 0)
        {
            // Junctions and directory symlinks point somewhere else: never follow them.
            if ((attr & ReparsePoint) != 0 && (!haveTag || (reparseTag & NameSurrogate) != 0)) return;
            if (excluded.Count > 0 && excluded.Contains(Combine(path, name))) return;
            var d = new Node { Name = name, Parent = parent, Flags = NodeFlags.Dir, MTime = mtime };
            kids.Add(d);
            (subdirs ??= new List<Node>()).Add(d);
        }
        else
        {
            if (dedup && fileId != 0)
            {
                HashSet<long> set = seen[(int)((ulong)fileId % 64)];
                lock (set)
                    if (!set.Add(fileId)) return;
            }
            kids.Add(new Node { Name = name, Parent = parent, Alloc = alloc, Apparent = eof, MTime = mtime });
        }
    }

    unsafe int EnumerateFast(Node node, string path, List<Node> kids, ref List<Node>? subdirs)
    {
        const uint FILE_LIST_DIRECTORY = 1, ShareAll = 7, OPEN_EXISTING = 3, FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        const int FileIdBothDirectoryInfo = 10;
        using var h = Native.CreateFileW(Native.Extended(path), FILE_LIST_DIRECTORY, ShareAll, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (h.IsInvalid) return Failed;

        byte[] buf = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            fixed (byte* p = buf)
            {
                bool first = true;
                while (true)
                {
                    if (!Native.GetFileInformationByHandleEx(h, FileIdBothDirectoryInfo, p, (uint)buf.Length))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 18 /* NO_MORE_FILES */ || err == 2 /* FILE_NOT_FOUND */) break;
                        if (first && (err == 1 || err == 50 || err == 87)) return Unsupported;
                        return first ? Failed : Ok;
                    }
                    first = false;
                    byte* e = p;
                    while (true)
                    {
                        uint next = *(uint*)e;
                        long mtime = *(long*)(e + 24);
                        long eof = *(long*)(e + 40);
                        long alloc = *(long*)(e + 48);
                        uint attr = *(uint*)(e + 56);
                        int nameLen = *(int*)(e + 60) / 2;
                        uint tag = *(uint*)(e + 64);
                        long id = *(long*)(e + 96);
                        char* name = (char*)(e + 104);
                        bool dot = (nameLen == 1 && name[0] == '.') || (nameLen == 2 && name[0] == '.' && name[1] == '.');
                        if (!dot)
                            AddEntry(node, path, new string(name, 0, nameLen), attr, tag, eof, alloc, mtime, id, true, kids, ref subdirs);
                        if (next == 0) break;
                        e += next;
                    }
                    if (ct.IsCancellationRequested) break;
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
        return Ok;
    }

    readonly record struct SlowEntry(string Name, uint Attr, long Length, long MTime);

    /// <summary>Fallback for file systems that do not support the fast directory query.</summary>
    int EnumerateSlow(Node node, string path, List<Node> kids, ref List<Node>? subdirs)
    {
        try
        {
            var opts = new EnumerationOptions
            {
                AttributesToSkip = 0,
                IgnoreInaccessible = false,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false,
            };
            var en = new FileSystemEnumerable<SlowEntry>(path,
                (ref FileSystemEntry e) => new SlowEntry(e.FileName.ToString(), (uint)e.Attributes, e.Length,
                    e.LastWriteTimeUtc.UtcDateTime.ToFileTimeUtc()), opts);
            foreach (SlowEntry e in en)
            {
                long alloc = (e.Length + cluster - 1) / cluster * cluster;
                AddEntry(node, path, e.Name, e.Attr, 0, e.Length, alloc, e.MTime, 0, false, kids, ref subdirs);
                if (ct.IsCancellationRequested) break;
            }
            return Ok;
        }
        catch { return Failed; }
    }
}
