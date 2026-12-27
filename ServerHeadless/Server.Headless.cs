namespace Server
{
    public partial class Server
    {
        public void Start()
        {
            DbConnectionString = Environment.GetEnvironmentVariable("CHATAPP_SQL_CONNECTION") ?? "";
            StartServer();
            AddMessage("Server đang lắng nghe TCP port 9999.");
        }

        public void Stop() => StopServer();

        // Bỏ ký tự điều khiển để client không chèn được dòng log giả.
        private static void AddMessage(string text)
        {
            string clean = new(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
            Console.WriteLine($"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z] {clean}");
        }
    }
}
