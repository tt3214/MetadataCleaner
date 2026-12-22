using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MetadataCleaner.Core
{
    /// <summary>PNG: removes the text, EXIF and time-stamp chunks. Every other chunk is copied unchanged, CRC included.</summary>
    public static class PngTool
    {
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        private struct Chunk { public int Start; public int DataStart; public int Length; public string Type; public int End => DataStart + Length + 4; }

        public static bool LooksLikePng(byte[] d)
        {
            if (d == null || d.Length < 8) return false;
            for (var i = 0; i < 8; i++) if (d[i] != Signature[i]) return false;
            return true;
        }

        private static List<Chunk> Split(byte[] d, out int endOfPng)
        {
            if (!LooksLikePng(d)) throw new InvalidDataException("This is not a PNG picture.");
            var list = new List<Chunk>();
            var p = 8;
            endOfPng = -1;
            while (p < d.Length)
            {
                if (d.Length - p < 12) throw new InvalidDataException("The file is damaged or cut short.");
                long len = (long)d[p] << 24 | (long)d[p + 1] << 16 | (long)d[p + 2] << 8 | d[p + 3];
                if (len > int.MaxValue || p + 12L + len > d.Length) throw new InvalidDataException("The file is damaged or cut short (a section runs past the end).");
                var type = Encoding.ASCII.GetString(d, p + 4, 4);
                foreach (var ch in type) if (!((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z'))) throw new InvalidDataException("The file is damaged (invalid section name).");
                var c = new Chunk { Start = p, DataStart = p + 8, Length = (int)len, Type = type };
                if (list.Count == 0 && (type != "IHDR" || len != 13)) throw new InvalidDataException("The file is damaged (no picture header).");
                list.Add(c);
                p = c.End;
                if (type == "IEND") { endOfPng = p; return list; }
            }
            throw new InvalidDataException("The file is damaged or cut short (no end of picture found).");
        }

        private static bool IsRemoved(string type) =>
            type == "tEXt" || type == "iTXt" || type == "zTXt" || type == "eXIf" || type == "tIME";

        public static void Inspect(byte[] d, InspectResult r)
        {
            List<Chunk> chunks; int end;
            try { chunks = Split(d, out end); }
            catch (InvalidDataException ex) { r.Problem = ex.Message; return; }
            var exifSeen = false;
            foreach (var c in chunks)
            {
                switch (c.Type)
                {
                    case "tEXt": Text(d, c, r, false); break;
                    case "zTXt": Text(d, c, r, true); break;
                    case "iTXt": International(d, c, r); break;
                    case "tIME":
                        if (c.Length == 7)
                            r.Findings.Add(new Finding(FindingKind.Date, "Last changed", string.Format("{0:D4}-{1:D2}-{2:D2} {3:D2}:{4:D2}:{5:D2} UTC", d[c.DataStart] << 8 | d[c.DataStart + 1], d[c.DataStart + 2], d[c.DataStart + 3], d[c.DataStart + 4], d[c.DataStart + 5], d[c.DataStart + 6])));
                        break;
                    case "eXIf":
                        if (exifSeen) break;
                        exifSeen = true;
                        var start = c.DataStart; var len = c.Length;
                        if (len > 6 && d[start] == 'E' && d[start + 1] == 'x') { start += 6; len -= 6; }
                        var tmp = new List<Finding>();
                        if (ExifReader.TryRead(d, start, len, tmp, out var o)) { r.Findings.AddRange(tmp); r.Orientation = o; }
                        else r.Findings.Add(new Finding(FindingKind.Other, "EXIF block", "Present but could not be read. It will still be removed."));
                        break;
                    case "iCCP": r.Notes.Add("Colour profile: present, and kept so the colours do not change."); break;
                }
            }
            if (end < d.Length)
                r.Findings.Add(new Finding(FindingKind.Other, "Extra data after the picture", (d.Length - end).ToString("N0") + " bytes follow the end of the picture."));
        }

        private static string Latin1(byte[] d, int off, int len)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < len && sb.Length < 200; i++) sb.Append(d[off + i] < 32 || d[off + i] == 127 ? ' ' : (char)d[off + i]);
            return sb.ToString().Trim();
        }

        private static int IndexOfZero(byte[] d, int off, int end)
        {
            for (var i = off; i < end; i++) if (d[i] == 0) return i;
            return -1;
        }

        private static void Text(byte[] d, Chunk c, InspectResult r, bool compressed)
        {
            var end = c.DataStart + c.Length;
            var z = IndexOfZero(d, c.DataStart, end);
            if (z < 0 || z == c.DataStart) { r.Findings.Add(new Finding(FindingKind.Text, "Text note", "Present.")); return; }
            var key = Latin1(d, c.DataStart, Math.Min(z - c.DataStart, 79));
            AddText(r, key, compressed ? "(compressed text)" : Latin1(d, z + 1, end - z - 1));
        }

        private static void International(byte[] d, Chunk c, InspectResult r)
        {
            var end = c.DataStart + c.Length;
            var z = IndexOfZero(d, c.DataStart, end);
            if (z < 0 || z == c.DataStart || z + 3 > end) { r.Findings.Add(new Finding(FindingKind.Text, "Text note", "Present.")); return; }
            var key = Latin1(d, c.DataStart, Math.Min(z - c.DataStart, 79));
            var compressed = d[z + 1] == 1;
            if (key == "XML:com.adobe.xmp")
            {
                r.Findings.Add(new Finding(FindingKind.Other, "XMP metadata", "Present. XMP can hold the author, editing history and place names."));
                return;
            }
            // skip language tag and translated keyword (both zero-terminated), then the text (UTF-8)
            var p = z + 3;
            var z2 = IndexOfZero(d, p, end); if (z2 < 0) { AddText(r, key, "Present."); return; }
            var z3 = IndexOfZero(d, z2 + 1, end); if (z3 < 0) { AddText(r, key, "Present."); return; }
            if (compressed) { AddText(r, key, "(compressed text)"); return; }
            var n = Math.Min(end - z3 - 1, 400);
            var s = Encoding.UTF8.GetString(d, z3 + 1, n).Replace('\r', ' ').Replace('\n', ' ').Replace('\0', ' ').Trim();
            if (s.Length > 200) s = s.Substring(0, 200);
            AddText(r, key, s);
        }

        private static void AddText(InspectResult r, string key, string value)
        {
            var k = key.ToLowerInvariant();
            FindingKind kind = FindingKind.Text;
            if (k == "author" || k == "copyright" || k == "artist" || k == "creator") kind = FindingKind.Person;
            else if (k == "software" || k == "source") kind = FindingKind.Software;
            else if (k.Contains("time") || k.Contains("date")) kind = FindingKind.Date;
            r.Findings.Add(new Finding(kind, "PNG text: " + key, value.Length == 0 ? "(empty)" : value));
        }

        /// <summary>Returns the PNG without text, EXIF and time chunks. Throws InvalidDataException for damaged files.</summary>
        public static byte[] Clean(byte[] d, CleanOptions o, List<string> notes)
        {
            var chunks = Split(d, out var end);
            var ms = new MemoryStream(d.Length);
            ms.Write(Signature, 0, 8);
            foreach (var c in chunks)
                if (!IsRemoved(c.Type)) ms.Write(d, c.Start, c.End - c.Start);
            if (end < d.Length) notes.Add("Removed " + (d.Length - end).ToString("N0") + " bytes of extra data stored after the end of the picture.");
            return ms.ToArray();
        }
    }
}
