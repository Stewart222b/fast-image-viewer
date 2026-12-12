using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace FastImageViewer
{
    // An explicit file can be shown before its directory is enumerated. Both
    // stages run on workers and publish complete lists, never mutate a live list.
    public sealed class ImageFileList
    {
        public List<string> Files { get; private set; }
        public int Index { get; private set; }
        public bool NeedsSiblings { get; private set; }
        private readonly string directory;
        private readonly DateTime? directoryStamp;

        private ImageFileList(List<string> files, int index = 0, bool needsSiblings = false,
            string directory = null, DateTime? directoryStamp = null)
        {
            Files = files;
            Index = index;
            NeedsSiblings = needsSiblings;
            this.directory = directory;
            this.directoryStamp = directoryStamp;
        }

        public static int Move(int index, int direction, int count)
        {
            return (int)Math.Max(0L, Math.Min(count - 1L, (long)index + direction));
        }

        public static ImageFileList Open(string[] paths, CancellationToken cancellation, ImageFileList previous = null)
        {
            cancellation.ThrowIfCancellationRequested();
            if (paths.Length == 1 && !String.IsNullOrWhiteSpace(paths[0]))
            {
                string path = Path.GetFullPath(paths[0]);
                if (ImageFiles.IsSupported(path) && File.Exists(path))
                {
                    // Finder can send a sequence of individual opens from one
                    // folder. Only reuse a complete, unchanged directory listing.
                    if (previous != null && previous.directoryStamp.HasValue &&
                        ImageFiles.PathComparer.Equals(Path.GetDirectoryName(path), previous.directory) &&
                        LastWrite(previous.directory) == previous.directoryStamp)
                    {
                        int index = previous.Files.BinarySearch(path, ImageFiles.NaturalOrder);
                        if (index >= 0)
                            return new ImageFileList(previous.Files, index, false, previous.directory, previous.directoryStamp);
                    }
                    return new ImageFileList(new List<string> { path }, 0, true);
                }
                if (Directory.Exists(path))
                    return ReadDirectory(path, null, cancellation);
            }
            return new ImageFileList(ImageFiles.FromPaths(paths, cancellation));
        }

        public ImageFileList WithSiblings(CancellationToken cancellation)
        {
            if (!NeedsSiblings) return this;
            string selected = Files[0];
            return ReadDirectory(Path.GetDirectoryName(selected), selected, cancellation) ?? this;
        }

        private static ImageFileList ReadDirectory(string directory, string selected, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var stamp = LastWrite(directory);
            var siblings = ImageFiles.ListDirectory(directory, cancellation);
            if (stamp != LastWrite(directory)) stamp = null;
            int index = selected == null ? 0 : siblings.BinarySearch(selected, ImageFiles.NaturalOrder);
            // A case-insensitive macOS volume may report different casing from Finder.
            if (index < 0 && File.Exists(selected))
                index = siblings.FindIndex(path => String.Equals(path, selected, StringComparison.OrdinalIgnoreCase));
            // If the file moved while scanning, keep the selected image on screen.
            return index < 0 ? null : new ImageFileList(siblings, index, false, directory, stamp);
        }

        private static DateTime? LastWrite(string directory)
        {
            var info = new DirectoryInfo(directory);
            return info.Exists ? (DateTime?)info.LastWriteTimeUtc : null;
        }
    }
}
