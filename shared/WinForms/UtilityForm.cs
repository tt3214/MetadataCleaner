using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace WUH.Shared
{
    /// <summary>
    /// Base window for Windows Utility Hub tools (docs/DESIGN_SYSTEM.md): header with icon, title and
    /// subtitle, a single content column, design-system buttons and a footer. Follows the Windows
    /// light/dark setting. Each tool embeds its icon as the resource "App.ico".
    /// Source is shared at compile time; every tool still builds to one standalone .exe.
    /// </summary>
    public class UtilityForm : Form
    {
        protected readonly Theme Theme;
        protected readonly float UiScale;
        protected readonly int ContentWidth;
        protected readonly TableLayoutPanel Root;
        protected readonly Label Subtitle;

        public UtilityForm(string title, string subtitle, int contentWidth = 420)
        {
            Theme = Theme.FromWindowsSetting();
            UiScale = DeviceDpi / 96f;
            ContentWidth = S(contentWidth);

            Text = title + (Elevation.IsElevated ? " (Administrator)" : "");
            Icon = LoadAppIcon();
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.None; // fonts are in points; pixel sizes go through S()
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Theme.Background;
            ForeColor = Theme.Text;

            Root = new TableLayoutPanel
            {
                ColumnCount = 1,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(S(24), S(20), S(24), S(16)),
            };
            Root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ContentWidth));

            var header = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, S(14)) };
            header.Controls.Add(new PictureBox
            {
                Image = LoadAppIconBitmap(S(40)),
                SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(S(40), S(40)),
                Margin = new Padding(0, 0, S(12), 0),
            }, 0, 0);
            var titles = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            titles.Controls.Add(new Label { Text = title, Font = new Font("Segoe UI Semibold", 15f), AutoSize = true, Margin = Padding.Empty, UseMnemonic = false });
            Subtitle = new Label
            {
                Text = subtitle,
                AutoSize = true,
                MaximumSize = new Size(ContentWidth - S(52), 0),
                ForeColor = Theme.MutedText,
                Margin = Padding.Empty,
                UseMnemonic = false,
            };
            titles.Controls.Add(Subtitle);
            header.Controls.Add(titles, 1, 0);
            Root.Controls.Add(header);
            Controls.Add(Root);
        }

        protected int S(int px) => (int)Math.Round(px * UiScale);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle);
        }

        // ── building blocks ──

        protected Label FieldLabel(string text) => new Label
        {
            Text = text,
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 9.75f),
            ForeColor = Theme.Text,
            Margin = new Padding(0, S(6), 0, S(4)),
            UseMnemonic = false,
        };

        protected Label HintLabel(string text) => new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            ForeColor = Theme.MutedText,
            Font = new Font("Segoe UI", 8.75f),
            Margin = new Padding(0, S(4), 0, S(6)),
            UseMnemonic = false,
        };

        protected CheckBox Option(string text) => new CheckBox
        {
            Text = text,
            AutoSize = true,
            ForeColor = Theme.Text,
            Margin = new Padding(0, S(2), 0, S(2)),
        };

        protected Button PrimaryButton(string text, int width = 112)
        {
            var b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Primary,
                ForeColor = Theme.OnPrimary,
                Font = new Font("Segoe UI Semibold", 9.75f),
                Size = new Size(S(width), S(34)),
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Theme.PrimaryHover;
            b.FlatAppearance.MouseDownBackColor = Theme.PrimaryHover;
            // Disabled: drop the accent colour so it clearly looks unavailable in both themes.
            b.EnabledChanged += (s, e) =>
            {
                b.BackColor = b.Enabled ? Theme.Primary : Theme.Surface;
                b.ForeColor = b.Enabled ? Theme.OnPrimary : Theme.MutedText;
                b.FlatAppearance.BorderSize = b.Enabled ? 0 : 1;
                b.FlatAppearance.BorderColor = Theme.Border;
                b.Cursor = b.Enabled ? Cursors.Hand : Cursors.Default;
            };
            return b;
        }

        protected Button SecondaryButton(string text, int width = 96)
        {
            var b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Surface,
                ForeColor = Theme.Text,
                Size = new Size(S(width), S(34)),
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderColor = Theme.Border;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = Theme.Border;
            // Disabled: flat background, no border fill, so it clearly looks unavailable in both themes.
            b.EnabledChanged += (s, e) =>
            {
                b.BackColor = b.Enabled ? Theme.Surface : Theme.Background;
                b.FlatAppearance.BorderColor = b.Enabled ? Theme.Border : Theme.Surface;
            };
            return b;
        }

        /// <summary>A right-aligned row of buttons; the first button is placed right-most.</summary>
        protected FlowLayoutPanel ButtonRow(params Button[] rightToLeft)
        {
            var row = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                WrapContents = false,
                Margin = Padding.Empty,
                MinimumSize = new Size(ContentWidth, 0),
            };
            for (var i = 0; i < rightToLeft.Length; i++)
            {
                // Right-to-left flow: the gap belongs on the right of every button after the first.
                rightToLeft[i].Margin = new Padding(0, 0, i == 0 ? 0 : S(8), 0);
                row.Controls.Add(rightToLeft[i]);
            }
            return row;
        }

        protected StatusPanel NewStatusPanel() =>
            new StatusPanel(Theme, ContentWidth, UiScale) { Margin = new Padding(0, S(12), 0, S(14)) };

        protected Label FooterLabel(string text) => new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            ForeColor = Theme.MutedText,
            Font = new Font("Segoe UI", 8.25f),
            Margin = new Padding(0, S(14), 0, 0),
            UseMnemonic = false,
        };

        public static string Version
        {
            get
            {
                var v = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static Icon LoadAppIcon()
        {
            using (var s = AppIconStream())
                return s == null ? SystemIcons.Application : new Icon(s);
        }

        public static Bitmap LoadAppIconBitmap(int size)
        {
            using (var s = AppIconStream())
            {
                if (s == null) return SystemIcons.Application.ToBitmap();
                using (var icon = new Icon(s, new Size(size, size)))
                    return icon.ToBitmap();
            }
        }

        private static Stream AppIconStream() =>
            (Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()).GetManifestResourceStream("App.ico");

        /// <summary>Standard start-up: visual styles and a crash dialog that never shows exception messages.</summary>
        public static void RunApp(string appName, Func<Form> createForm)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            void Crash(Exception ex)
            {
                MessageBox.Show(
                    appName + " ran into an unexpected problem and needs to close.\n\nDetails: " +
                    (ex?.GetType().Name ?? "Unknown error") + "\n\nPlease report this on the project's GitHub page.",
                    appName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.Exit(1);
            }
            Application.ThreadException += (s, e) => Crash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception);
            Application.Run(createForm());
        }
    }
}
