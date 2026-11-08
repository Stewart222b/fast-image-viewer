using FastImageViewer.Desktop;

namespace FastImageViewer.CrossTests
{
    internal static class MacActivationTests
    {
        internal static void RunAll()
        {
            string[] args = { "/startup/image.png" };
            var coldStart = new DesktopActivation(args);
            Check(coldStart.QueueFileActivation(new[] { "/finder/image.jpg" }) == null,
                "startup activation must wait for the window");
            Check(Equal(coldStart.MarkWindowOpened(), "/finder/image.jpg"),
                "Finder activation must take precedence over command-line startup arguments");

            var commandLine = new DesktopActivation(args);
            Check(Equal(commandLine.MarkWindowOpened(), "/startup/image.png"),
                "command-line arguments must open when there is no file activation");
            Check(Equal(commandLine.QueueFileActivation(new[] { "/finder/second.png" }), "/finder/second.png"),
                "activation for an already-open window must be delivered immediately");
            Check(commandLine.MarkWindowOpened().Length == 0,
                "opening the window again must not replay startup arguments");

            var earlySecondActivation = new DesktopActivation(args);
            earlySecondActivation.QueueFileActivation(new[] { "/finder/first.png" });
            earlySecondActivation.QueueFileActivation(new[] { "/finder/latest.png" });
            Check(Equal(earlySecondActivation.MarkWindowOpened(), "/finder/latest.png"),
                "the latest early activation must not be overwritten by startup arguments");
        }

        private static bool Equal(string[] actual, string expected)
        {
            return actual != null && actual.Length == 1 && actual[0] == expected;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new System.Exception(message);
        }
    }
}
