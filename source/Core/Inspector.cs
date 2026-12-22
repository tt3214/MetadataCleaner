using System;
using System.Collections.Generic;
using System.IO;

namespace MetadataCleaner.Core
{
    public static class Inspector
    {
        /// <summary>Pictures are read into memory; larger files are refused with a clear message.</summary>
        public const long MaxImageBytes = 400L * 1024 * 1024;
        public const long MaxOfficeBytes = 4L * 1024 * 1024 * 1024;

        public static FileKind KindByExtension(string path)
        {
            var e = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            if (e == ".jpg" || e == ".jpeg" || e == ".jpe" || e == ".jfif") return FileKind.Jpeg;
            if (e == ".png") return FileKind.Png;
            if (OfficeTool.IsOfficeExtension(e)) return FileKind.Office;
            return FileKind.Unsupported;
        }

        /// <summary>Reads the file and lists the metadata in it. Never throws for bad files: the reason is in Problem.</summary>
        public static InspectResult Inspect(string path)
        {
            var r = new InspectResult { Path = path, Name = Path.GetFileName(path), Kind = KindByExtension(path) };
            if (r.Kind == FileKind.Unsupported) { r.Problem = "Not supported (only JPEG, PNG, .docx, .xlsx and .pptx)."; return r; }
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) { r.Problem = "The file was not found."; return r; }
                r.Size = fi.Length;
                if (fi.Length == 0) { r.Problem = "The file is empty."; return r; }
                if (r.Kind == FileKind.Office)
                {
                    if (fi.Length > MaxOfficeBytes) { r.Problem = "The file is too large."; return r; }
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                        OfficeTool.Inspect(fs, r);
                    return r;
                }
                if (fi.Length > MaxImageBytes) { r.Problem = "The picture is larger than 400 MB, which is too large for this tool."; return r; }
                var data = File.ReadAllBytes(path);
                InspectBytes(data, r);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                r.Problem = ex is InvalidDataException ? ex.Message : "The file could not be read. It may be open in another program, or you may not have permission.";
            }
            return r;
        }

        public static void InspectBytes(byte[] data, InspectResult r)
        {
            if (r.Kind == FileKind.Jpeg)
            {
                if (!JpegTool.LooksLikeJpeg(data)) { r.Problem = "This file is named like a JPEG but is not one."; return; }
                JpegTool.Inspect(data, r);
            }
            else if (r.Kind == FileKind.Png)
            {
                if (!PngTool.LooksLikePng(data)) { r.Problem = "This file is named like a PNG but is not one."; return; }
                PngTool.Inspect(data, r);
            }
        }
    }
}
