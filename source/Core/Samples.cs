using System;
using System.Collections.Generic;

namespace MetadataCleaner.Core
{
    /// <summary>
    /// Made-up files used when the environment variable WUH_SAMPLE is set (for website screenshots, so no real
    /// file names or personal data are shown). Never touches the disk. The GPS position is a public landmark.
    /// </summary>
    public static class Samples
    {
        public static List<InspectResult> Files()
        {
            var list = new List<InspectResult>();

            var a = New(@"C:\Sample\Photos\IMG_2041.jpg", FileKind.Jpeg, 3_412_000);
            a.Orientation = 6;
            a.Findings.Add(new Finding(FindingKind.Location, "GPS location", "48.85837\u00B0 N, 2.29448\u00B0 E"));
            a.Findings.Add(new Finding(FindingKind.Location, "GPS altitude", "35 m above sea level"));
            a.Findings.Add(new Finding(FindingKind.Camera, "Camera", "Example Camera X100"));
            a.Findings.Add(new Finding(FindingKind.Camera, "Camera serial number", "SN-000123456"));
            a.Findings.Add(new Finding(FindingKind.Date, "Date taken", "2026-07-14 09:30:12"));
            a.Findings.Add(new Finding(FindingKind.Software, "Software", "Example Photo Editor 3.2"));
            a.Findings.Add(new Finding(FindingKind.Other, "XMP metadata", "Present. XMP can hold the author, editing history and place names."));
            a.Notes.Add("Colour profile: present, and kept so the colours do not change.");
            a.Notes.Add("Rotation: the picture is stored rotated (EXIF orientation 6).");
            list.Add(a);

            var b = New(@"C:\Sample\Photos\IMG_2042.jpg", FileKind.Jpeg, 2_980_000);
            b.Findings.Add(new Finding(FindingKind.Location, "GPS location", "48.85837\u00B0 N, 2.29448\u00B0 E"));
            b.Findings.Add(new Finding(FindingKind.Camera, "Camera", "Example Camera X100"));
            b.Findings.Add(new Finding(FindingKind.Date, "Date taken", "2026-07-14 09:31:40"));
            list.Add(b);

            var c = New(@"C:\Sample\Photos\diagram.png", FileKind.Png, 241_000);
            c.Findings.Add(new Finding(FindingKind.Software, "PNG text: Software", "Example Drawing Tool 4"));
            c.Findings.Add(new Finding(FindingKind.Person, "PNG text: Author", "Alex Sample"));
            c.Findings.Add(new Finding(FindingKind.Date, "Last changed", "2026-06-02 17:05:09 UTC"));
            list.Add(c);

            var d = New(@"C:\Sample\Documents\Report Q3.docx", FileKind.Office, 58_000);
            d.Findings.Add(new Finding(FindingKind.Person, "Author", "Alex Sample"));
            d.Findings.Add(new Finding(FindingKind.Person, "Last modified by", "Sam Example"));
            d.Findings.Add(new Finding(FindingKind.Person, "Company", "Example Co"));
            d.Findings.Add(new Finding(FindingKind.Text, "Title", "Q3 draft"));
            d.Findings.Add(new Finding(FindingKind.Date, "Created", "2026-09-01T08:15:00Z"));
            d.Findings.Add(new Finding(FindingKind.Date, "Last modified", "2026-10-02T16:40:00Z"));
            d.Findings.Add(new Finding(FindingKind.Software, "Created with", "Example Office"));
            d.Notes.Add("Review comments or tracked changes may exist inside the document. Their author names are not changed.");
            list.Add(d);

            var e = New(@"C:\Sample\Documents\Budget.xlsx", FileKind.Office, 21_000);
            e.Findings.Add(new Finding(FindingKind.Person, "Author", "Alex Sample"));
            e.Findings.Add(new Finding(FindingKind.Person, "Manager", "Sam Example"));
            e.Findings.Add(new Finding(FindingKind.Date, "Created", "2026-01-12T10:00:00Z"));
            list.Add(e);

            list.Add(New(@"C:\Sample\Photos\scan.jpg", FileKind.Jpeg, 740_000));

            var f = New(@"C:\Sample\Documents\notes.txt", FileKind.Unsupported, 1_200);
            f.Problem = "Not supported (only JPEG, PNG, .docx, .xlsx and .pptx).";
            list.Add(f);
            return list;
        }

        /// <summary>The "after" state used by the second screenshot: what a cleaning run would report.</summary>
        public static Dictionary<string, FileOutcome> Outcomes(List<InspectResult> files)
        {
            var map = new Dictionary<string, FileOutcome>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in files)
            {
                if (!r.Supported) continue;
                var o = new FileOutcome();
                if (r.Findings.Count == 0) { o.Status = OutcomeStatus.AlreadyClean; o.Message = "Nothing to remove. The file was left as it is."; }
                else
                {
                    o.Status = OutcomeStatus.Cleaned;
                    var ext = System.IO.Path.GetExtension(r.Name);
                    o.OutputPath = System.IO.Path.Combine(@"C:\Sample", System.IO.Path.GetFileNameWithoutExtension(r.Name) + " (clean)" + ext);
                    o.Message = "Saved as " + System.IO.Path.GetFileNameWithoutExtension(r.Name) + " (clean)" + ext;
                    var left = new List<Finding>();
                    foreach (var x in r.Findings) if (r.Kind == FileKind.Office && x.Kind == FindingKind.Software) left.Add(x);
                    var after = new InspectResult { Name = r.Name, Kind = r.Kind };
                    after.Findings.AddRange(left);
                    o.After = after;
                    var gone = new List<FindingKind>();
                    foreach (var x in r.Findings) if (!left.Exists(l => l.Kind == x.Kind)) gone.Add(x.Kind);
                    o.Removed = InspectResult.KindsText(gone);
                    o.StillPresent = after.Summary();
                    if (r.Kind != FileKind.Office) o.Notes.Add("Checked: the cleaned picture opens correctly and has the same size.");
                    else o.Notes.Add("Checked: the cleaned file opens as a valid Office file.");
                    if (r.Orientation > 1) o.Notes.Add("Rotation kept: a minimal EXIF block with only the orientation (" + r.Orientation + ") was written so the picture is not shown sideways.");
                }
                map[r.Path] = o;
            }
            return map;
        }

        private static InspectResult New(string path, FileKind kind, long size) =>
            new InspectResult { Path = path, Name = System.IO.Path.GetFileName(path), Kind = kind, Size = size };
    }
}
