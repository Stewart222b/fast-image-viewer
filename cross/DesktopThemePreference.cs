using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace FastImageViewer.Desktop
{
    public enum DesktopThemeMode
    {
        System,
        Light,
        Dark
    }

    public sealed class DesktopThemePreference
    {
        private readonly string path;

        public static string DefaultPath { get; } = GetDefaultPath();

        public DesktopThemePreference(string path = null)
        {
            this.path = path ?? DefaultPath;
        }

        public DesktopThemeMode Load()
        {
            try
            {
                string value = File.ReadAllText(path).Trim();
                if (Enum.TryParse(value, true, out DesktopThemeMode mode) && Enum.IsDefined(typeof(DesktopThemeMode), mode))
                    return mode;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }

            return DesktopThemeMode.System;
        }

        public bool Save(DesktopThemeMode mode)
        {
            if (!Enum.IsDefined(typeof(DesktopThemeMode), mode)) return false;

            string temporaryPath = null;
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(directory)) directory = Directory.GetCurrentDirectory();
                Directory.CreateDirectory(directory);
                temporaryPath = Path.Combine(directory, ".desktop-theme-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(temporaryPath, mode.ToString());
                File.Move(temporaryPath, path, true);
                temporaryPath = null;
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
            finally
            {
                if (temporaryPath != null)
                {
                    try { File.Delete(temporaryPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SecurityException) { }
                }
            }
        }

        private static string GetDefaultPath()
        {
            string basePath;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                basePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support");
            else
                basePath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(basePath, "FastImageViewer", "desktop-theme.txt");
        }
    }
}
