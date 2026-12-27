using System.Runtime.InteropServices;

namespace Server
{
    internal static class Program
    {
        static int Main()
        {
            using var stop = new ManualResetEventSlim();
            void OnSignal(PosixSignalContext context) { context.Cancel = true; stop.Set(); }
            using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);
            using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);

            var server = new Server();
            try { server.Start(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Không khởi động được server: " + ex.Message);
                return 1;
            }
            stop.Wait();
            server.Stop();
            return 0;
        }
    }
}
