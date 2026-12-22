using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WUH.Shared
{
    public enum StatusKind
    {
        Info,
        Progress,
        Success,
        Warning,
        Error,
    }

    /// <summary>
    /// Colour tokens from the Windows Utility Hub design system (docs/DESIGN_SYSTEM.md).
    /// The same values are used by the website so the apps and the site look like one family.
    /// </summary>
    public sealed class Theme
    {
        public bool IsDark { get; private set; }
        public Color Background { get; private set; }
        public Color Surface { get; private set; }
        public Color Text { get; private set; }
        public Color MutedText { get; private set; }
        public Color Border { get; private set; }
        public Color InputBackground { get; private set; }
        public Color Primary { get; private set; }
        public Color PrimaryHover { get; private set; }
        public Color OnPrimary { get; private set; }

        public Color Success { get; private set; }
        public Color Warning { get; private set; }
        public Color Error { get; private set; }
        public Color Info { get; private set; }
        public Color SuccessBackground { get; private set; }
        public Color WarningBackground { get; private set; }
        public Color ErrorBackground { get; private set; }
        public Color InfoBackground { get; private set; }

        public static readonly Theme Light = new Theme
        {
            IsDark = false,
            Background = Hex("#FFFFFF"),
            Surface = Hex("#F4F6F9"),
            Text = Hex("#111827"),
            MutedText = Hex("#4B5563"),
            Border = Hex("#D1D5DB"),
            InputBackground = Hex("#FFFFFF"),
            Primary = Hex("#2563EB"),
            PrimaryHover = Hex("#1D4ED8"),
            OnPrimary = Hex("#FFFFFF"),
            Success = Hex("#15803D"),
            Warning = Hex("#B45309"),
            Error = Hex("#B91C1C"),
            Info = Hex("#1D4ED8"),
            SuccessBackground = Hex("#ECFDF3"),
            WarningBackground = Hex("#FFFBEB"),
            ErrorBackground = Hex("#FEF2F2"),
            InfoBackground = Hex("#EFF6FF"),
        };

        public static readonly Theme Dark = new Theme
        {
            IsDark = true,
            Background = Hex("#1B1D22"),
            Surface = Hex("#24272E"),
            Text = Hex("#F3F4F6"),
            MutedText = Hex("#A1A7B3"),
            Border = Hex("#3A3F4B"),
            InputBackground = Hex("#2A2E36"),
            Primary = Hex("#3B82F6"),
            PrimaryHover = Hex("#60A5FA"),
            OnPrimary = Hex("#FFFFFF"),
            Success = Hex("#4ADE80"),
            Warning = Hex("#FBBF24"),
            Error = Hex("#F87171"),
            Info = Hex("#93C5FD"),
            SuccessBackground = Hex("#12291D"),
            WarningBackground = Hex("#2B2210"),
            ErrorBackground = Hex("#2E1618"),
            InfoBackground = Hex("#172338"),
        };

        /// <summary>
        /// Follows the Windows "app mode" setting (Settings → Personalization → Colors).
        /// The WUH_THEME environment variable (light|dark) overrides it, for screenshots and testing.
        /// </summary>
        public static Theme FromWindowsSetting()
        {
            var forced = Environment.GetEnvironmentVariable("WUH_THEME");
            if (string.Equals(forced, "light", StringComparison.OrdinalIgnoreCase)) return Light;
            if (string.Equals(forced, "dark", StringComparison.OrdinalIgnoreCase)) return Dark;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key?.GetValue("AppsUseLightTheme") is int light && light == 0)
                        return Dark;
                }
            }
            catch
            {
                // Fall back to light if the setting cannot be read.
            }
            return Light;
        }

        public Color StatusForeground(StatusKind kind)
        {
            switch (kind)
            {
                case StatusKind.Success: return Success;
                case StatusKind.Warning: return Warning;
                case StatusKind.Error: return Error;
                case StatusKind.Progress:
                case StatusKind.Info:
                default: return Info;
            }
        }

        public Color StatusBackground(StatusKind kind)
        {
            switch (kind)
            {
                case StatusKind.Success: return SuccessBackground;
                case StatusKind.Warning: return WarningBackground;
                case StatusKind.Error: return ErrorBackground;
                default: return InfoBackground;
            }
        }

        /// <summary>Asks Windows to draw a dark title bar to match the dark theme (Windows 10 20H1+ / 11).</summary>
        public void ApplyTitleBar(IntPtr hwnd)
        {
            if (!IsDark) return;
            try
            {
                var on = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int)); // pre-20H1 attribute id
            }
            catch
            {
                // Cosmetic only.
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private static Color Hex(string hex) => ColorTranslator.FromHtml(hex);
    }
}
