using System;
using System.Collections.Generic;
using System.Linq;

namespace MetadataCleaner.Core
{
    public enum FileKind { Unsupported, Jpeg, Png, Office }

    /// <summary>What sort of private information a piece of metadata is. Used for the "Removed: ..." summary.</summary>
    public enum FindingKind { Location, Camera, Date, Person, Software, Text, Other }

    public sealed class Finding
    {
        public FindingKind Kind;
        public string Label;
        public string Value;
        public Finding(FindingKind kind, string label, string value) { Kind = kind; Label = label; Value = value; }
    }

    public sealed class InspectResult
    {
        public string Path = "";
        public string Name = "";
        public long Size;
        public FileKind Kind;
        /// <summary>Set when the file cannot be handled (not supported, damaged, too large...). Plain English.</summary>
        public string Problem;
        public readonly List<Finding> Findings = new List<Finding>();
        /// <summary>Extra remarks that are not private data, e.g. "Colour profile (kept)".</summary>
        public readonly List<string> Notes = new List<string>();
        /// <summary>EXIF orientation 1..8, or 0 when there is none.</summary>
        public int Orientation;

        public bool Supported => Kind != FileKind.Unsupported && Problem == null;
        public bool HasLocation => Findings.Any(f => f.Kind == FindingKind.Location);

        public string TypeName
        {
            get
            {
                switch (Kind)
                {
                    case FileKind.Jpeg: return "JPEG";
                    case FileKind.Png: return "PNG";
                    case FileKind.Office:
                        var e = System.IO.Path.GetExtension(Name).ToLowerInvariant();
                        return e == ".docx" ? "Word" : e == ".xlsx" ? "Excel" : e == ".pptx" ? "PowerPoint" : "Office";
                    default: return System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
                }
            }
        }

        public static string KindName(FindingKind k)
        {
            switch (k)
            {
                case FindingKind.Location: return "GPS location";
                case FindingKind.Camera: return "camera details";
                case FindingKind.Date: return "dates";
                case FindingKind.Person: return "names";
                case FindingKind.Software: return "software";
                case FindingKind.Text: return "text notes";
                default: return "other hidden data";
            }
        }

        /// <summary>The kinds present, in a fixed order (location first), e.g. "GPS location, camera details, dates".</summary>
        public string Summary() => KindsText(Findings.Select(f => f.Kind));

        public static string KindsText(IEnumerable<FindingKind> kinds)
        {
            var set = new HashSet<FindingKind>(kinds);
            return string.Join(", ", Enum.GetValues(typeof(FindingKind)).Cast<FindingKind>().Where(set.Contains).Select(KindName));
        }
    }

    public sealed class CleanOptions
    {
        /// <summary>JPEG: keep a minimal EXIF block holding only the rotation, so the picture is not shown sideways.</summary>
        public bool KeepOrientation = true;
        /// <summary>Office: also empty title, subject, keywords, category and comments.</summary>
        public bool ClearDescriptive = true;
        /// <summary>Office: also remove the created, modified and last printed dates.</summary>
        public bool ClearDates = true;
    }

    public enum OutputMode { NextToOriginal, Folder, ReplaceOriginal }

    public enum OutcomeStatus { Cleaned, AlreadyClean, Skipped, Failed }

    public sealed class FileOutcome
    {
        public OutcomeStatus Status;
        public string Message = "";
        public string OutputPath;
        /// <summary>"GPS location, dates" and so on: kinds that were present before and are gone now.</summary>
        public string Removed = "";
        public string StillPresent = "";
        public readonly List<string> Notes = new List<string>();
        public InspectResult After;
    }
}
