using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MetadataCleaner.Core;
using WUH.Shared;

namespace MetadataCleaner.UI
{
    public sealed class MainForm : UtilityForm
    {
        private sealed class Row
        {
            public InspectResult Info;
            public FileOutcome Outcome;
        }

        private readonly StatusPanel _status;
        private readonly Button _addFiles, _addFolder, _clear;
        private readonly Label _count;
        private readonly ThemedListView _list;
        private readonly RichTextBox _details;
        private readonly ComboBox _output;
        private readonly Button _chooseOut;
        private readonly Label _outPath;
        private readonly CheckBox _keepRotation, _officeText, _officeDates;
        private readonly Button _cleanBtn, _inspectAgain;
        private readonly ToolTip _tip = new ToolTip();

        private readonly List<Row> _rows = new List<Row>();
        private readonly bool _sample;
        private string _outFolder;
        private bool _busy;
        private bool _sizing;
        private int[] _fixedWidths;

        public MainForm(string[] args) : base("Metadata Cleaner", "Shows the hidden data inside photos and Office files, such as location, camera and author, and removes it without changing the picture or the content.", 820)
        {
            Subtitle.MaximumSize = new Size(ContentWidth - S(52), 0);

            var top = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Margin = new Padding(0, 0, 0, S(6)), MinimumSize = new Size(ContentWidth, 0) };
            _addFiles = SecondaryButton("Add files\u2026", 110); _addFiles.Margin = new Padding(0, 0, S(8), 0);
            _addFolder = SecondaryButton("Add folder\u2026", 120); _addFolder.Margin = new Padding(0, 0, S(8), 0);
            _clear = SecondaryButton("Clear list", 96); _clear.Margin = new Padding(0, 0, S(12), 0);
            _count = new Label { Text = "Drag photos, Office files or a folder onto this window.", AutoSize = true, ForeColor = Theme.MutedText, Margin = new Padding(0, S(8), 0, 0), UseMnemonic = false };
            top.Controls.Add(_addFiles, 0, 0); top.Controls.Add(_addFolder, 1, 0); top.Controls.Add(_clear, 2, 0); top.Controls.Add(_count, 3, 0);
            Root.Controls.Add(top);
            _addFiles.Click += (s, e) => ChooseFiles();
            _addFolder.Click += (s, e) => ChooseFolder();
            _clear.Click += (s, e) => { _rows.Clear(); Refill(); ShowDetails(null); _status.Show(StatusKind.Info, "The list is empty.", "Drag files or a folder onto the window to inspect them."); };

            _list = new ThemedListView(Theme) { Width = ContentWidth, Height = S(176), Margin = new Padding(0, S(2), 0, 0), AccessibleName = "Files and the metadata found in them" };
            _fixedWidths = new[] { S(190), S(70), S(370) };
            _list.Columns.Add("File", _fixedWidths[0]);
            _list.Columns.Add("Type", _fixedWidths[1]);
            _list.Columns.Add("Metadata found", _fixedWidths[2]);
            _list.Columns.Add("Result", S(120));
            _list.SelectedIndexChanged += (s, e) => ShowDetails(_list.SelectedIndices.Count > 0 ? _rows[_list.SelectedIndices[0]] : null);
            _list.ClientSizeChanged += (s, e) => SizeLastColumn();
            Root.Controls.Add(_list);

            _details = new RichTextBox
            {
                Width = ContentWidth,
                Height = S(176),
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.InputBackground,
                ForeColor = Theme.Text,
                Margin = new Padding(0, S(6), 0, 0),
                DetectUrls = false,
                TabStop = false,
                AccessibleName = "Details of the selected file",
            };
            Root.Controls.Add(_details);

