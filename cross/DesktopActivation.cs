namespace FastImageViewer.Desktop
{
    // Holds file-open events received before the native window has finished opening.
    public sealed class DesktopActivation
    {
        private readonly string[] commandLine;
        private string[] pending;
        private bool opened;

        public DesktopActivation(string[] commandLine)
        {
            this.commandLine = commandLine ?? new string[0];
        }

        public string[] QueueFileActivation(string[] paths)
        {
            if (paths == null || paths.Length == 0) return null;
            if (!opened)
            {
                pending = paths;
                return null;
            }
            return paths;
        }

        public string[] MarkWindowOpened()
        {
            if (opened) return new string[0];
            opened = true;
            string[] initial = pending ?? commandLine;
            pending = null;
            return initial;
        }
    }
}
