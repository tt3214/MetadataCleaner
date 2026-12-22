using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Microsoft.VisualBasic.FileIO;

namespace MetadataCleaner.Core
{
    /// <summary>Sends a file to the Recycle Bin. A separate type so tests can use a stand-in and never touch the real bin.</summary>
    public interface IRecycler
    {
        /// <summary>False when the file's drive has no Recycle Bin (network and removable drives), where deleting would be permanent.</summary>
        bool CanRecycle(string path);
        void Recycle(string path);
    }

    public sealed class WindowsRecycler : IRecycler
    {
        public bool CanRecycle(string path)
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\")) return false;
                return new DriveInfo(root).DriveType == DriveType.Fixed;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException) { return false; }
        }

        public void Recycle(string path) =>
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
    }

    public static class CleanService
    {
        /// <summary>
        /// Cleans one file. Writes to a temporary file first, checks it, and only then puts it in place.
        /// Never overwrites an existing file; with ReplaceOriginal the original goes to the Recycle Bin first.
        /// </summary>
        public static FileOutcome Clean(InspectResult before, OutputMode mode, string folder, CleanOptions options, IRecycler recycler)
        {
            var o = new FileOutcome();
            if (!before.Supported) { o.Status = OutcomeStatus.Skipped; o.Message = before.Problem ?? "Not supported."; return o; }
            string temp = null;
            try
            {
                var src = before.Path;
                string dir;
                if (mode == OutputMode.Folder)
                {
                    if (string.IsNullOrWhiteSpace(folder)) { o.Status = OutcomeStatus.Failed; o.Message = "No output folder was chosen."; return o; }
                    dir = Path.GetFullPath(folder);
                    Directory.CreateDirectory(dir);
                }
                else dir = Path.GetDirectoryName(Path.GetFullPath(src));
                if (mode == OutputMode.ReplaceOriginal && !recycler.CanRecycle(src))
                {
                    o.Status = OutcomeStatus.Failed;
                    o.Message = "This drive has no Recycle Bin, so the original would be deleted for good. Save a copy instead.";
                    return o;
                }

                var ext = Path.GetExtension(src);
                temp = Path.Combine(dir, "~wuh-" + Guid.NewGuid().ToString("N") + ext);
                var changed = WriteCleaned(src, before.Kind, temp, options, o.Notes);
                if (!changed)
                {
                    o.Status = OutcomeStatus.AlreadyClean;
                    o.Message = "Nothing to remove. The file was left as it is.";
                    return o;
                }

                var after = Inspector.Inspect(temp);
                if (after.Problem != null) { o.Status = OutcomeStatus.Failed; o.Message = "The cleaned file did not pass the check (" + after.Problem + "). Nothing was changed."; return o; }
                if (before.Kind != FileKind.Office)
                {
                    var check = DecodeCheck(src, temp);
                    if (check != null) { o.Status = OutcomeStatus.Failed; o.Message = check + " Nothing was changed."; return o; }
                    if (DecodeSize(src) == null) o.Notes.Add("This picture could not be opened by Windows' image decoder before cleaning either, so the decoding check was skipped.");
                    else o.Notes.Add("Checked: the cleaned picture opens correctly and has the same size.");
                }
                else o.Notes.Add("Checked: the cleaned file opens as a valid Office file.");

                var written = File.GetLastWriteTimeUtc(src);
                string final;
                if (mode == OutputMode.ReplaceOriginal)
                {
                    File.SetLastWriteTimeUtc(temp, written);
                    recycler.Recycle(src);
                    try { File.Move(temp, src); final = src; }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        final = MoveToFree(temp, dir, Path.GetFileNameWithoutExtension(src), ext, false);
                        o.Notes.Add("The original is in the Recycle Bin. The cleaned copy could not take its place, so it was saved as " + Path.GetFileName(final) + ".");
                    }
                }
                else
                {
                    File.SetLastWriteTimeUtc(temp, written);
                    final = MoveToFree(temp, dir, Path.GetFileNameWithoutExtension(src), ext, mode == OutputMode.Folder);
                }
                temp = null;

                o.OutputPath = final;
                o.After = Inspector.Inspect(final);
                var gone = before.Findings.Select(f => f.Kind).Distinct().Where(k => !after.Findings.Any(f => f.Kind == k)).ToList();
                o.Removed = InspectResult.KindsText(gone);
                o.StillPresent = after.Summary();
                o.Status = OutcomeStatus.Cleaned;
                o.Message = mode == OutputMode.ReplaceOriginal ? "Cleaned. The original is in the Recycle Bin." : "Saved as " + Path.GetFileName(final);
                return o;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is OperationCanceledException || ex is OutOfMemoryException || ex is NotSupportedException || ex is ArgumentException)
            {
                o.Status = OutcomeStatus.Failed;
                o.Message = ex is InvalidDataException ? ex.Message + " Nothing was changed."
                    : ex is OutOfMemoryException ? "Not enough memory for this file. Nothing was changed."
                    : "The file could not be cleaned (it may be open in another program, or the folder is read-only). Nothing was changed.";
                return o;
            }
            finally
            {
                if (temp != null) { try { File.Delete(temp); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } }
            }
        }

        /// <summary>Writes the cleaned file to <paramref name="temp"/>. Returns false when there was nothing to remove.</summary>
        private static bool WriteCleaned(string src, FileKind kind, string temp, CleanOptions o, List<string> notes)
        {
            if (kind == FileKind.Office)
            {
                bool changed;
                using (var fin = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var fout = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    changed = OfficeTool.Clean(fin, fout, o, notes);
                return changed;
            }
            var data = File.ReadAllBytes(src);
            var cleaned = kind == FileKind.Jpeg ? JpegTool.Clean(data, o, notes) : PngTool.Clean(data, o, notes);
            if (cleaned.Length == data.Length && cleaned.SequenceEqual(data)) { notes.Clear(); return false; }
            using (var fout = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fout.Write(cleaned, 0, cleaned.Length);
            return true;
        }

        private static Size? DecodeSize(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var img = Image.FromStream(fs, false, true))
                    return img.Size;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is OutOfMemoryException || ex is IOException || ex is System.Runtime.InteropServices.ExternalException) { return null; }
        }

        /// <summary>Null when the cleaned picture loads and has the same size as the original; otherwise the problem.</summary>
        private static string DecodeCheck(string original, string cleaned)
        {
            var before = DecodeSize(original);
            var after = DecodeSize(cleaned);
            if (before == null) return after == null ? "The cleaned picture could not be opened." : null;
            if (after == null) return "The cleaned picture could not be opened by the Windows image decoder.";
            if (before.Value != after.Value) return "The cleaned picture has a different size than the original.";
            return null;
        }

        /// <summary>
        /// Moves <paramref name="temp"/> to a name that is not used yet, never overwriting. With plainFirst the plain
        /// name is tried first ("a.jpg"), then "a (clean).jpg", "a (clean 2).jpg"; without it, the plain name is never used.
        /// </summary>
        private static string MoveToFree(string temp, string dir, string baseName, string ext, bool plainFirst)
        {
            for (var i = 0; i < 200; i++)
            {
                var n = plainFirst ? i : i + 1;
                var name = baseName + (n == 0 ? "" : n == 1 ? " (clean)" : " (clean " + n + ")") + ext;
                var target = Path.Combine(dir, name);
                if (File.Exists(target) || Directory.Exists(target)) continue;
                try { File.Move(temp, target); return target; }
                catch (IOException) when (File.Exists(target)) { }
            }
            throw new IOException("No free file name.");
        }
    }
}