            _output = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = S(430),
                FlatStyle = Theme.IsDark ? FlatStyle.Flat : FlatStyle.System,
                BackColor = Theme.InputBackground,
                ForeColor = Theme.Text,
                Margin = new Padding(0, S(3), S(10), S(3)),
                AccessibleName = "Where to save the cleaned files",
            };
            _output.Items.AddRange(new object[]
            {
                "Save cleaned copies next to the originals, as \"name (clean).ext\"",
                "Save cleaned copies in a folder I choose",
                "Replace the originals (the old ones go to the Recycle Bin)",
            });
            _output.SelectedIndex = 0;
            _chooseOut = SecondaryButton("Choose folder\u2026", 130); _chooseOut.Margin = new Padding(0, 0, S(8), 0); _chooseOut.Visible = false;
            _outPath = new Label { Text = "", AutoSize = true, AutoEllipsis = true, MaximumSize = new Size(S(200), 0), ForeColor = Theme.MutedText, Margin = new Padding(0, S(8), 0, 0), UseMnemonic = false };
            var outRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0, S(6), 0, 0) };
            outRow.Controls.Add(_output); outRow.Controls.Add(_chooseOut); outRow.Controls.Add(_outPath);
            Root.Controls.Add(outRow);
            _output.SelectedIndexChanged += (s, e) => { _chooseOut.Visible = _output.SelectedIndex == 1; UpdateButtons(); };
            _chooseOut.Click += (s, e) => ChooseOutFolder();

            _keepRotation = Option("Keep picture rotation (JPEG)");
            _keepRotation.Checked = true;
            _tip.SetToolTip(_keepRotation, "Phones store a rotated picture as upright pixels plus a rotation flag. Keeping only that flag stops the picture from showing sideways. Nothing else from the EXIF block is kept.");
            _officeText = Option("Office: also clear title, subject, keywords, comments");
            _officeText.Checked = true;
            _officeDates = Option("Office: also remove created and modified dates");
            _officeDates.Checked = true;
            var opts = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = true, MaximumSize = new Size(ContentWidth, 0), Margin = new Padding(0, S(2), 0, 0) };
            _keepRotation.Margin = new Padding(0, S(2), S(18), S(2)); _officeText.Margin = new Padding(0, S(2), S(18), S(2));
            opts.Controls.Add(_keepRotation); opts.Controls.Add(_officeText); opts.Controls.Add(_officeDates);
            Root.Controls.Add(opts);

            _status = NewStatusPanel();
            _status.Margin = new Padding(0, S(10), 0, S(10));
            Root.Controls.Add(_status);

            _cleanBtn = PrimaryButton("Clean", 200);
            _inspectAgain = SecondaryButton("Inspect again", 120);
            _cleanBtn.Enabled = false; _inspectAgain.Enabled = false;
            _cleanBtn.Click += async (s, e) => await CleanAsync();
            _inspectAgain.Click += async (s, e) => await ReinspectAsync();
            Root.Controls.Add(ButtonRow(_cleanBtn, _inspectAgain));
            Root.Controls.Add(FooterLabel("Version " + Version + "  \u00B7  Pictures are never re-encoded: only the metadata parts of the file are left out. Nothing is uploaded, and originals are only replaced if you choose it (and then go to the Recycle Bin)."));

            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = !_busy && !_sample && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += async (s, e) => await AddPathsAsync(e.Data.GetData(DataFormats.FileDrop) as string[]);

            var sampleKind = Environment.GetEnvironmentVariable("WUH_SAMPLE");
            _sample = !string.IsNullOrEmpty(sampleKind);
            if (_sample)
            {
                var files = Samples.Files();
                var outcomes = sampleKind == "cleaned" ? Samples.Outcomes(files) : null;
                foreach (var f in files) _rows.Add(new Row { Info = f, Outcome = outcomes != null && outcomes.ContainsKey(f.Path) ? outcomes[f.Path] : null });
                _count.Text = "7 files";
                Refill();
                if (_rows.Count > 0) _list.Items[0].Selected = true;
                if (outcomes != null) _status.Show(StatusKind.Success, "Cleaned 5 files.", "Removed: GPS location, camera details, dates, names. The cleaned copies were saved next to the originals.");
                else _status.Show(StatusKind.Warning, "2 pictures contain a GPS location.", "Select Clean to save copies without it. Your originals stay as they are.");
            }
            else
            {
                _status.Show(StatusKind.Info, "Add some files to start.", "Supported: JPEG, PNG, and Word, Excel and PowerPoint files (.docx, .xlsx, .pptx).");
                var paths = args?.Where(a => !a.StartsWith("--") && (File.Exists(a) || Directory.Exists(a))).ToArray();
                if (paths != null && paths.Length > 0) Shown += async (s, e) => await AddPathsAsync(paths);
            }
            ShowDetails(null);
            UpdateButtons();
        }

        // ───────── adding and inspecting ─────────

        private void ChooseFiles()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Choose photos or Office files", Filter = "Supported files|*.jpg;*.jpeg;*.png;*.docx;*.xlsx;*.pptx|All files|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) _ = AddPathsAsync(d.FileNames);
        }

        private void ChooseFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose a folder. Photos and Office files in it and its sub-folders are added.", ShowNewFolderButton = false })
                if (d.ShowDialog(this) == DialogResult.OK) _ = AddPathsAsync(new[] { d.SelectedPath });
        }

        private async Task AddPathsAsync(string[] paths)
        {
            if (_busy || _sample || paths == null || paths.Length == 0) return;
            SetBusy(true);
            _status.Show(StatusKind.Progress, "Reading files\u2026", "Looking for hidden data in each file.");
            var known = new HashSet<string>(_rows.Select(r => r.Info.Path), StringComparer.OrdinalIgnoreCase);
            CollectResult collected = null;
            List<InspectResult> results = null;
            try
            {
                var progress = new Progress<int>(n => _status.Show(StatusKind.Progress, "Reading files\u2026", n + " done."));
                await Task.Run(() =>
                {
                    collected = FileCollector.Collect(paths);
                    results = new List<InspectResult>();
                    var n = 0;
                    foreach (var f in collected.Files)
                    {
                        if (known.Contains(f)) continue;
                        results.Add(Inspector.Inspect(f));
                        if (++n % 10 == 0) ((IProgress<int>)progress).Report(n);
                    }
                });
            }
            finally { SetBusy(false); }
            if (IsDisposed) return;

            foreach (var r in results) _rows.Add(new Row { Info = r });
            Refill();
            if (_rows.Count > 0 && _list.SelectedIndices.Count == 0) _list.Items[Math.Max(0, _rows.Count - results.Count)].Selected = true;

            var extra = new List<string>();
            if (collected.IgnoredInFolders > 0) extra.Add(collected.IgnoredInFolders + " other files in the folder were ignored");
            if (collected.Truncated) extra.Add("only the first " + FileCollector.MaxFiles + " files were added");
            ReportInspection(results.Count, string.Join("; ", extra));
        }

        private void ReportInspection(int added, string extra)
        {
            var gps = _rows.Count(r => r.Info.Supported && r.Info.HasLocation && r.Outcome == null);
            var withData = _rows.Count(r => r.Info.Supported && r.Info.Findings.Count > 0 && r.Outcome == null);
            var detail = (extra.Length > 0 ? extra + ". " : "") + "Select a file to see exactly what is in it.";
            if (_rows.Count == 0) _status.Show(StatusKind.Info, "No supported files were found.", extra.Length > 0 ? extra + "." : "Supported: JPEG, PNG, .docx, .xlsx, .pptx.");
            else if (gps > 0) _status.Show(StatusKind.Warning, Plural(gps, "file") + (gps == 1 ? " contains" : " contain") + " a GPS location.", detail);
            else if (withData > 0) _status.Show(StatusKind.Info, Plural(withData, "file") + (withData == 1 ? " contains" : " contain") + " hidden data.", detail);
            else _status.Show(StatusKind.Success, "No hidden data found in the supported files.", detail);
        }

        private async Task ReinspectAsync()
        {
            if (_busy || _sample || _rows.Count == 0) return;
            SetBusy(true);
            _status.Show(StatusKind.Progress, "Reading files\u2026");
            var paths = _rows.Select(r => r.Info.Path).ToList();
            List<InspectResult> results = null;
            try { await Task.Run(() => results = paths.Select(Inspector.Inspect).ToList()); }
            finally { SetBusy(false); }
            if (IsDisposed) return;
            _rows.Clear();
            foreach (var r in results) _rows.Add(new Row { Info = r });
            Refill();
            ReportInspection(0, "");
        }

        // ───────── cleaning ─────────

        private OutputMode Mode => _output.SelectedIndex == 1 ? OutputMode.Folder : _output.SelectedIndex == 2 ? OutputMode.ReplaceOriginal : OutputMode.NextToOriginal;

        private CleanOptions Options() => new CleanOptions { KeepOrientation = _keepRotation.Checked, ClearDescriptive = _officeText.Checked, ClearDates = _officeDates.Checked };

        private List<Row> Pending() => _rows.Where(r => r.Info.Supported && r.Outcome == null).ToList();

        private async Task CleanAsync()
        {
            if (_busy) return;
            var todo = Pending();
            if (todo.Count == 0) return;
            if (_sample) { MessageBox.Show(this, "This is sample data, so nothing was cleaned.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var mode = Mode;
            if (mode == OutputMode.Folder && string.IsNullOrEmpty(_outFolder)) { ChooseOutFolder(); if (string.IsNullOrEmpty(_outFolder)) return; }
            if (mode == OutputMode.ReplaceOriginal)
            {
                var ok = MessageBox.Show(this,
                    "Replace " + Plural(todo.Count, "original file") + " with cleaned versions?\n\nThe old files are moved to the Recycle Bin, so you can still restore them from there. Files whose drive has no Recycle Bin are not touched.",
                    "Metadata Cleaner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (ok != DialogResult.Yes) return;
            }
            var options = Options();
            var folder = _outFolder;
            SetBusy(true);
            _status.Show(StatusKind.Progress, "Cleaning\u2026", "Writing each file, then checking that it opens.");
            var recycler = new WindowsRecycler();
            var infos = todo.Select(r => r.Info).ToList();
            var outcomes = new List<FileOutcome>();
            try
            {
                var progress = new Progress<int>(n => _status.Show(StatusKind.Progress, "Cleaning\u2026", n + " of " + infos.Count + " done."));
                await Task.Run(() =>
                {
                    var n = 0;
                    foreach (var info in infos)
                    {
                        outcomes.Add(CleanService.Clean(info, mode, folder, options, recycler));
                        ((IProgress<int>)progress).Report(++n);
                    }
                });
            }
            finally { SetBusy(false); }
            if (IsDisposed) return;

            for (var i = 0; i < todo.Count; i++)
            {
                todo[i].Outcome = outcomes[i];
                if (mode == OutputMode.ReplaceOriginal && outcomes[i].Status == OutcomeStatus.Cleaned && outcomes[i].After != null && outcomes[i].OutputPath == todo[i].Info.Path)
                    todo[i].Info = outcomes[i].After; // the file on disk is now the cleaned one
            }
            Refill();
            var cleaned = outcomes.Count(o => o.Status == OutcomeStatus.Cleaned);
            var failed = outcomes.Count(o => o.Status == OutcomeStatus.Failed);
            var already = outcomes.Count(o => o.Status == OutcomeStatus.AlreadyClean);
            var removed = InspectResult.KindsText(outcomes.Where(o => o.Status == OutcomeStatus.Cleaned).SelectMany(o => o.Removed.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries)).Distinct().Select(KindFromName));
            var parts = new List<string>();
            if (already > 0) parts.Add(Plural(already, "file") + " had nothing to remove");
            if (failed > 0) parts.Add(failed + " could not be cleaned (select the file to see why)");
            var detail = (removed.Length > 0 ? "Removed: " + removed + ". " : "") + string.Join("; ", parts);
            if (failed > 0) _status.Show(StatusKind.Warning, "Cleaned " + Plural(cleaned, "file") + ", " + failed + " failed.", detail.Trim());
            else if (cleaned > 0) _status.Show(StatusKind.Success, "Cleaned " + Plural(cleaned, "file") + ".", (mode == OutputMode.ReplaceOriginal ? "The originals are in the Recycle Bin. " : "Your originals were not changed. ") + detail.Trim());
            else _status.Show(StatusKind.Info, "Nothing needed cleaning.", detail.Trim());
            if (_list.SelectedIndices.Count > 0) ShowDetails(_rows[_list.SelectedIndices[0]]);
        }

        private static FindingKind KindFromName(string name)
        {
            foreach (FindingKind k in Enum.GetValues(typeof(FindingKind)))
                if (InspectResult.KindName(k) == name) return k;
            return FindingKind.Other;
        }

        private void ChooseOutFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose the folder for the cleaned copies.", ShowNewFolderButton = true })
            {
                if (!string.IsNullOrEmpty(_outFolder) && Directory.Exists(_outFolder)) d.SelectedPath = _outFolder;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _outFolder = d.SelectedPath;
                _outPath.Text = _outFolder;
                _tip.SetToolTip(_outPath, _outFolder);
                UpdateButtons();
            }
        }

        // ───────── list and details ─────────

        private void Refill()
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var r in _rows)
            {
                var i = r.Info;
                string found;
                if (i.Problem != null) found = i.Problem;
                else if (i.Findings.Count == 0) found = "No metadata found";
                else found = (i.HasLocation ? "\u26A0 " : "") + i.Summary();
                _list.Items.Add(new ListViewItem(new[] { i.Name, i.TypeName, found, ResultText(r) }));
            }
            _list.EndUpdate();
            SizeLastColumn();
            var supported = _rows.Count(r => r.Info.Supported);
            _count.Text = _rows.Count == 0 ? "Drag photos, Office files or a folder onto this window." : Plural(_rows.Count, "file") + (supported < _rows.Count ? ", " + supported + " supported" : "");
            UpdateButtons();
        }

        private static string ResultText(Row r)
        {
            if (r.Outcome == null) return "";
            switch (r.Outcome.Status)
            {
                case OutcomeStatus.Cleaned: return "\u2713 Cleaned";
                case OutcomeStatus.AlreadyClean: return "Nothing to remove";
                case OutcomeStatus.Failed: return "\u2715 Failed";
                default: return "Skipped";
            }
        }

        /// <summary>Sizes the last column to the remaining width. Guarded against re-entry so it can never loop.</summary>
        private void SizeLastColumn()
        {
            if (_sizing || !_list.IsHandleCreated || _list.Columns.Count < 4) return;
            _sizing = true;
            try
            {
                var w = _list.ClientSize.Width - _fixedWidths.Sum() - 1;
                var target = Math.Max(S(80), w);
                if (_list.Columns[3].Width != target) _list.Columns[3].Width = target;
            }
            finally { _sizing = false; }
        }

        private void ShowDetails(Row row)
        {
            _details.Clear();
            if (row == null)
            {
                Append("Select a file above to see in plain English what hidden data it contains.", Theme.MutedText, false);
                return;
            }
            var i = row.Info;
            Append(i.Name, Theme.Text, true);
            Append("  \u00B7  " + i.TypeName + (i.Size > 0 ? ", " + FormatSize(i.Size) : "") + "\n", Theme.MutedText, false);
            var o = row.Outcome;
            if (o != null)
            {
                var col = o.Status == OutcomeStatus.Cleaned ? Theme.Success : o.Status == OutcomeStatus.Failed ? Theme.Error : Theme.MutedText;
                Append(o.Message + "\n", col, true);
                if (o.Status == OutcomeStatus.Cleaned)
                {
                    if (o.Removed.Length > 0) Append("Removed: " + o.Removed + "\n", Theme.Success, false);
                    if (o.StillPresent.Length > 0) Append("Still in the file: " + o.StillPresent + " (not location, camera or author data)\n", Theme.MutedText, false);
                }
                foreach (var n in o.Notes) Append(n + "\n", Theme.MutedText, false);
                Append("\n", Theme.Text, false);
            }
            if (i.Problem != null) { Append(i.Problem + "\n", Theme.Warning, false); }
            else if (i.Findings.Count == 0) Append("No hidden personal data found in this file.\n", Theme.Success, false);
            else
            {
                Append(o != null && o.Status == OutcomeStatus.Cleaned && Mode != OutputMode.ReplaceOriginal ? "Found in the original:\n" : "Found in this file:\n", Theme.Text, true);
                foreach (var f in i.Findings.OrderBy(f => f.Kind))
                {
                    if (f.Kind == FindingKind.Location) Append("\u26A0 " + f.Label + ": " + f.Value + "\n", Theme.Warning, true);
                    else Append("   " + f.Label + ": " + f.Value + "\n", Theme.Text, false);
                }
            }
            foreach (var n in i.Notes) Append("   " + n + "\n", Theme.MutedText, false);            _details.SelectionStart = 0;
            _details.ScrollToCaret();
        }

        private void Append(string text, Color color, bool bold)
        {
            _details.SelectionStart = _details.TextLength;
            _details.SelectionLength = 0;
            _details.SelectionColor = color;
            _details.SelectionFont = new Font("Segoe UI" + (bold ? " Semibold" : ""), 9.5f);
            _details.AppendText(text);
        }

        private static string FormatSize(long b) => b >= 1 << 20 ? (b / 1048576.0).ToString("0.0") + " MB" : b >= 1024 ? (b / 1024.0).ToString("0") + " KB" : b + " bytes";

        private static string Plural(int n, string word) => n + " " + word + (n == 1 ? "" : "s");

        // ───────── state ─────────

        private void SetBusy(bool busy)
        {
            _busy = busy;
            UseWaitCursor = busy;
            Root.Enabled = !busy;
            if (!busy) UpdateButtons();
        }

        private void UpdateButtons()
        {
            var n = Pending().Count;
            _cleanBtn.Text = n > 0 ? "Clean " + Plural(n, "file") : "Clean";
            _cleanBtn.Enabled = n > 0 && !_busy;
            _inspectAgain.Enabled = _rows.Count > 0 && !_busy && !_sample;
            _clear.Enabled = _rows.Count > 0 && !_busy;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy) { e.Cancel = true; return; } // never close in the middle of writing files
            base.OnFormClosing(e);
        }
    }
}
