using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace MetadataCleaner.Core
{
    /// <summary>
    /// Office Open XML (.docx, .xlsx, .pptx): a zip file. Only docProps/core.xml and docProps/app.xml are edited
    /// (text values emptied); every other entry is copied with identical contents.
    /// </summary>
    public static class OfficeTool
    {
        public const string CorePath = "docProps/core.xml";
        public const string AppPath = "docProps/app.xml";
        private const long MaxPartBytes = 8 * 1024 * 1024;
        private const int MaxEntries = 200000;

        public static bool IsOfficeExtension(string ext)
        {
            ext = (ext ?? "").ToLowerInvariant();
            return ext == ".docx" || ext == ".xlsx" || ext == ".pptx";
        }

        private static readonly HashSet<string> PersonCore = new HashSet<string> { "creator", "lastModifiedBy" };
        private static readonly HashSet<string> DescriptiveCore = new HashSet<string> { "title", "subject", "keywords", "description", "category" };
        private static readonly HashSet<string> DateCore = new HashSet<string> { "created", "modified", "lastPrinted" };
        private static readonly HashSet<string> PersonApp = new HashSet<string> { "Company", "Manager" };

        private static string Label(string name)
        {
            switch (name)
            {
                case "creator": return "Author";
                case "lastModifiedBy": return "Last modified by";
                case "title": return "Title";
                case "subject": return "Subject";
                case "keywords": return "Keywords";
                case "description": return "Comments";
                case "category": return "Category";
                case "created": return "Created";
                case "modified": return "Last modified";
                case "lastPrinted": return "Last printed";
                case "Company": return "Company";
                case "Manager": return "Manager";
                default: return name;
            }
        }

        private static XmlDocument LoadXml(ZipArchiveEntry e)
        {
            if (e.Length > MaxPartBytes) throw new InvalidDataException("A document property part is unusually large.");
            var doc = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxPartBytes };
            using (var s = e.Open())
            using (var xr = XmlReader.Create(s, settings))
                doc.Load(xr);
            return doc;
        }

        private static ZipArchive OpenZip(Stream s)
        {
            try { return new ZipArchive(s, ZipArchiveMode.Read, true); }
            catch (InvalidDataException) { throw new InvalidDataException("This is not a valid Office file. It may be password protected, damaged, or in an older format."); }
        }

        private static void CheckZip(ZipArchive z)
        {
            if (z.Entries.Count > MaxEntries) throw new InvalidDataException("The file contains an unreasonable number of parts.");
            if (z.GetEntry("[Content_Types].xml") == null) throw new InvalidDataException("This is not a valid Office Open XML file.");
        }

        public static void Inspect(Stream s, InspectResult r)
        {
            try
            {
                using (var z = OpenZip(s))
                {
                    CheckZip(z);
                    var core = z.GetEntry(CorePath);
                    var app = z.GetEntry(AppPath);
                    if (core != null)
                        foreach (var el in Elements(LoadXml(core)))
                        {
                            var v = Value(el);
                            if (v.Length == 0) continue;
                            var n = el.LocalName;
                            FindingKind kind;
                            if (PersonCore.Contains(n)) kind = FindingKind.Person;
                            else if (DateCore.Contains(n)) kind = FindingKind.Date;
                            else if (DescriptiveCore.Contains(n)) kind = FindingKind.Text;
                            else continue;
                            r.Findings.Add(new Finding(kind, Label(n), v));
                        }
                    if (app != null)
                        foreach (var el in Elements(LoadXml(app)))
                        {
                            var v = Value(el);
                            if (v.Length == 0) continue;
                            if (PersonApp.Contains(el.LocalName)) r.Findings.Add(new Finding(FindingKind.Person, Label(el.LocalName), v));
                            else if (el.LocalName == "Application") r.Findings.Add(new Finding(FindingKind.Software, "Created with", v));
                        }
                    if (z.GetEntry("docProps/custom.xml") != null) r.Notes.Add("Custom properties exist (docProps/custom.xml). They are not changed.");
                    if (z.Entries.Any(e => e.FullName.StartsWith("docProps/thumbnail", StringComparison.OrdinalIgnoreCase))) r.Notes.Add("A preview thumbnail is stored in the file. It is not changed.");
                    if (z.Entries.Any(e => e.FullName.IndexOf("comments", StringComparison.OrdinalIgnoreCase) >= 0 && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                        r.Notes.Add("Review comments or tracked changes may exist inside the document. Their author names are not changed.");
                }
            }
            catch (InvalidDataException ex) { r.Problem = ex.Message; }
            catch (XmlException) { r.Problem = "The document properties inside this file are damaged."; }
        }

        private static IEnumerable<XmlElement> Elements(XmlDocument d)
        {
            var root = d.DocumentElement;
            if (root == null) yield break;
            foreach (var n in root.ChildNodes) if (n is XmlElement e) yield return e;
        }

        private static string Value(XmlElement e)
        {
            var t = (e.InnerText ?? "").Trim();
            var sb = new StringBuilder();
            foreach (var c in t) { sb.Append(c < 32 ? ' ' : c); if (sb.Length >= 200) break; }
            return sb.ToString();
        }

        /// <summary>Copies the zip to <paramref name="dst"/> with the properties emptied. Returns true if anything was changed.</summary>
        public static bool Clean(Stream src, Stream dst, CleanOptions o, List<string> notes)
        {
            var changed = false;
            using (var zin = OpenZip(src))
            {
                CheckZip(zin);
                using (var zout = new ZipArchive(dst, ZipArchiveMode.Create, true))
                {
                    foreach (var e in zin.Entries)
                    {
                        if (e.FullName == CorePath || e.FullName == AppPath)
                        {
                            XmlDocument doc;
                            try { doc = LoadXml(e); }
                            catch (XmlException) { throw new InvalidDataException("The document properties inside this file are damaged."); }
                            var did = e.FullName == CorePath ? CleanCore(doc, o) : CleanApp(doc);
                            changed |= did;
                            var ne = zout.CreateEntry(e.FullName, CompressionLevel.Optimal);
                            ne.LastWriteTime = e.LastWriteTime;
                            using (var os = ne.Open())
                            using (var xw = XmlWriter.Create(os, new XmlWriterSettings { Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false }))
                                doc.Save(xw);
                            continue;
                        }
                        var copy = zout.CreateEntry(e.FullName, CompressionLevel.Optimal);
                        copy.LastWriteTime = e.LastWriteTime;
                        if (e.FullName.EndsWith("/")) continue;
                        using (var ins = e.Open())
                        using (var outs = copy.Open())
                            ins.CopyTo(outs);
                    }
                }
            }
            return changed;
        }

        private static bool CleanCore(XmlDocument doc, CleanOptions o)
        {
            var changed = false;
            var root = doc.DocumentElement;
            if (root == null) return false;
            foreach (var e in root.ChildNodes.OfType<XmlElement>().ToList())
            {
                var n = e.LocalName;
                if (PersonCore.Contains(n) || (o.ClearDescriptive && DescriptiveCore.Contains(n)))
                {
                    if ((e.InnerText ?? "").Length > 0) { e.InnerText = ""; changed = true; }
                }
                else if (o.ClearDates && DateCore.Contains(n))
                {
                    root.RemoveChild(e);
                    changed = true;
                }
            }
            return changed;
        }

        private static bool CleanApp(XmlDocument doc)
        {
            var changed = false;
            var root = doc.DocumentElement;
            if (root == null) return false;
            foreach (var e in root.ChildNodes.OfType<XmlElement>())
                if (PersonApp.Contains(e.LocalName) && (e.InnerText ?? "").Length > 0) { e.InnerText = ""; changed = true; }
            return changed;
        }
    }
}
