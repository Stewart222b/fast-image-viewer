using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace FastImageViewer.Desktop
{
    public sealed class DesktopResidentPreference
    {
        private readonly string path;
        public static string DefaultPath { get; } = GetDefaultPath();

        public DesktopResidentPreference(string path = null) { this.path = path ?? DefaultPath; }

        public bool Load()
        {
            try { return string.Equals(File.ReadAllText(path).Trim(), "true", StringComparison.OrdinalIgnoreCase); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            return false;
        }

        public bool Save(bool enabled)
        {
            string temporaryPath = null;
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(directory)) directory = Directory.GetCurrentDirectory();
                Directory.CreateDirectory(directory);
                temporaryPath = Path.Combine(directory, ".keep-running-on-close-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(temporaryPath, enabled ? "true" : "false");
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
            string basePath = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(basePath, "FastImageViewer", "keep-running-on-close.txt");
        }
    }
}
