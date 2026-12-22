using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MetadataCleaner.Core
{
    /// <summary>
    /// JPEG: reads metadata segments and rewrites the byte stream without them. The compressed picture
    /// data, tables and every other segment are copied byte for byte. Nothing is decoded or re-encoded.
    /// </summary>
    public static class JpegTool
    {
        private static readonly byte[] Exif = Encoding.ASCII.GetBytes("Exif\0\0");
        private static readonly byte[] Xmp = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
        private static readonly byte[] XmpExt = Encoding.ASCII.GetBytes("http://ns.adobe.com/xmp/extension/\0");
        private static readonly byte[] Photoshop = Encoding.ASCII.GetBytes("Photoshop 3.0\0");
        private static readonly byte[] Icc = Encoding.ASCII.GetBytes("ICC_PROFILE\0");

        /// <summary>One piece of the file: a marker segment, the scan data after SOS, or the trailing bytes.</summary>
        private sealed class Piece
        {
            public int Start, Length;   // whole piece including marker and length bytes
            public int Marker;          // 0xD8, 0xE1... or -1 for scan data / trailing data
            public int PayloadStart, PayloadLength;
            public bool Trailing;
        }

        public static bool LooksLikeJpeg(byte[] d) => d != null && d.Length >= 4 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF;

        /// <summary>Splits the file into pieces. Throws InvalidDataException when it is damaged or cut short.</summary>
        private static List<Piece> Split(byte[] d)
        {
            var pieces = new List<Piece>();
            if (!LooksLikeJpeg(d)) throw new InvalidDataException("This is not a JPEG picture.");
            pieces.Add(new Piece { Start = 0, Length = 2, Marker = 0xD8 });
            var p = 2;
            var sawScan = false;
            while (true)
            {
                // find the next marker
                while (p < d.Length && d[p] != 0xFF) p++;
                if (p >= d.Length) throw new InvalidDataException("The file is damaged or cut short (no end of picture found).");
                var markerStart = p;
                while (p < d.Length && d[p] == 0xFF) p++; // fill bytes
                if (p >= d.Length) throw new InvalidDataException("The file is damaged or cut short.");
                var m = d[p++];
                if (m == 0xD9)
                {
                    if (!sawScan) throw new InvalidDataException("The file has no picture data.");
                    pieces.Add(new Piece { Start = markerStart, Length = p - markerStart, Marker = 0xD9 });
                    if (p < d.Length) pieces.Add(new Piece { Start = p, Length = d.Length - p, Marker = -1, Trailing = true });
                    return pieces;
                }
                if (m == 0x00 || m == 0x01 || (m >= 0xD0 && m <= 0xD8))
                {
                    // standalone markers: only valid between scans in unusual files; copy them as they are
                    pieces.Add(new Piece { Start = markerStart, Length = p - markerStart, Marker = m });
                    continue;
                }
                if (p + 2 > d.Length) throw new InvalidDataException("The file is damaged or cut short.");
                int len = d[p] << 8 | d[p + 1];
                if (len < 2 || p + len > d.Length) throw new InvalidDataException("The file is damaged or cut short (a section runs past the end).");
                var seg = new Piece { Start = markerStart, Length = p + len - markerStart, Marker = m, PayloadStart = p + 2, PayloadLength = len - 2 };
                pieces.Add(seg);
                p += len;
                if (m == 0xDA)
                {
                    sawScan = true;
                    // entropy-coded data: runs until a marker that is not a stuffed 0xFF00 or a restart marker
                    var s = p;
                    while (true)
                    {
                        var ff = Array.IndexOf(d, (byte)0xFF, p);
                        if (ff < 0 || ff + 1 >= d.Length) throw new InvalidDataException("The file is damaged or cut short (picture data has no end).");
                        var nb = d[ff + 1];
                        if (nb == 0x00 || (nb >= 0xD0 && nb <= 0xD7)) { p = ff + 2; continue; }
                        if (nb == 0xFF) { p = ff + 1; continue; }
                        p = ff;
                        break;
                    }
                    pieces.Add(new Piece { Start = s, Length = p - s, Marker = -1 });
                }
            }
        }

        private static bool StartsWith(byte[] d, int off, int len, byte[] prefix)
        {
            if (len < prefix.Length) return false;
            for (var i = 0; i < prefix.Length; i++) if (d[off + i] != prefix[i]) return false;
            return true;
        }

        /// <summary>True for the segments that carry private or descriptive data and are removed.</summary>
        private static bool IsRemoved(byte[] d, Piece p)
        {
            if (p.Trailing) return true;
            if (p.Marker == 0xFE) return true;                         // COM (comment)
            if (p.Marker == 0xE1 || p.Marker == 0xED) return true;     // APP1 (Exif, XMP), APP13 (IPTC / Photoshop)
            if (p.Marker == 0xE2) return !StartsWith(d, p.PayloadStart, p.PayloadLength, Icc); // keep the colour profile
            if (p.Marker >= 0xE3 && p.Marker <= 0xEC) return true;     // APP3..APP12: vendor data, not needed to show the picture
            if (p.Marker == 0xEF) return true;                         // APP15
            return false; // APP0 (JFIF), APP14 (Adobe colour flag) and everything needed to decode stay
        }

        public static void Inspect(byte[] d, InspectResult r)
        {
            List<Piece> pieces;
            try { pieces = Split(d); }
            catch (InvalidDataException ex) { r.Problem = ex.Message; return; }
            var exifDone = false; var hasIcc = false;
            foreach (var p in pieces)
            {
                if (p.Trailing)
                {
                    r.Findings.Add(new Finding(FindingKind.Other, "Extra data after the picture", p.Length.ToString("N0") + " bytes follow the end of the picture. Some cameras and phones store a second picture or notes here."));
                    continue;
                }
                var ps = p.PayloadStart; var pl = p.PayloadLength;
                if (p.Marker == 0xE1 && StartsWith(d, ps, pl, Exif))
                {
                    if (exifDone) { r.Findings.Add(new Finding(FindingKind.Other, "Second EXIF block", "Present.")); continue; }
                    exifDone = true;
                    var tmp = new List<Finding>();
                    if (ExifReader.TryRead(d, ps + 6, pl - 6, tmp, out var o)) { r.Findings.AddRange(tmp); r.Orientation = o; }
                    else r.Findings.Add(new Finding(FindingKind.Other, "EXIF block", "Present but could not be read. It will still be removed."));
                }
                else if (p.Marker == 0xE1 && (StartsWith(d, ps, pl, Xmp) || StartsWith(d, ps, pl, XmpExt)))
                    r.Findings.Add(new Finding(FindingKind.Other, "XMP metadata", "Present. XMP can hold the author, editing history and place names."));
                else if (p.Marker == 0xE1)
                    r.Findings.Add(new Finding(FindingKind.Other, "Other APP1 data", "Present (" + pl.ToString("N0") + " bytes)."));
                else if (p.Marker == 0xED)
                    r.Findings.Add(new Finding(FindingKind.Other, "IPTC / Photoshop data", "Present. It can hold the photographer, caption, keywords and location names."));
                else if (p.Marker == 0xFE)
                    r.Findings.Add(new Finding(FindingKind.Text, "Comment", Printable(d, ps, pl)));
                else if (p.Marker == 0xE2 && StartsWith(d, ps, pl, Icc)) hasIcc = true;
                else if (p.Marker == 0xE2)
                    r.Findings.Add(new Finding(FindingKind.Other, "Extra picture data (APP2)", "Present (" + pl.ToString("N0") + " bytes), for example a multi-picture index."));
                else if (IsRemoved(d, p))
                    r.Findings.Add(new Finding(FindingKind.Other, "Extra data (APP" + (p.Marker - 0xE0) + ")", "Present (" + pl.ToString("N0") + " bytes)."));
            }
            if (hasIcc) r.Notes.Add("Colour profile: present, and kept so the colours do not change.");
            if (r.Orientation > 1) r.Notes.Add("Rotation: the picture is stored rotated (EXIF orientation " + r.Orientation + ").");
        }

        private static string Printable(byte[] d, int off, int len)
        {
            var n = Math.Min(len, 200);
            var sb = new StringBuilder();
            for (var i = 0; i < n; i++) sb.Append(d[off + i] < 32 || d[off + i] > 126 ? ' ' : (char)d[off + i]);
            var s = sb.ToString().Trim();
            return s.Length == 0 ? "(empty)" : s;
        }

        /// <summary>Returns the JPEG without metadata. Throws InvalidDataException for damaged or cut-short files.</summary>
        public static byte[] Clean(byte[] d, CleanOptions o, List<string> notes)
        {
            var pieces = Split(d);
            var orientation = 0;
            foreach (var p in pieces)
                if (p.Marker == 0xE1 && StartsWith(d, p.PayloadStart, p.PayloadLength, Exif))
                {
                    ExifReader.TryRead(d, p.PayloadStart + 6, p.PayloadLength - 6, new List<Finding>(), out orientation);
                    break;
                }

            var keepRotation = o.KeepOrientation && orientation > 1;
            if (orientation > 1)
                notes.Add(keepRotation
                    ? "Rotation kept: a minimal EXIF block with only the orientation (" + orientation + ") was written so the picture is not shown sideways."
                    : "Rotation not kept: this picture is stored rotated (orientation " + orientation + "), so some viewers may now show it sideways.");

            foreach (var p in pieces)
                if (p.Trailing) notes.Add("Removed " + p.Length.ToString("N0") + " bytes of extra data stored after the end of the picture.");

            var ms = new MemoryStream(d.Length);
            var rotationPending = keepRotation;
            foreach (var p in pieces)
            {
                if (rotationPending && p.Marker != 0xD8 && p.Marker != 0xE0)
                {
                    WriteRotation(ms, orientation);
                    rotationPending = false;
                }
                if (IsRemoved(d, p)) continue;
                ms.Write(d, p.Start, p.Length);
            }
            if (rotationPending) throw new InvalidDataException("The file is damaged.");
            return ms.ToArray();
        }

        private static void WriteRotation(Stream s, int orientation)
        {
            var block = ExifReader.MinimalOrientationBlock(orientation);
            var len = block.Length + 2;
            s.WriteByte(0xFF); s.WriteByte(0xE1); s.WriteByte((byte)(len >> 8)); s.WriteByte((byte)len);
            s.Write(block, 0, block.Length);
        }
    }
}
