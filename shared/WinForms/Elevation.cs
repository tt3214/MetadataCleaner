using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows.Forms;

namespace WUH.Shared
{
    /// <summary>
    /// Administrator rights, requested only for a specific action the user chose, with an
    /// explanation first. Arguments passed to the elevated copy must never contain secrets.
    /// </summary>
    public static class Elevation
    {
        public static bool IsElevated
        {
            get
            {
                using (var identity = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>Explains why, asks, then starts an elevated copy. Returns true if it was started.</summary>
        public static bool OfferRestartElevated(IWin32Window owner, string appName, string why, string arguments = "")
        {
            var answer = MessageBox.Show(owner,
                why + "\n\nRestart " + appName + " as administrator? Windows will ask for permission.",
                "Administrator permission needed", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer != DialogResult.Yes) return false;
            return RestartElevated(arguments);
        }

        /// <summary>
        /// Starts an elevated copy straight away (Windows shows its permission prompt). Use only
        /// after the user has already confirmed the action. Returns true if it was started.
        /// </summary>
        public static bool RestartElevated(string arguments = "")
        {
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = arguments,
                });
                return true;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // the user said No to the UAC prompt
            {
                return false;
            }
        }
    }
}
