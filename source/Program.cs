using System;
using MetadataCleaner.UI;
using WUH.Shared;

namespace MetadataCleaner
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => UtilityForm.RunApp("Metadata Cleaner", () => new MainForm(args));
    }
}
