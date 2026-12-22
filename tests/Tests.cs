using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using MetadataCleaner.Core;
using static MetadataCleaner.Tests.Builders;

namespace MetadataCleaner.Tests
{
    internal sealed class FakeRecycler : IRecycler
    {
        public string Bin; public bool Can = true; public bool Throw;
        public readonly List<string> Recycled = new List<string>();
        public bool CanRecycle(string path) => Can;
        public void Recycle(string path)
        {
            if (Throw) throw new IOException("locked");
            var dest = Path.Combine(Bin, Guid.NewGuid().ToString("N").Substring(0, 6) + "_" + Path.GetFileName(path));
            File.Move(path, dest);
            Recycled.Add(dest);
        }
    }

    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();
        private static string _root;
        private static FakeRecycler _bin;

        private static void Check(bool ok, string name)
        {
            if (ok) _passed++; else { Failures.Add(name); Console.WriteLine("  FAIL " + name); }
        }

        private static int Main(string[] args)
        {
            _root = Path.Combine(Path.GetTempPath(), "WUH_TEST_MetadataCleaner-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _bin = new FakeRecycler { Bin = Path.Combine(_root, "_bin") };
            Directory.CreateDirectory(_bin.Bin);
            try
            {
                ExifTests();
                JpegTests();
                PngTests();
                OfficeTests();
                ServiceTests();
                CollectorTests();
                if (args.Contains("--live")) LiveTests();
            }
            finally
            {
                try { Directory.Delete(_root, true); } catch (IOException) { Console.WriteLine("  (temp folder could not be removed: " + _root + ")"); }
            }
            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            return Failures.Count == 0 ? 0 : 1;
        }

        private static string NewDir()
        {
            var p = Path.Combine(_root, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(p);
            return p;
        }

        private static InspectResult Insp(byte[] data, FileKind kind)
        {
            var r = new InspectResult { Name = "t", Kind = kind };
            Inspector.InspectBytes(data, r);
            return r;
        }

        private static Finding Get(InspectResult r, string label) => r.Findings.FirstOrDefault(f => f.Label == label);

        private static bool Throws<T>(Action a) where T : Exception
        {
            try { a(); } catch (T) { return true; } catch (Exception) { return false; }
            return false;
        }

        // ═════════════════════════ EXIF ═════════════════════════

        private static void ExifTests()
        {
            Console.WriteLine("EXIF");
            foreach (var le in new[] { true, false })
            {
                var tag = le ? "little-endian" : "big-endian";
                var f = new List<Finding>();
                var ok = ExifReader.TryRead(SampleTiff(le, 6), 0, SampleTiff(le, 6).Length, f, out var o);
                Check(ok, "parses " + tag);
                Check(o == 6, "orientation " + tag);
                Check(f.Any(x => x.Label == "Camera" && x.Value == "ExampleCam X1 Test"), "camera " + tag);
                Check(f.Any(x => x.Label == "GPS location" && x.Value == "48.85837\u00B0 N, 2.29450\u00B0 E"), "GPS " + tag + ": " + f.FirstOrDefault(x => x.Label == "GPS location")?.Value);
                Check(f.Any(x => x.Label == "GPS altitude" && x.Value.StartsWith("35 m above")), "altitude " + tag);
                Check(f.Any(x => x.Label == "Date taken" && x.Value == "2026-07-14 09:30:12"), "date taken " + tag);
                Check(f.Any(x => x.Label == "Software" && x.Value == "Example Editor 1.0"), "software " + tag);
                Check(f.Any(x => x.Label == "Artist / photographer"), "artist " + tag);
                Check(f.Any(x => x.Label == "Camera serial number" && x.Value == "SN-12345"), "serial " + tag);
                Check(f.Any(x => x.Label == "Maker notes"), "maker notes " + tag);
            }
            var south = new List<Finding>();
            ExifReader.TryRead(SampleTiff(true, 1, "S", "W"), 0, SampleTiff(true, 1, "S", "W").Length, south, out _);
            Check(south.Any(x => x.Label == "GPS location" && x.Value == "48.85837\u00B0 S, 2.29450\u00B0 W"), "south and west");
            var nogps = new List<Finding>();
            ExifReader.TryRead(SampleTiff(true, 1, gps: false), 0, SampleTiff(true, 1, gps: false).Length, nogps, out _);
            Check(nogps.All(x => x.Kind != FindingKind.Location), "no GPS when there is none");
            var thumb = new List<Finding>();
            var tt = SampleTiff(false, 1, thumb: true);
            ExifReader.TryRead(tt, 0, tt.Length, thumb, out _);
            Check(thumb.Any(x => x.Label == "Embedded preview picture"), "embedded thumbnail noticed");

            // hostile data: parsing must stop early and never throw or read outside the block
            var good = SampleTiff(true, 6, thumb: true);
            var thrown = 0;
            for (var n = 0; n < good.Length; n++)
            {
                try { ExifReader.TryRead(good, 0, n, new List<Finding>(), out _); } catch (Exception) { thrown++; }
            }
            Check(thrown == 0, "every truncation of an EXIF block is handled (" + thrown + " threw)");
            // the same block placed inside a bigger buffer, truncated by length only
            var padded = Cat(new byte[10], good, new byte[10]);
            thrown = 0;
            for (var n = 0; n < good.Length; n += 3)
                try { ExifReader.TryRead(padded, 10, n, new List<Finding>(), out _); } catch (Exception) { thrown++; }
            Check(thrown == 0, "truncation inside a larger buffer never reads past the block");
            var rnd = new Random(12345);
            thrown = 0;
            for (var i = 0; i < 3000; i++)
            {
                var copy = (byte[])good.Clone();
                for (var k = 0; k < 1 + rnd.Next(6); k++) copy[rnd.Next(copy.Length)] = (byte)rnd.Next(256);
                try { ExifReader.TryRead(copy, 0, copy.Length, new List<Finding>(), out _); } catch (Exception) { thrown++; }
            }
            Check(thrown == 0, "3000 random corruptions of an EXIF block never throw (" + thrown + " threw)");
            // IFD that points to itself, and an entry count far bigger than the data
            var loop = new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 1, 0, 0x0F, 0x01, 2, 0, 1, 0, 0, 0, 0x41, 0, 0, 0, 8, 0, 0, 0 };
            Check(!Throws<Exception>(() => ExifReader.TryRead(loop, 0, loop.Length, new List<Finding>(), out _)), "IFD pointing to itself ends");
            var many = new byte[] { (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0xFF, 0xFF, 0, 0 };
            Check(!Throws<Exception>(() => ExifReader.TryRead(many, 0, many.Length, new List<Finding>(), out _)), "huge entry count handled");
            Check(!ExifReader.TryRead(new byte[] { 1, 2, 3 }, 0, 3, new List<Finding>(), out _), "too short block rejected");
            Check(!ExifReader.TryRead(new byte[20], 0, 20, new List<Finding>(), out _), "wrong header rejected");
            Check(!ExifReader.TryRead(new byte[20], 15, 20, new List<Finding>(), out _), "length beyond buffer rejected");
        }

        // ═════════════════════════ JPEG ═════════════════════════

        private static void JpegTests()
        {
            Console.WriteLine("JPEG");
            var jpg = BaseJpeg();
            var o = new CleanOptions();
            var notes = new List<string>();
            Check(JpegTool.Clean(jpg, o, notes).SequenceEqual(jpg), "a picture without metadata comes back byte-identical");
            Check(Insp(jpg, FileKind.Jpeg).Findings.Count == 0, "base picture has no findings");

            var tiff = SampleTiff(true, 1);
            var icc = IccSeg();
            var src = Insert(jpg, ExifSeg(tiff), XmpSeg(), IptcSeg(), ComSeg("hello from alex"), icc, MpfSeg(), Seg(0xE5, Ascii("vendor")));
            var r = Insp(src, FileKind.Jpeg);
            Check(r.Problem == null, "metadata-heavy JPEG inspects");
            Check(r.HasLocation, "location found");
            Check(Get(r, "GPS location")?.Value == "48.85837\u00B0 N, 2.29450\u00B0 E", "location text");
            Check(Get(r, "Camera") != null && Get(r, "Date taken") != null && Get(r, "Software") != null, "camera, date and software found");
            Check(Get(r, "XMP metadata") != null, "XMP found");
            Check(Get(r, "IPTC / Photoshop data") != null, "IPTC found");
            Check(Get(r, "Comment")?.Value == "hello from alex", "COM text found");
            Check(Get(r, "Extra picture data (APP2)") != null, "non-ICC APP2 found");
            Check(r.Notes.Any(n => n.StartsWith("Colour profile")), "ICC reported as kept");
            Check(r.Summary().StartsWith("GPS location"), "summary lists location first: " + r.Summary());

            // exact expectation: original minus the removed segments, ICC segment kept in place
            var cleaned = JpegTool.Clean(src, o, notes);
            var expected = Insert(jpg, icc);
            Check(cleaned.SequenceEqual(expected), "cleaned bytes = original without metadata segments (ICC kept, everything else identical)");
            var rc = Insp(cleaned, FileKind.Jpeg);
            Check(rc.Findings.Count == 0, "re-inspect of cleaned JPEG finds nothing");
            Check(rc.Notes.Any(n => n.StartsWith("Colour profile")), "cleaned JPEG still has its ICC profile");
            // the compressed picture data is untouched: everything from the end of the metadata area on is the same
            var tail = jpg.Skip(InsertPoint(jpg)).ToArray();
            Check(cleaned.Skip(cleaned.Length - tail.Length).SequenceEqual(tail), "image data segments are byte-identical");
            using (var ms = new MemoryStream(cleaned)) using (var img = Image.FromStream(ms, false, true))
                Check(img.Width == 64 && img.Height == 48, "cleaned JPEG decodes with the same size");

            // rotation
            var rot = Insert(jpg, ExifSeg(SampleTiff(false, 6)), icc);
            var keep = JpegTool.Clean(rot, new CleanOptions { KeepOrientation = true }, notes = new List<string>());
            Check(keep.SequenceEqual(Insert(jpg, Seg(0xE1, ExifReader.MinimalOrientationBlock(6)), icc)), "keep rotation: only a minimal orientation EXIF block remains");
            var rk = Insp(keep, FileKind.Jpeg);
            Check(rk.Orientation == 6 && rk.Findings.Count == 0, "kept orientation is readable and carries no private data");
            Check(notes.Any(n => n.StartsWith("Rotation kept")), "note says rotation was kept");
            var drop = JpegTool.Clean(rot, new CleanOptions { KeepOrientation = false }, notes = new List<string>());
            Check(drop.SequenceEqual(Insert(jpg, icc)), "rotation not kept when the option is off");
            Check(notes.Any(n => n.StartsWith("Rotation not kept")), "warning that the picture may rotate");
            var upright = JpegTool.Clean(Insert(jpg, ExifSeg(SampleTiff(true, 1))), new CleanOptions { KeepOrientation = true }, notes = new List<string>());
            Check(upright.SequenceEqual(jpg), "orientation 1: no EXIF is written back");
            var noJfif = Cat(jpg.Take(2).ToArray(), ExifSeg(SampleTiff(true, 3)), jpg.Skip(InsertPoint(jpg)).ToArray());
            var k2 = JpegTool.Clean(noJfif, new CleanOptions(), new List<string>());
            Check(Insp(k2, FileKind.Jpeg).Orientation == 3, "rotation kept also when there is no JFIF segment");

            // trailing data and structure with stuffed bytes, restart markers, fill bytes and several scans
            var trailing = Cat(jpg, Ascii("SECRET-TRAILER"));
            Check(Insp(trailing, FileKind.Jpeg).Findings.Any(f => f.Label == "Extra data after the picture"), "trailing data reported");
            Check(JpegTool.Clean(trailing, o, notes = new List<string>()).SequenceEqual(jpg), "trailing data removed");
            Check(notes.Any(n => n.Contains("after the end")), "note about removed trailing data");
            var scan1 = Cat(Seg(0xDA, new byte[] { 1, 1, 0, 0, 0x3F, 0 }), new byte[] { 0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56, 0xFF, 0x00 });
            var weird = Cat(new byte[] { 0xFF, 0xD8 }, Seg(0xE0, Cat(Ascii("JFIF\0"), new byte[] { 1, 1, 0, 0, 1, 0, 1, 0, 0 })), ExifSeg(tiff), Seg(0xDB, new byte[65]), Seg(0xC2, new byte[15]), new byte[] { 0xFF, 0xFF }, Seg(0xC4, new byte[20]),
                scan1, Seg(0xC4, new byte[20]), scan1, new byte[] { 0xFF, 0xD9 });
            var weirdExpected = Cat(new byte[] { 0xFF, 0xD8 }, Seg(0xE0, Cat(Ascii("JFIF\0"), new byte[] { 1, 1, 0, 0, 1, 0, 1, 0, 0 })), Seg(0xDB, new byte[65]), Seg(0xC2, new byte[15]), new byte[] { 0xFF, 0xFF }, Seg(0xC4, new byte[20]),
                scan1, Seg(0xC4, new byte[20]), scan1, new byte[] { 0xFF, 0xD9 });
            Check(JpegTool.Clean(weird, o, new List<string>()).SequenceEqual(weirdExpected), "multi-scan stream with stuffing, restart and fill bytes is kept exactly");
            var adobe = Cat(new byte[] { 0xFF, 0xD8 }, Seg(0xEE, Ascii("Adobe\0\0\0\0\0\0\0")), Seg(0xEF, Ascii("x")), scan1, new byte[] { 0xFF, 0xD9 });
            var adobeOut = JpegTool.Clean(adobe, o, new List<string>());
            Check(adobeOut.Length == adobe.Length - 5 && adobeOut[2] == 0xFF && adobeOut[3] == 0xEE, "Adobe APP14 colour segment is kept, APP15 removed");

            // damaged and cut-short files are rejected
            var bad = 0;
            for (var n = 0; n < src.Length; n += Math.Max(1, src.Length / 400))
                if (!Throws<InvalidDataException>(() => JpegTool.Clean(src.Take(n).ToArray(), o, new List<string>()))) bad++;
            Check(bad == 0, "every truncated JPEG is rejected with InvalidDataException (" + bad + " were not)");
            bad = 0;
            for (var n = 1; n < 40; n++)
                if (!Throws<InvalidDataException>(() => JpegTool.Clean(src.Take(src.Length - n).ToArray(), o, new List<string>()))) bad++;
            Check(bad == 0, "JPEG missing its last bytes is rejected");
            Check(Throws<InvalidDataException>(() => JpegTool.Clean(Ascii("this is not a jpeg at all"), o, new List<string>())), "non-JPEG rejected");
            Check(Throws<InvalidDataException>(() => JpegTool.Clean(new byte[0], o, new List<string>())), "empty data rejected");
            var overrun = Cat(new byte[] { 0xFF, 0xD8 }, new byte[] { 0xFF, 0xE1, 0xFF, 0xFF, 1, 2, 3 });
            Check(Throws<InvalidDataException>(() => JpegTool.Clean(overrun, o, new List<string>())), "segment longer than the file rejected");
            var tiny = Cat(new byte[] { 0xFF, 0xD8 }, new byte[] { 0xFF, 0xE1, 0, 1 });
            Check(Throws<InvalidDataException>(() => JpegTool.Clean(tiny, o, new List<string>())), "segment length below 2 rejected");
            var noScan = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
            Check(Throws<InvalidDataException>(() => JpegTool.Clean(noScan, o, new List<string>())), "JPEG without picture data rejected");
            var rnd = new Random(777);
            var other = 0;
            for (var i = 0; i < 1500; i++)
            {
                var c = (byte[])src.Clone();
                for (var k = 0; k < 1 + rnd.Next(5); k++) c[rnd.Next(c.Length)] = (byte)rnd.Next(256);
                try { JpegTool.Clean(c, o, new List<string>()); Insp(c, FileKind.Jpeg); }
                catch (InvalidDataException) { }
                catch (Exception) { other++; }
            }
            Check(other == 0, "1500 randomly corrupted JPEGs never cause anything but a clean rejection (" + other + ")");
        }

        // ═════════════════════════ PNG ═════════════════════════

        private static void PngTests()
        {
            Console.WriteLine("PNG");
            var png = BasePng();
            var o = new CleanOptions();
            var baseChunks = PngChunks(png);
            Check(baseChunks.All(c => c.CrcOk) && baseChunks[0].Type == "IHDR" && baseChunks.Last().Type == "IEND", "synthetic PNG is valid");
            Check(PngTool_Clean(png, o).SequenceEqual(png), "base PNG without text comes back identical");

            var exifTiff = SampleTiff(false, 1);
            var extras = new[]
            {
                PngChunk("tEXt", Cat(Ascii("Author\0"), Ascii("Alex Sample"))),
                PngChunk("tEXt", Cat(Ascii("Software\0"), Ascii("Example Draw"))),
                PngChunk("zTXt", Cat(Ascii("Comment\0\0"), new byte[] { 1, 2, 3, 4 })),
                PngChunk("iTXt", Cat(Ascii("Description\0\0\0en\0Beschreibung\0"), Encoding.UTF8.GetBytes("a note \u00E9"))),
                PngChunk("iTXt", Cat(Ascii("XML:com.adobe.xmp\0\0\0\0\0"), Ascii("<x:xmpmeta/>"))),
                PngChunk("eXIf", exifTiff),
                PngChunk("tIME", new byte[] { 0x07, 0xEA, 6, 2, 17, 5, 9 }),
                PngChunk("prVt", Ascii("private kept chunk")),
                PngChunk("iCCP", Cat(Ascii("sRGB\0\0"), new byte[10])),
            };
            var src = PngInsert(png, extras);
            var r = Insp(src, FileKind.Png);
            Check(r.Problem == null, "PNG with metadata inspects");
            Check(Get(r, "PNG text: Author")?.Value == "Alex Sample" && Get(r, "PNG text: Author").Kind == FindingKind.Person, "PNG author text");
            Check(Get(r, "PNG text: Software") != null, "PNG software text");
            Check(Get(r, "PNG text: Comment")?.Value == "(compressed text)", "compressed text noticed");
            Check(Get(r, "PNG text: Description")?.Value.StartsWith("a note") == true, "iTXt text read");
            Check(Get(r, "XMP metadata") != null, "PNG XMP found");
            Check(Get(r, "Last changed")?.Value == "2026-06-02 17:05:09 UTC", "tIME read: " + Get(r, "Last changed")?.Value);
            Check(r.HasLocation && Get(r, "GPS location").Value == "48.85837\u00B0 N, 2.29450\u00B0 E", "PNG eXIf GPS found");
            Check(r.Notes.Any(n => n.StartsWith("Colour profile")), "PNG colour profile noted");

            var cleaned = PngTool_Clean(src, o);
            var cc = PngChunks(cleaned);
            Check(cc.All(c => c.CrcOk), "all CRCs in the cleaned PNG are valid");
            Check(cc.All(c => !new[] { "tEXt", "iTXt", "zTXt", "eXIf", "tIME" }.Contains(c.Type)), "text, EXIF and time chunks removed");
            var kept = src.Length;
            var srcChunks = PngChunks(src).Where(c => !new[] { "tEXt", "iTXt", "zTXt", "eXIf", "tIME" }.Contains(c.Type)).ToList();
            Check(srcChunks.Count == cc.Count && srcChunks.Zip(cc, (a, b) => a.Type == b.Type && src.Skip(a.Start).Take(a.End - a.Start).SequenceEqual(cleaned.Skip(b.Start).Take(b.End - b.Start))).All(x => x), "every kept chunk is byte-identical, CRC included");
            Check(cc.Any(c => c.Type == "prVt") && cc.Any(c => c.Type == "iCCP") && cc.Any(c => c.Type == "IDAT"), "private, colour profile and image chunks kept");
            Check(cleaned.SequenceEqual(PngInsert(png, extras[7], extras[8])), "cleaned PNG equals the original PNG plus only the kept private and colour-profile chunks");
            Check(Insp(cleaned, FileKind.Png).Findings.Count == 0, "re-inspect of cleaned PNG finds nothing");
            using (var ms = new MemoryStream(cleaned)) using (var img = Image.FromStream(ms, false, true))
                Check(img.Width == 40 && img.Height == 30, "cleaned PNG decodes with the same size");

            var notes = new List<string>();
            var trailing = Cat(src, Ascii("TRAILING-SECRET"));
            Check(PngTool_Clean(trailing, o, notes).SequenceEqual(cleaned) && notes.Any(n => n.Contains("after the end")), "data after IEND removed and reported");
            Check(Insp(trailing, FileKind.Png).Findings.Any(f => f.Label == "Extra data after the picture"), "data after IEND reported on inspect");

            var bad = 0;
            for (var n = 0; n < src.Length; n++)
                if (!Throws<InvalidDataException>(() => PngTool_Clean(src.Take(n).ToArray(), o))) bad++;
            Check(bad == 0, "every truncated PNG is rejected with InvalidDataException (" + bad + " were not)");
            var huge = Cat(png.Take(33).ToArray(), new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, (byte)'t', (byte)'E', (byte)'X', (byte)'t', 0, 0, 0, 0 });
            Check(Throws<InvalidDataException>(() => PngTool_Clean(huge, o)), "chunk length of 4 GB rejected");
            var noIhdr = Cat(png.Take(8).ToArray(), PngChunk("tEXt", Ascii("a\0b")), png.Skip(33).ToArray());
            Check(Throws<InvalidDataException>(() => PngTool_Clean(noIhdr, o)), "PNG without header chunk first rejected");
            Check(Throws<InvalidDataException>(() => PngTool_Clean(Ascii("not a png"), o)), "non-PNG rejected");
            var badName = (byte[])png.Clone(); badName[12] = 0x01;
            Check(Throws<InvalidDataException>(() => PngTool_Clean(badName, o)), "invalid chunk name rejected");
            var rnd = new Random(99);
            var other = 0;
            for (var i = 0; i < 1500; i++)
            {
                var c = (byte[])src.Clone();
                for (var k = 0; k < 1 + rnd.Next(5); k++) c[rnd.Next(c.Length)] = (byte)rnd.Next(256);
                try { PngTool_Clean(c, o); Insp(c, FileKind.Png); }
                catch (InvalidDataException) { }
                catch (Exception) { other++; }
            }
            Check(other == 0, "1500 randomly corrupted PNGs never cause anything but a clean rejection (" + other + ")");
        }

        private static byte[] PngTool_Clean(byte[] d, CleanOptions o, List<string> notes = null) => PngTool.Clean(d, o, notes ?? new List<string>());

        // ═════════════════════════ Office ═════════════════════════

        private static void OfficeTests()
        {
            Console.WriteLine("Office");
            var zip = Office();
            var r = new InspectResult { Name = "a.docx", Kind = FileKind.Office };
            OfficeTool.Inspect(new MemoryStream(zip), r);
            Check(r.Problem == null, "docx inspects");
            Check(Get(r, "Author")?.Value == "Alex Sample" && Get(r, "Last modified by")?.Value == "Sam Example", "author and last modified by");
            Check(Get(r, "Company")?.Value == "Example Co" && Get(r, "Manager")?.Value == "Sam Example", "company and manager");
            Check(Get(r, "Title") != null && Get(r, "Comments")?.Value == "secret note" && Get(r, "Keywords") != null, "title, comments, keywords");
            Check(Get(r, "Created") != null && Get(r, "Last modified") != null, "dates");
            Check(Get(r, "Created with")?.Value == "Example Office", "application");
            Check(r.Notes.Any(n => n.Contains("Custom properties")), "custom properties noted as left alone");

            var dst = new MemoryStream();
            var changed = OfficeTool.Clean(new MemoryStream(zip), dst, new CleanOptions(), new List<string>());
            Check(changed, "clean reports a change");
            var before = ZipContents(zip); var after = ZipContents(dst.ToArray());
            Check(before.Keys.SequenceEqual(after.Keys), "same parts in the same order");
            Check(before.Keys.Where(k => k != OfficeTool.CorePath && k != OfficeTool.AppPath).All(k => before[k].SequenceEqual(after[k])), "all other parts have identical contents (document body, media, custom.xml)");
            var r2 = new InspectResult { Name = "a.docx", Kind = FileKind.Office };
            OfficeTool.Inspect(new MemoryStream(dst.ToArray()), r2);
            Check(r2.Problem == null, "cleaned docx re-opens as valid zip and inspects");
            Check(r2.Findings.All(f => f.Kind == FindingKind.Software), "only the application name is left: " + r2.Summary());
            var core = Encoding.UTF8.GetString(after[OfficeTool.CorePath]);
            Check(!core.Contains("Alex") && !core.Contains("Sam") && !core.Contains("secret") && !core.Contains("2026-09-01"), "core.xml has no names, comments or dates");
            Check(core.Contains("<dc:creator") && core.Contains("xmlns:cp="), "core.xml keeps its structure and namespaces");
            var app = Encoding.UTF8.GetString(after[OfficeTool.AppPath]);
            Check(!app.Contains("Example Co") && !app.Contains("Sam") && app.Contains("<Pages>3</Pages>") && app.Contains("Example Office"), "app.xml: company and manager emptied, rest kept");

            var keepText = new MemoryStream();
            OfficeTool.Clean(new MemoryStream(zip), keepText, new CleanOptions { ClearDescriptive = false, ClearDates = false }, new List<string>());
            var kt = Encoding.UTF8.GetString(ZipContents(keepText.ToArray())[OfficeTool.CorePath]);
            Check(!kt.Contains("Alex") && !kt.Contains("Sam") && kt.Contains("Q3 draft") && kt.Contains("secret note") && kt.Contains("2026-09-01"), "optional parts stay when their options are off");
            var again = new MemoryStream();
            Check(!OfficeTool.Clean(new MemoryStream(dst.ToArray()), again, new CleanOptions(), new List<string>()), "cleaning a clean file changes nothing");
            Check(!OfficeTool.Clean(new MemoryStream(Office(core: null, app: null)), new MemoryStream(), new CleanOptions(), new List<string>()), "file without property parts is fine");

            // safety
            Check(Throws<InvalidDataException>(() => OfficeTool.Clean(new MemoryStream(Ascii("not a zip at all, really")), new MemoryStream(), new CleanOptions(), new List<string>())), "non-zip rejected");
            var ole = new byte[2000]; new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(ole, 0);
            Check(Throws<InvalidDataException>(() => OfficeTool.Clean(new MemoryStream(ole), new MemoryStream(), new CleanOptions(), new List<string>())), "old/password-protected container rejected");
            Check(Throws<InvalidDataException>(() => OfficeTool.Clean(new MemoryStream(Office(contentTypes: false)), new MemoryStream(), new CleanOptions(), new List<string>())), "zip that is not an Office file rejected");
            var cut = zip.Take(zip.Length / 2).ToArray();
            var rc = new InspectResult { Name = "c.docx", Kind = FileKind.Office };
            OfficeTool.Inspect(new MemoryStream(cut), rc);
            Check(rc.Problem != null, "truncated docx reported as a problem");
            var xxe = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;\">]><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:creator>&b;</dc:creator></cp:coreProperties>";
            var rx = new InspectResult { Name = "x.docx", Kind = FileKind.Office };
            OfficeTool.Inspect(new MemoryStream(Office(core: xxe)), rx);
            Check(rx.Problem != null, "XML with a DTD (entity expansion) is refused, not expanded");
            Check(Throws<InvalidDataException>(() => OfficeTool.Clean(new MemoryStream(Office(core: xxe)), new MemoryStream(), new CleanOptions(), new List<string>())), "clean refuses XML with a DTD");
            Check(Throws<InvalidDataException>(() => OfficeTool.Clean(new MemoryStream(Office(core: "<broken")), new MemoryStream(), new CleanOptions(), new List<string>())), "broken XML in properties rejected");
        }

        // ═════════════════════════ Service (real files) ═════════════════════════

        private static string Write(string dir, string name, byte[] data)
        {
            var p = Path.Combine(dir, name);
            File.WriteAllBytes(p, data);
            return p;
        }

        private static FileOutcome Run(string path, OutputMode mode, string folder = null, CleanOptions o = null, IRecycler rec = null) =>
            CleanService.Clean(Inspector.Inspect(path), mode, folder, o ?? new CleanOptions(), rec ?? _bin);

        private static void ServiceTests()
        {
            Console.WriteLine("Service");
            var jpg = BaseJpeg();
            var dirty = Insert(jpg, ExifSeg(SampleTiff(true, 1)), XmpSeg(), IccSeg());
            var d = NewDir();
            var p = Write(d, "IMG_0001.jpg", dirty);
            var stamp = new DateTime(2025, 5, 6, 7, 8, 9, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(p, stamp);

            var o1 = Run(p, OutputMode.NextToOriginal);
            Check(o1.Status == OutcomeStatus.Cleaned, "next-to: cleaned (" + o1.Message + ")");
            Check(Path.GetFileName(o1.OutputPath) == "IMG_0001 (clean).jpg", "next-to name is 'name (clean).ext'");
            Check(File.ReadAllBytes(p).SequenceEqual(dirty), "original untouched");
            Check(File.ReadAllBytes(o1.OutputPath).SequenceEqual(Insert(jpg, IccSeg())), "output is the cleaned picture");
            Check(o1.Removed.Contains("GPS location") && o1.Removed.Contains("camera") && o1.Removed.Contains("dates"), "Removed summary: " + o1.Removed);
            Check(o1.After != null && o1.After.Findings.Count == 0, "after-inspection is clean");
            Check(o1.Notes.Any(n => n.StartsWith("Checked: the cleaned picture opens")), "decode check reported");
            Check(File.GetLastWriteTimeUtc(o1.OutputPath) == stamp, "modified time kept");

            var o2 = Run(p, OutputMode.NextToOriginal);
            Check(Path.GetFileName(o2.OutputPath) == "IMG_0001 (clean 2).jpg", "second run does not overwrite: (clean 2)");
            Check(File.ReadAllBytes(o1.OutputPath).SequenceEqual(Insert(jpg, IccSeg())), "first output still intact");
            // an existing DIFFERENT file with the target name is never overwritten
            var sentinel = Write(d, "IMG_0003 (clean).jpg", Ascii("different file, do not touch"));
            var p3 = Write(d, "IMG_0003.jpg", dirty);
            var o3 = Run(p3, OutputMode.NextToOriginal);
            Check(File.ReadAllText(sentinel) == "different file, do not touch" && Path.GetFileName(o3.OutputPath) == "IMG_0003 (clean 2).jpg", "existing different file never overwritten");

            var o4 = Run(o1.OutputPath, OutputMode.NextToOriginal);
            Check(o4.Status == OutcomeStatus.AlreadyClean && o4.OutputPath == null, "cleaning a clean file: nothing written");
            Check(Directory.GetFiles(d, "*clean*").Length == 4, "no extra files created for an already clean file");

            // chosen folder
            var outDir = Path.Combine(NewDir(), "out");
            var o5 = Run(p, OutputMode.Folder, outDir);
            Check(o5.Status == OutcomeStatus.Cleaned && Path.GetFileName(o5.OutputPath) == "IMG_0001.jpg" && Path.GetDirectoryName(o5.OutputPath) == outDir, "folder mode keeps the name and creates the folder");
            var o6 = Run(p, OutputMode.Folder, outDir);
            Check(Path.GetFileName(o6.OutputPath) == "IMG_0001 (clean).jpg" && File.Exists(o5.OutputPath), "folder mode: same name already there -> (clean)");
            var o7 = Run(p, OutputMode.Folder, d);
            Check(File.ReadAllBytes(p).SequenceEqual(dirty) && o7.OutputPath != p, "folder mode into the source folder never touches the original");

            // replace original
            var d2 = NewDir();
            var rp = Write(d2, "photo.jpg", dirty);
            File.SetLastWriteTimeUtc(rp, stamp);
            var rec = new FakeRecycler { Bin = _bin.Bin };
            var o8 = Run(rp, OutputMode.ReplaceOriginal, null, null, rec);
            Check(o8.Status == OutcomeStatus.Cleaned && o8.OutputPath == rp, "replace: cleaned in place");
            Check(File.ReadAllBytes(rp).SequenceEqual(Insert(jpg, IccSeg())), "replace: new content in place");
            Check(rec.Recycled.Count == 1 && File.ReadAllBytes(rec.Recycled[0]).SequenceEqual(dirty), "replace: the original went to the (fake) Recycle Bin with its content");
            Check(File.GetLastWriteTimeUtc(rp) == stamp, "replace: modified time kept");
            Check(Directory.GetFiles(d2).Length == 1, "replace: no temp files left");

            var d3 = NewDir();
            var np = Write(d3, "net.jpg", dirty);
            var o9 = Run(np, OutputMode.ReplaceOriginal, null, null, new FakeRecycler { Bin = _bin.Bin, Can = false });
            Check(o9.Status == OutcomeStatus.Failed && File.ReadAllBytes(np).SequenceEqual(dirty) && Directory.GetFiles(d3).Length == 1, "replace on a drive without Recycle Bin is refused, nothing changed");
            var o10 = Run(np, OutputMode.ReplaceOriginal, null, null, new FakeRecycler { Bin = _bin.Bin, Throw = true });
            Check(o10.Status == OutcomeStatus.Failed && File.ReadAllBytes(np).SequenceEqual(dirty) && Directory.GetFiles(d3).Length == 1, "recycle failure: original intact, no temp file left");

            // locked source
            var lp = Write(NewDir(), "locked.jpg", dirty);
            using (new FileStream(lp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var ol = Run(lp, OutputMode.NextToOriginal);
                Check(ol.Status != OutcomeStatus.Cleaned && ol.Message.Length > 0, "locked file: not cleaned, with a message (" + ol.Message + ")");
            }
            Check(Directory.GetFiles(Path.GetDirectoryName(lp)).Length == 1, "locked file: nothing written");

            // damaged, unsupported, empty, wrong content
            var bd = NewDir();
            var cut = Write(bd, "cut.jpg", dirty.Take(dirty.Length / 2).ToArray());
            var oc = Run(cut, OutputMode.NextToOriginal);
            Check(oc.Status == OutcomeStatus.Failed || oc.Status == OutcomeStatus.Skipped, "truncated JPEG not cleaned");
            Check(Directory.GetFiles(bd).Length == 1, "truncated JPEG: no output file");
            var txt = Write(bd, "notes.txt", Ascii("hello"));
            Check(Run(txt, OutputMode.NextToOriginal).Status == OutcomeStatus.Skipped, "text file skipped as not supported");
            var empty = Write(bd, "empty.png", new byte[0]);
            Check(Inspector.Inspect(empty).Problem != null, "empty file reported");
            var fake = Write(bd, "fake.jpg", Ascii("this is plain text"));
            Check(Inspector.Inspect(fake).Problem != null && Run(fake, OutputMode.NextToOriginal).Status == OutcomeStatus.Skipped, "text named .jpg detected");
            Check(Inspector.Inspect(Path.Combine(bd, "missing.jpg")).Problem != null, "missing file reported");
            Check(Directory.GetFiles(bd).Length == 4, "no stray files after the failures");

            // PNG and Office end to end
            var pd = NewDir();
            var png = BasePng();
            var pp = Write(pd, "pic.png", PngInsert(png, PngChunk("tEXt", Cat(Ascii("Author\0"), Ascii("Alex"))), PngChunk("tIME", new byte[] { 7, 234, 1, 1, 1, 1, 1 })));
            var po = Run(pp, OutputMode.NextToOriginal);
            Check(po.Status == OutcomeStatus.Cleaned && File.ReadAllBytes(po.OutputPath).SequenceEqual(png), "PNG end to end");
            Check(po.Removed.Contains("names") && po.Removed.Contains("dates"), "PNG removed summary: " + po.Removed);
            var dp = Write(pd, "doc.docx", Office());
            var dd = Run(dp, OutputMode.NextToOriginal);
            Check(dd.Status == OutcomeStatus.Cleaned && Path.GetFileName(dd.OutputPath) == "doc (clean).docx", "docx end to end");
            Check(dd.Removed.Contains("names") && dd.Removed.Contains("dates") && dd.Removed.Contains("text notes"), "docx removed summary: " + dd.Removed);
            Check(dd.StillPresent == "software", "docx still has the software name: " + dd.StillPresent);
            Check(ZipContents(File.ReadAllBytes(dp))[OfficeTool.CorePath].SequenceEqual(Encoding.UTF8.GetBytes(CoreXml)), "docx original untouched");
            Check(ZipContents(File.ReadAllBytes(dd.OutputPath))["word/document.xml"].SequenceEqual(Encoding.UTF8.GetBytes(BodyXml)), "docx content unchanged on disk");
            var dd2 = Run(dd.OutputPath, OutputMode.NextToOriginal, null, new CleanOptions());
            Check(dd2.Status == OutcomeStatus.AlreadyClean, "docx already clean the second time");
            var xp = Write(pd, "sheet.xlsx", Office());
            var xo = Run(xp, OutputMode.ReplaceOriginal, null, null, new FakeRecycler { Bin = _bin.Bin });
            Check(xo.Status == OutcomeStatus.Cleaned && ZipContents(File.ReadAllBytes(xp)).ContainsKey("word/document.xml") && !Encoding.UTF8.GetString(ZipContents(File.ReadAllBytes(xp))[OfficeTool.CorePath]).Contains("Alex"), "xlsx replace in place");
            Check(!Directory.GetFiles(pd).Any(f => Path.GetFileName(f).StartsWith("~wuh")), "no temp files left behind");

            // orientation option through the service
            var od = NewDir();
            var op = Write(od, "rot.jpg", Insert(jpg, ExifSeg(SampleTiff(true, 8))));
            var ro = Run(op, OutputMode.NextToOriginal);
            Check(Inspector.Inspect(ro.OutputPath).Orientation == 8 && ro.Notes.Any(n => n.StartsWith("Rotation kept")), "service keeps rotation by default");
            var ro2 = Run(op, OutputMode.NextToOriginal, null, new CleanOptions { KeepOrientation = false });
            Check(Inspector.Inspect(ro2.OutputPath).Orientation == 0 && ro2.Notes.Any(n => n.StartsWith("Rotation not kept")), "service can drop rotation with a warning");
            Check(Samples.Files().Count > 4 && Samples.Outcomes(Samples.Files()).Count > 3, "sample data exists");
        }

        // ═════════════════════════ Collector ═════════════════════════

        private static void CollectorTests()
        {
            Console.WriteLine("Collector");
            var d = NewDir();
            var sub = Path.Combine(d, "sub"); Directory.CreateDirectory(sub);
            Write(d, "a.jpg", BaseJpeg()); Write(d, "b.txt", Ascii("x")); Write(d, "c (clean).jpg", BaseJpeg()); Write(sub, "d.PNG", BasePng()); Write(sub, "e.docx", Office());
            var hidden = Write(d, "h.jpg", BaseJpeg()); File.SetAttributes(hidden, FileAttributes.Hidden);
            var res = FileCollector.Collect(new[] { d });
            Check(res.Files.Count == 3 && res.IgnoredInFolders == 3, "folder: 3 supported files found, 3 ignored (" + res.Files.Count + "/" + res.IgnoredInFolders + ")");
            var res2 = FileCollector.Collect(new[] { Path.Combine(d, "b.txt"), Path.Combine(d, "a.jpg"), Path.Combine(d, "a.jpg"), Path.Combine(d, "nope.jpg") });
            Check(res2.Files.Count == 2, "dropped files: unsupported listed, duplicates and missing files dropped");
            File.SetAttributes(hidden, FileAttributes.Normal);
        }

        // ═════════════════════════ Live ═════════════════════════

        private static void LiveTests()
        {
            Console.WriteLine("Live (real Recycle Bin)");
            var rec = new WindowsRecycler();
            var d = NewDir();
            Check(rec.CanRecycle(d), "temp folder is on a drive with a Recycle Bin");
            Check(!rec.CanRecycle(@"\\server\share\x.jpg"), "network path has no Recycle Bin");
            var jpg = BaseJpeg();
            var p = Write(d, "WUH_TEST_metadata-cleaner-recycle-me.jpg", Insert(jpg, ExifSeg(SampleTiff(true, 1))));
            var o = Run(p, OutputMode.ReplaceOriginal, null, null, rec);
            Check(o.Status == OutcomeStatus.Cleaned && File.Exists(p) && !Inspector.Inspect(p).HasLocation, "real replace: cleaned file in place");
            Console.WriteLine("  (one tiny WUH_TEST_metadata-cleaner-recycle-me.jpg is now in the Recycle Bin)");
        }
    }
}
