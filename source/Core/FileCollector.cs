using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MetadataCleaner.Core
{
    public sealed class CollectResult
    {
        public readonly List<string> Files = new List<string>();
        public int IgnoredInFolders;
        public bool Truncated;
    }

    public static class FileCollector
    {
        public const int MaxFiles = 3000;

        /// <summary>
        /// Files you drop are all listed (unsupported ones are marked). For a folder, only supported files are listed,
        /// including those in sub-folders; files that are already "(clean)" copies and other types are ignored and counted.
        /// </summary>
        public static CollectResult Collect(IEnumerable<string> paths)
        {
            var res = new CollectResult();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in paths ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                try
                {
                    if (Directory.Exists(p)) AddFolder(p, res, seen);
                    else if (File.Exists(p)) Add(p, res, seen);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { }
                if (res.Truncated) break;
            }
            return res;
        }

        private static void Add(string file, CollectResult res, HashSet<string> seen)
        {
            if (res.Files.Count >= MaxFiles) { res.Truncated = true; return; }
            if (seen.Add(Path.GetFullPath(file))) res.Files.Add(Path.GetFullPath(file));
        }

        private static void AddFolder(string folder, CollectResult res, HashSet<string> seen)
        {
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0 && !res.Truncated)
            {
                var dir = stack.Pop();
                string[] files, subs;
                try
                {
                    files = Directory.GetFiles(dir);
                    subs = Directory.GetDirectories(dir);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { continue; }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                {
                    var supported = Inspector.KindByExtension(f) != FileKind.Unsupported;
                    var isCopy = Path.GetFileNameWithoutExtension(f).EndsWith(" (clean)", StringComparison.OrdinalIgnoreCase);
                    FileAttributes a;
                    try { a = File.GetAttributes(f); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { continue; }
                    if (!supported || isCopy || (a & FileAttributes.Hidden) != 0 || (a & FileAttributes.System) != 0) { res.IgnoredInFolders++; continue; }
                    Add(f, res, seen);
                    if (res.Truncated) return;
                }
                foreach (var s in subs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { continue; }
                    stack.Push(s);
                }
            }
        }
    }
}
