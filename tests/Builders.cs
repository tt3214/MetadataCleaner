using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace MetadataCleaner.Tests
{
    /// <summary>Builds synthetic pictures and Office files for the tests. No real photos or documents are used anywhere.</summary>
    internal static class Builders
    {
        // ───────── EXIF / TIFF ─────────

        public sealed class E { public int Tag, Type, Count; public byte[] Val; }

        public static byte[] U16(bool le, int v) => le ? new[] { (byte)v, (byte)(v >> 8) } : new[] { (byte)(v >> 8), (byte)v };
        public static byte[] U32(bool le, long v)
        {
            var b = new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
            if (le) Array.Reverse(b);
            return b;
        }
        public static E Asc(int tag, string s) => new E { Tag = tag, Type = 2, Count = s.Length + 1, Val = Encoding.ASCII.GetBytes(s + "\0") };
        public static E Short(bool le, int tag, int v) => new E { Tag = tag, Type = 3, Count = 1, Val = U16(le, v) };
        public static E Rat(bool le, int tag, params uint[] numDen)
        {
            var ms = new MemoryStream();
            foreach (var x in numDen) ms.Write(U32(le, x), 0, 4);
            return new E { Tag = tag, Type = 5, Count = numDen.Length / 2, Val = ms.ToArray() };
        }
        public static E Byte1(int tag, int v) => new E { Tag = tag, Type = 1, Count = 1, Val = new[] { (byte)v } };
        public static E Undef(int tag, int n) => new E { Tag = tag, Type = 7, Count = n, Val = Enumerable.Repeat((byte)0x41, n).ToArray() };

        private static int IfdSize(int n) => 2 + 12 * n + 4;

        /// <summary>Builds a complete TIFF structure. ifd1 (optional) is chained after IFD0 and is used for the thumbnail test.</summary>
        public static byte[] Tiff(bool le, List<E> ifd0, List<E> exif, List<E> gps, List<E> ifd1 = null)
        {
            ifd0 = new List<E>(ifd0);
            if (exif != null) ifd0.Add(new E { Tag = 0x8769, Type = 4, Count = 1, Val = new byte[4] });
            if (gps != null) ifd0.Add(new E { Tag = 0x8825, Type = 4, Count = 1, Val = new byte[4] });
            ifd0 = ifd0.OrderBy(e => e.Tag).ToList();
            long pos0 = 8, posEx = pos0 + IfdSize(ifd0.Count);
            long posGps = posEx + (exif == null ? 0 : IfdSize(exif.Count));
            long pos1 = posGps + (gps == null ? 0 : IfdSize(gps.Count));
            long dataPos = pos1 + (ifd1 == null ? 0 : IfdSize(ifd1.Count));
            foreach (var e in ifd0) { if (e.Tag == 0x8769) e.Val = U32(le, posEx); if (e.Tag == 0x8825) e.Val = U32(le, posGps); }

            var data = new MemoryStream();
            var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes(le ? "II" : "MM"), 0, 2);
            ms.Write(U16(le, 42), 0, 2);
            ms.Write(U32(le, 8), 0, 4);
            void Write(List<E> l, long next)
            {
                var es = l.OrderBy(e => e.Tag).ToList();
                ms.Write(U16(le, es.Count), 0, 2);
                foreach (var e in es)
                {
                    ms.Write(U16(le, e.Tag), 0, 2); ms.Write(U16(le, e.Type), 0, 2); ms.Write(U32(le, e.Count), 0, 4);
                    if (e.Val.Length <= 4) { ms.Write(e.Val, 0, e.Val.Length); for (var i = e.Val.Length; i < 4; i++) ms.WriteByte(0); }
                    else
                    {
                        ms.Write(U32(le, dataPos + data.Length), 0, 4);
                        data.Write(e.Val, 0, e.Val.Length);
                        if (data.Length % 2 == 1) data.WriteByte(0);
                    }
                }
                ms.Write(U32(le, next), 0, 4);
            }
            Write(ifd0, ifd1 == null ? 0 : pos1);
            if (exif != null) Write(exif, 0);
            if (gps != null) Write(gps, 0);
            if (ifd1 != null) Write(ifd1, 0);
            var d = data.ToArray();
            ms.Write(d, 0, d.Length);
            return ms.ToArray();
        }

        /// <summary>A realistic EXIF block with camera, date, software, orientation and GPS (48°51'30.12" N, 2°17'40.2" E).</summary>
        public static byte[] SampleTiff(bool le, int orientation = 1, string latRef = "N", string lonRef = "E", bool gps = true, bool thumb = false)
        {
            var ifd0 = new List<E> { Asc(0x010F, "ExampleCam"), Asc(0x0110, "X1 Test"), Asc(0x0131, "Example Editor 1.0"), Asc(0x0132, "2026:07:14 09:30:12"), Short(le, 0x0112, orientation), Asc(0x013B, "Alex Sample") };
            var exif = new List<E> { Asc(0x9003, "2026:07:14 09:30:12"), Asc(0xA431, "SN-12345"), Undef(0x927C, 40) };
            List<E> g = null;
            if (gps) g = new List<E> { Asc(1, latRef), Rat(le, 2, 48, 1, 51, 1, 3012, 100), Asc(3, lonRef), Rat(le, 4, 2, 1, 17, 1, 4020, 100), Byte1(5, 0), Rat(le, 6, 350, 10) };
            List<E> i1 = thumb ? new List<E> { new E { Tag = 0x0201, Type = 4, Count = 1, Val = U32(le, 0) }, new E { Tag = 0x0202, Type = 4, Count = 1, Val = U32(le, 10) } } : null;
            return Tiff(le, ifd0, exif, g, i1);
        }

        // ───────── JPEG ─────────

        public static byte[] BaseJpeg(int w = 64, int h = 48)
        {
            using (var bmp = new Bitmap(w, h))
            {
                for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) bmp.SetPixel(x, y, Color.FromArgb(x * 255 / w, y * 255 / h, 128));
                using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Jpeg); return ms.ToArray(); }
            }
        }

        public static byte[] Seg(int marker, byte[] payload)
        {
            var len = payload.Length + 2;
            var b = new byte[payload.Length + 4];
            b[0] = 0xFF; b[1] = (byte)marker; b[2] = (byte)(len >> 8); b[3] = (byte)len;
            Array.Copy(payload, 0, b, 4, payload.Length);
            return b;
        }

        public static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
        public static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
        public static byte[] ExifSeg(byte[] tiff) => Seg(0xE1, Cat(Ascii("Exif\0\0"), tiff));
        public static byte[] XmpSeg() => Seg(0xE1, Cat(Ascii("http://ns.adobe.com/xap/1.0/\0"), Ascii("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><creator>Alex Sample</creator></x:xmpmeta>")));
        public static byte[] IptcSeg() => Seg(0xED, Cat(Ascii("Photoshop 3.0\0"), Ascii("8BIM"), new byte[] { 4, 4, 0, 0, 0, 0, 0, 4 }, Ascii("Alex")));
        public static byte[] ComSeg(string s) => Seg(0xFE, Ascii(s));
        public static byte[] IccSeg() => Seg(0xE2, Cat(Ascii("ICC_PROFILE\0"), new byte[] { 1, 1 }, Enumerable.Repeat((byte)7, 40).ToArray()));
        public static byte[] MpfSeg() => Seg(0xE2, Cat(Ascii("MPF\0"), Enumerable.Repeat((byte)9, 30).ToArray()));

        /// <summary>Offset right after SOI and an optional JFIF APP0.</summary>
        public static int InsertPoint(byte[] j)
        {
            if (j[2] == 0xFF && j[3] == 0xE0) return 4 + (j[4] << 8 | j[5]);
            return 2;
        }

        public static byte[] Insert(byte[] j, params byte[][] extras)
        {
            var ip = InsertPoint(j);
            return Cat(j.Take(ip).ToArray(), Cat(extras), j.Skip(ip).ToArray());
        }

        // ───────── PNG ─────────

        private static uint[] _crcTable;
        public static uint Crc(byte[] d, int off, int len)
        {
            if (_crcTable == null)
            {
                _crcTable = new uint[256];
                for (uint n = 0; n < 256; n++) { var c = n; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; _crcTable[n] = c; }
            }
            var crc = 0xFFFFFFFFu;
            for (var i = 0; i < len; i++) crc = _crcTable[(crc ^ d[off + i]) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        public static byte[] PngChunk(string type, byte[] data)
        {
            var body = Cat(Ascii(type), data);
            return Cat(U32(false, data.Length), body, U32(false, Crc(body, 0, body.Length)));
        }

        public static byte[] BasePng(int w = 40, int h = 30)
        {
            using (var bmp = new Bitmap(w, h))
            {
                for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) bmp.SetPixel(x, y, Color.FromArgb(x * 255 / w, 100, y * 255 / h));
                using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
            }
        }

        public sealed class PngChunkInfo { public string Type; public int Start, End; public bool CrcOk; }

        public static List<PngChunkInfo> PngChunks(byte[] d)
        {
            var list = new List<PngChunkInfo>();
            var p = 8;
            while (p + 12 <= d.Length)
            {
                var len = (int)((uint)d[p] << 24 | (uint)d[p + 1] << 16 | (uint)d[p + 2] << 8 | d[p + 3]);
                var end = p + 12 + len;
                if (end > d.Length) break;
                var stored = (uint)d[end - 4] << 24 | (uint)d[end - 3] << 16 | (uint)d[end - 2] << 8 | d[end - 1];
                list.Add(new PngChunkInfo { Type = Encoding.ASCII.GetString(d, p + 4, 4), Start = p, End = end, CrcOk = Crc(d, p + 4, len + 4) == stored });
                p = end;
            }
            return list;
        }

        /// <summary>Inserts the chunks right after IHDR (the first 33 bytes).</summary>
        public static byte[] PngInsert(byte[] png, params byte[][] chunks) => Cat(png.Take(33).ToArray(), Cat(chunks), png.Skip(33).ToArray());

        // ───────── Office ─────────

        public const string CoreXml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><dc:title>Q3 draft</dc:title><dc:subject>Money</dc:subject><dc:creator>Alex Sample</dc:creator><cp:keywords>budget</cp:keywords><dc:description>secret note</dc:description><cp:lastModifiedBy>Sam Example</cp:lastModifiedBy><dcterms:created xsi:type=\"dcterms:W3CDTF\">2026-09-01T08:15:00Z</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">2026-10-02T16:40:00Z</dcterms:modified></cp:coreProperties>";
        public const string AppXml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Example Office</Application><Company>Example Co</Company><Manager>Sam Example</Manager><Pages>3</Pages></Properties>";
        public const string BodyXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Hello  world &amp; more</w:t></w:r></w:p></w:body></w:document>";

        public static byte[] Office(string core = CoreXml, string app = AppXml, bool custom = true, bool contentTypes = true)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    void Add(string name, string text, byte[] bytes = null)
                    {
                        var e = z.CreateEntry(name, CompressionLevel.Optimal);
                        e.LastWriteTime = new DateTimeOffset(2026, 1, 2, 3, 4, 6, TimeSpan.Zero);
                        using (var s = e.Open()) { var b = bytes ?? new UTF8Encoding(false).GetBytes(text); s.Write(b, 0, b.Length); }
                    }
                    if (contentTypes) Add("[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
                    Add("_rels/.rels", "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"/>");
                    Add("word/document.xml", BodyXml);
                    Add("word/media/image1.bin", null, Enumerable.Range(0, 5000).Select(i => (byte)(i * 31)).ToArray());
                    if (core != null) Add("docProps/core.xml", core);
                    if (app != null) Add("docProps/app.xml", app);
                    if (custom) Add("docProps/custom.xml", "<?xml version=\"1.0\"?><Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/custom-properties\"><property name=\"x\"/></Properties>");
                }
                return ms.ToArray();
            }
        }

        public static Dictionary<string, byte[]> ZipContents(byte[] zip) => ZipContents(new MemoryStream(zip));

        public static Dictionary<string, byte[]> ZipContents(Stream s)
        {
            var d = new Dictionary<string, byte[]>();
            using (var z = new ZipArchive(s, ZipArchiveMode.Read, true))
                foreach (var e in z.Entries)
                    using (var es = e.Open()) using (var ms = new MemoryStream()) { es.CopyTo(ms); d[e.FullName] = ms.ToArray(); }
            return d;
        }
    }
}
