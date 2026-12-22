using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MetadataCleaner.Core
{
    /// <summary>
    /// Read-only EXIF (TIFF) parser. Every offset and length is checked against the block size,
    /// IFD chains are visited at most once and entry counts are capped, so damaged or hostile data
    /// can only make the parser stop early, never read outside the block.
    /// </summary>
    public static class ExifReader
    {
        private const int MaxEntries = 512;
        private const int MaxText = 200;

        private sealed class Entry
        {
            public int Tag, Type;
            public long Count;
            public long DataOffset;   // relative to the TIFF header
            public long DataLength;
        }

        private sealed class Tiff
        {
            public byte[] Buf;
            public int Start, Length;
            public bool Little;
            public readonly HashSet<long> Seen = new HashSet<long>();

            public bool InRange(long off, long len) => off >= 0 && len >= 0 && off + len <= Length;
            public int U16(long off) => Little ? Buf[Start + off] | Buf[Start + off + 1] << 8 : Buf[Start + off] << 8 | Buf[Start + off + 1];
            public long U32(long off) => Little
                ? (long)Buf[Start + off] | (long)Buf[Start + off + 1] << 8 | (long)Buf[Start + off + 2] << 16 | (long)Buf[Start + off + 3] << 24
                : (long)Buf[Start + off] << 24 | (long)Buf[Start + off + 1] << 16 | (long)Buf[Start + off + 2] << 8 | Buf[Start + off + 3];
        }

        private static int TypeSize(int type)
        {
            switch (type)
            {
                case 1: case 2: case 6: case 7: return 1;
                case 3: case 8: return 2;
                case 4: case 9: case 11: return 4;
                case 5: case 10: case 12: return 8;
                default: return 0;
            }
        }

        /// <summary>
        /// Parses an EXIF block that starts at <paramref name="start"/> with the TIFF header ("II*" or "MM*").
        /// Adds what it finds to <paramref name="findings"/>. Returns false when the block is not valid EXIF.
        /// </summary>
        public static bool TryRead(byte[] buf, int start, int length, List<Finding> findings, out int orientation)
        {
            orientation = 0;
            if (buf == null || start < 0 || length < 8 || start > buf.Length - length) return false;
            var t = new Tiff { Buf = buf, Start = start, Length = length };
            if (buf[start] == 'I' && buf[start + 1] == 'I') t.Little = true;
            else if (buf[start] == 'M' && buf[start + 1] == 'M') t.Little = false;
            else return false;
            if (t.U16(2) != 42) return false;
            var ifd0 = t.U32(4);
            var all = new List<Entry>();
            var exifPtr = -1L; var gpsPtr = -1L; var hasThumb = false;

            var ifd0Entries = ReadIfd(t, ifd0, out var next);
            if (ifd0Entries == null) return false;
            foreach (var e in ifd0Entries)
            {
                if (e.Tag == 0x8769) exifPtr = PointerValue(t, e);
                else if (e.Tag == 0x8825) gpsPtr = PointerValue(t, e);
                else if (e.Tag == 0x0112) { var o = FirstShort(t, e); if (o >= 1 && o <= 8) orientation = o; }
            }
            // IFD1 holds the embedded thumbnail. A thumbnail is a second picture of the photo.
            if (next > 0)
            {
                var ifd1 = ReadIfd(t, next, out _);
                if (ifd1 != null) foreach (var e in ifd1) if (e.Tag == 0x0201 || e.Tag == 0x0111) hasThumb = true;
            }

            AddIfd0(t, ifd0Entries, findings);
            if (exifPtr > 0)
            {
                var ex = ReadIfd(t, exifPtr, out _);
                if (ex != null) AddExifIfd(t, ex, findings);
            }
            if (gpsPtr > 0)
            {
                var gps = ReadIfd(t, gpsPtr, out _);
                if (gps != null) AddGps(t, gps, findings);
            }
            if (hasThumb) findings.Add(new Finding(FindingKind.Other, "Embedded preview picture", "A small copy of the photo is stored inside the metadata."));
            return true;
        }

        private static List<Entry> ReadIfd(Tiff t, long offset, out long nextIfd)
        {
            nextIfd = 0;
            if (offset < 8 || !t.InRange(offset, 2) || !t.Seen.Add(offset)) return null;
            int count = t.U16(offset);
            if (count > MaxEntries) count = MaxEntries;
            var list = new List<Entry>();
            for (var i = 0; i < count; i++)
            {
                var p = offset + 2 + i * 12L;
                if (!t.InRange(p, 12)) break;
                var e = new Entry { Tag = t.U16(p), Type = t.U16(p + 2), Count = t.U32(p + 4) };
                var size = TypeSize(e.Type);
                if (size == 0 || e.Count > 0x1000000) continue;
                e.DataLength = e.Count * size;
                e.DataOffset = e.DataLength <= 4 ? p + 8 : t.U32(p + 8);
                if (!t.InRange(e.DataOffset, e.DataLength)) continue;
                list.Add(e);
            }
            var np = offset + 2 + count * 12L;
            if (t.InRange(np, 4)) nextIfd = t.U32(np);
            return list;
        }

        private static long PointerValue(Tiff t, Entry e) => (e.Type == 4 || e.Type == 3) && e.Count == 1 ? (e.Type == 4 ? t.U32(e.DataOffset) : t.U16(e.DataOffset)) : -1;

        private static int FirstShort(Tiff t, Entry e) => e.Type == 3 && e.Count >= 1 ? t.U16(e.DataOffset) : -1;

        private static string Ascii(Tiff t, Entry e)
        {
            if (e.Type != 2 && e.Type != 7) return null;
            var len = (int)Math.Min(e.DataLength, 4096);
            var sb = new StringBuilder();
            for (var i = 0; i < len && sb.Length < MaxText; i++)
            {
                var b = t.Buf[t.Start + e.DataOffset + i];
                if (b == 0) break;
                sb.Append(b < 32 || b == 127 ? ' ' : (char)b);
            }
            var s = sb.ToString().Trim();
            return s.Length == 0 ? null : s;
        }

        private static double[] Rationals(Tiff t, Entry e, int n)
        {
            if ((e.Type != 5 && e.Type != 10) || e.Count < n) return null;
            var r = new double[n];
            for (var i = 0; i < n; i++)
            {
                var num = t.U32(e.DataOffset + i * 8L);
                var den = t.U32(e.DataOffset + i * 8L + 4);
                if (e.Type == 10) { num = (int)num; den = (int)den; }
                if (den == 0) return null;
                r[i] = (double)num / den;
            }
            return r;
        }

        private static void AddIfd0(Tiff t, List<Entry> entries, List<Finding> f)
        {
            string make = null, model = null;
            foreach (var e in entries)
            {
                switch (e.Tag)
                {
                    case 0x010F: make = Ascii(t, e); break;
                    case 0x0110: model = Ascii(t, e); break;
                    case 0x0131: Add(f, FindingKind.Software, "Software", Ascii(t, e)); break;
                    case 0x0132: Add(f, FindingKind.Date, "Date and time", FormatDate(Ascii(t, e))); break;
                    case 0x013B: Add(f, FindingKind.Person, "Artist / photographer", Ascii(t, e)); break;
                    case 0x8298: Add(f, FindingKind.Person, "Copyright", Ascii(t, e)); break;
                    case 0x010E: Add(f, FindingKind.Text, "Picture description", Ascii(t, e)); break;
                    case 0x009C: case 0x009D: break; // Windows XP tags: ignored on purpose, UTF-16 and rarely used
                }
            }
            if (make != null || model != null)
                f.Add(new Finding(FindingKind.Camera, "Camera", string.Join(" ", new[] { make, model }.Where2())));
        }

        private static void AddExifIfd(Tiff t, List<Entry> entries, List<Finding> f)
        {
            string lensMake = null, lensModel = null;
            foreach (var e in entries)
            {
                switch (e.Tag)
                {
                    case 0x9003: Add(f, FindingKind.Date, "Date taken", FormatDate(Ascii(t, e))); break;
                    case 0x9004: Add(f, FindingKind.Date, "Date digitised", FormatDate(Ascii(t, e))); break;
                    case 0xA431: Add(f, FindingKind.Camera, "Camera serial number", Ascii(t, e)); break;
                    case 0xA435: Add(f, FindingKind.Camera, "Lens serial number", Ascii(t, e)); break;
                    case 0xA433: lensMake = Ascii(t, e); break;
                    case 0xA434: lensModel = Ascii(t, e); break;
                    case 0xA430: Add(f, FindingKind.Person, "Camera owner", Ascii(t, e)); break;
                    case 0xA420: Add(f, FindingKind.Other, "Unique image ID", Ascii(t, e)); break;
                    case 0x927C: f.Add(new Finding(FindingKind.Camera, "Maker notes", "Extra camera-specific data (" + e.DataLength + " bytes). Can include serial numbers.")); break;
                    case 0x9286: f.Add(new Finding(FindingKind.Text, "User comment", "A comment is stored in the photo.")); break;
                }
            }
            var lens = string.Join(" ", new[] { lensMake, lensModel }.Where2());
            if (lens.Length > 0) f.Add(new Finding(FindingKind.Camera, "Lens", lens));
        }

        private static void AddGps(Tiff t, List<Entry> entries, List<Finding> f)
        {
            string latRef = null, lonRef = null;
            double[] lat = null, lon = null, alt = null;
            var altBelow = false;
            foreach (var e in entries)
            {
                switch (e.Tag)
                {
                    case 1: latRef = Ascii(t, e); break;
                    case 2: lat = Rationals(t, e, 3); break;
                    case 3: lonRef = Ascii(t, e); break;
                    case 4: lon = Rationals(t, e, 3); break;
                    case 5: altBelow = e.Type == 1 && e.Count >= 1 && t.Buf[t.Start + e.DataOffset] == 1; break;
                    case 6: alt = Rationals(t, e, 1); break;
                }
            }
            if (lat != null && lon != null)
            {
                var la = lat[0] + lat[1] / 60 + lat[2] / 3600;
                var lo = lon[0] + lon[1] / 60 + lon[2] / 3600;
                var south = latRef != null && latRef.StartsWith("S", StringComparison.OrdinalIgnoreCase);
                var west = lonRef != null && lonRef.StartsWith("W", StringComparison.OrdinalIgnoreCase);
                if (double.IsNaN(la) || double.IsNaN(lo) || la < 0 || la > 90 || lo < 0 || lo > 180)
                    f.Add(new Finding(FindingKind.Location, "GPS location", "GPS data is present but the numbers are not valid."));
                else
                    f.Add(new Finding(FindingKind.Location, "GPS location",
                        la.ToString("0.00000", CultureInfo.InvariantCulture) + "\u00B0 " + (south ? "S" : "N") + ", " +
                        lo.ToString("0.00000", CultureInfo.InvariantCulture) + "\u00B0 " + (west ? "W" : "E")));
                if (alt != null && alt[0] >= 0 && alt[0] < 100000)
                    f.Add(new Finding(FindingKind.Location, "GPS altitude", Math.Round(alt[0]).ToString(CultureInfo.InvariantCulture) + " m " + (altBelow ? "below" : "above") + " sea level"));
            }
            else if (entries.Count > 0)
                f.Add(new Finding(FindingKind.Location, "GPS data", "GPS fields are present but without coordinates."));
        }

        private static void Add(List<Finding> f, FindingKind k, string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) f.Add(new Finding(k, label, value));
        }

        private static IEnumerable<string> Where2(this IEnumerable<string> s)
        {
            foreach (var x in s) if (!string.IsNullOrWhiteSpace(x)) yield return x;
        }

        /// <summary>"2026:07:14 09:30:00" becomes "2026-07-14 09:30:00". Anything else is shown as it is.</summary>
        public static string FormatDate(string s)
        {
            if (s == null) return null;
            if (s.Length >= 19 && s[4] == ':' && s[7] == ':' && s[10] == ' ')
                return s.Substring(0, 4) + "-" + s.Substring(5, 2) + "-" + s.Substring(8, 2) + s.Substring(10, 9);
            return s;
        }

        /// <summary>The smallest valid EXIF block: only the Orientation tag. Starts with "Exif\0\0".</summary>
        public static byte[] MinimalOrientationBlock(int orientation)
        {
            return new byte[]
            {
                (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
                (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,   // big-endian TIFF header, IFD0 at offset 8
                0, 1,                                      // one entry
                0x01, 0x12, 0, 3, 0, 0, 0, 1,              // tag 0x0112 Orientation, SHORT, count 1
                0, (byte)orientation, 0, 0,                // value (left-justified)
                0, 0, 0, 0,                                // no next IFD
            };
        }
    }
}
