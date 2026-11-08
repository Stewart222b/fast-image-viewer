using System;
using System.IO;
using FastImageViewer.Desktop;

namespace FastImageViewer.CrossTests
{
    internal static class ThemePreferenceTests
    {
        public static void RunAll(string artifacts)
        {
            string root = Path.Combine(Path.GetFullPath(artifacts), "theme-preference-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                TestRoundTrip(root);
                TestUnknownAndMissing(root);
                TestUnwritablePath(root);
            }
            finally
            {
                try { Directory.Delete(root, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void TestRoundTrip(string root)
        {
            string path = Path.Combine(root, "roundtrip", "desktop-theme.txt");
            var preference = new DesktopThemePreference(path);
            foreach (DesktopThemeMode mode in new[] { DesktopThemeMode.System, DesktopThemeMode.Light, DesktopThemeMode.Dark })
            {
                Check(preference.Save(mode), "save " + mode);
                Check(preference.Load() == mode, "load " + mode);
            }
        }

        private static void TestUnknownAndMissing(string root)
        {
            string missing = Path.Combine(root, "missing", "desktop-theme.txt");
            var preference = new DesktopThemePreference(missing);
            Check(preference.Load() == DesktopThemeMode.System, "missing preference defaults to System");
            Directory.CreateDirectory(Path.GetDirectoryName(missing));
            File.WriteAllText(missing, "ultraviolet");
            Check(preference.Load() == DesktopThemeMode.System, "unknown preference defaults to System");
        }

        private static void TestUnwritablePath(string root)
        {
            string parentFile = Path.Combine(root, "not-a-directory");
            File.WriteAllText(parentFile, "block");
            var preference = new DesktopThemePreference(Path.Combine(parentFile, "desktop-theme.txt"));
            Check(!preference.Save(DesktopThemeMode.Dark), "save below a file returns false");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
