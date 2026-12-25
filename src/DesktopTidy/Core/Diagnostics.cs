using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace DesktopTidy.Core
{
    internal static class Diagnostics
    {
        private const string PreferencesKey = @"Software\DesktopTidy\Preferences";
        private static readonly object Sync = new object();
        private static string resolvedDataDirectory;
        internal static string DefaultDataDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopTidy"); }
        }
        internal static string ConfiguredDataDirectory
        {
            get
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(PreferencesKey))
                        return NormalizeDataPath(key == null ? null : key.GetValue("DataDirectory") as string);
                }
                catch { return null; }
            }
        }
        internal static string NormalizeDataPath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            try
            {
                string full = Path.GetFullPath(raw.Trim());
                if (!Path.IsPathRooted(full) || full.StartsWith("\\", StringComparison.Ordinal)) return null;
                string root = Path.GetPathRoot(full);
                if (!string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                    full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return full;
            }
            catch { return null; }
        }
        internal static bool SaveDataDirectory(string path)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(PreferencesKey))
                {
                    if (key == null) return false;
                    if (string.IsNullOrEmpty(path)) key.DeleteValue("DataDirectory", false);
                    else key.SetValue("DataDirectory", path, RegistryValueKind.String);
                }
                return true;
            }
            catch { return false; }
        }
        internal static bool IsCustomDataDirectory
        {
            get { return !string.Equals(DataDirectory, Path.GetFullPath(DefaultDataDirectory), StringComparison.OrdinalIgnoreCase); }
        }
        // Lock the active root directory once per process so in-flight writes never split across locations.
        internal static string DataDirectory
        {
            get
            {
                lock (Sync)
                {
                    if (resolvedDataDirectory != null) return resolvedDataDirectory;
                    string configured = ConfiguredDataDirectory;
                    if (configured != null)
                    {
                        try { Directory.CreateDirectory(configured); resolvedDataDirectory = configured; return resolvedDataDirectory; }
                        catch { /* Fall back safely when a custom drive/folder is temporarily unavailable. */ }
                    }
                    resolvedDataDirectory = Path.GetFullPath(DefaultDataDirectory);
                    return resolvedDataDirectory;
                }
            }
        }
        internal static void Log(Exception error)
        {
            if (error == null) return;
            try
            {
                lock (Sync)
                {
                    string file = Path.Combine(DataDirectory, "Prototype", "error.log");
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    if (File.Exists(file) && new FileInfo(file).Length > 262144)
                    {
                        string previous = file + ".1"; if (File.Exists(previous)) File.Delete(previous); File.Move(file, previous);
                    }
                    File.AppendAllText(file, DateTime.UtcNow.ToString("o") + " " + error + Environment.NewLine);
                }
            }
            catch (Exception failure) { Trace.WriteLine(failure); Trace.WriteLine(error); }
        }
        internal static void Export(string output)
        {
            // Export an explicit allowlist, not raw logs: paths, exception messages and notes stay local.
            var text = new StringBuilder();
            text.AppendLine("Desktop Tidy diagnostics v1 (no notes, paths or raw logs)");
            text.AppendLine("UTC: " + DateTime.UtcNow.ToString("o"));
            text.AppendLine("Build: " + typeof(Diagnostics).Assembly.GetName().Version);
            text.AppendLine("OS: " + Environment.OSVersion.Version);
            text.AppendLine("CLR: " + Environment.Version + "; 64-bit: " + Environment.Is64BitProcess);
            using (var process = Process.GetCurrentProcess())
            {
                text.AppendLine("Process uptime seconds: " + (DateTime.Now - process.StartTime).TotalSeconds.ToString("F0"));
                text.AppendLine("Host private MiB: " + (process.PrivateMemorySize64 / 1048576.0).ToString("F1"));
                text.AppendLine("Host CPU seconds: " + process.TotalProcessorTime.TotalSeconds.ToString("F2"));
                text.AppendLine("Host handles: " + process.HandleCount);
            }
            text.AppendLine("Memory and CPU above exclude WebView2 child processes.");
            try { text.AppendLine("WebView2: " + CoreWebView2Environment.GetAvailableBrowserVersionString()); }
            catch (Exception error) { text.AppendLine("WebView2 unavailable: " + error.GetType().Name); }
            foreach (var screen in Screen.AllScreens)
                text.AppendLine("Display: " + screen.Bounds.Width + "x" + screen.Bounds.Height + "; primary: " + screen.Primary);
            byte[] bytes = Encoding.UTF8.GetBytes(text.ToString());
            using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
        }
    }
}
