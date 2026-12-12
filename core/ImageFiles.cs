using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace FastImageViewer
{
    public static class ImageFiles
    {
        // Unix volumes can contain names that differ only by case, including macOS.
        public static readonly StringComparer PathComparer = Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        internal static readonly IComparer<string> NaturalOrder = Comparer<string>.Create(ComparePaths);

        public const string DialogFilter = "图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.wdp;*.jxr|所有文件|*.*";
        private static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".wdp", ".jxr"
        };

        public static bool IsSupported(string path)
        {
            return !String.IsNullOrWhiteSpace(path) && Extensions.Contains(System.IO.Path.GetExtension(path));
        }

        public static List<string> InDirectory(string path, CancellationToken cancellation = default(CancellationToken))
        {
            string full = Path.GetFullPath(path);
            string directory = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
            return ListDirectory(directory, cancellation);
        }

        internal static List<string> ListDirectory(string directory, CancellationToken cancellation)
        {
            // EnumerateFiles already yields distinct absolute file paths for an
            // absolute directory. Avoid probing every entry again with Directory.Exists.
            var results = new List<string>();
            AddDirectory(directory, results, null, cancellation);
            Sort(results, cancellation);
            return results;
        }

        private static void AddDirectory(string directory, List<string> results, HashSet<string> seen, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                cancellation.ThrowIfCancellationRequested();
                if (IsSupported(file) && (seen == null || seen.Add(file))) results.Add(file);
            }
        }

        public static List<string> FromPaths(IEnumerable<string> paths, CancellationToken cancellation = default(CancellationToken))
        {
            if (paths == null) throw new ArgumentNullException("paths");
            var results = new List<string>();
            var seen = new HashSet<string>(PathComparer);
            foreach (string path in paths)
            {
                cancellation.ThrowIfCancellationRequested();
                if (String.IsNullOrWhiteSpace(path)) continue;
                string fullPath = Path.GetFullPath(path);
                if (Directory.Exists(fullPath))
                    AddDirectory(fullPath, results, seen, cancellation);
                else if (IsSupported(fullPath) && seen.Add(fullPath)) results.Add(fullPath);
            }
            Sort(results, cancellation);
            return results;
        }

        private static void Sort(List<string> paths, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            paths.Sort(NaturalOrder);
            cancellation.ThrowIfCancellationRequested();
        }

        private static int ComparePaths(string left, string right)
        {
            // Paths are absolute and normalized. Compare the names in place so
            // sorting never allocates a pair of substrings for each comparison.
            int result = NaturalCompare(left, left.LastIndexOf(Path.DirectorySeparatorChar) + 1,
                right, right.LastIndexOf(Path.DirectorySeparatorChar) + 1);
            if (result != 0) return result;
            result = StringComparer.OrdinalIgnoreCase.Compare(left, right);
            return result != 0 ? result : StringComparer.Ordinal.Compare(left, right);
        }

        // Compare numeric runs without parsing integers, including arbitrarily long names.
        private static int NaturalCompare(string a, int i, string b, int j)
        {
            while (i < a.Length && j < b.Length)
            {
                if (a[i] >= '0' && a[i] <= '9' && b[j] >= '0' && b[j] <= '9')
                {
                    int endA = i, endB = j;
                    while (endA < a.Length && a[endA] >= '0' && a[endA] <= '9') endA++;
                    while (endB < b.Length && b[endB] >= '0' && b[endB] <= '9') endB++;
                    while (i < endA && a[i] == '0') i++;
                    while (j < endB && b[j] == '0') j++;
                    int size = (endA - i).CompareTo(endB - j);
                    if (size != 0) return size;
                    while (i < endA)
                    {
                        int digit = a[i++].CompareTo(b[j++]);
                        if (digit != 0) return digit;
                    }
                    i = endA; j = endB;
                }
                else
                {
                    char left = a[i++], right = b[j++];
                    if (left == right) continue;
                    int letter = Char.ToUpperInvariant(left).CompareTo(Char.ToUpperInvariant(right));
                    if (letter != 0) return letter;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
