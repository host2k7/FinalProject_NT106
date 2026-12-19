namespace SampleChatApp
{
    internal static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            ApplicationConfiguration.Initialize();
            Ui.DocumentViewer.CleanupStale();
            Application.ApplicationExit += (_, _) => Ui.DocumentViewer.CleanupOwn();
            Application.Run(new Start());
        }
    }
}