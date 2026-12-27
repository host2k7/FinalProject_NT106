namespace Server
{
    // Phần giao diện, chỉ dùng cho bản WinForms.
    public partial class Server : Form
    {
        public Server()
        {
            InitializeComponent();
            Connect();
        }

        private void Connect()
        {
            try
            {
                DbConnectionString = Environment.GetEnvironmentVariable("CHATAPP_SQL_CONNECTION")
                    ?? @"Server=(localdb)\MSSQLLocalDB;Database=ChatApp;Integrated Security=True;TrustServerCertificate=True;";
                StartServer();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không khởi động được server: " + ex.Message,
                    "Lỗi server", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void AddMessage(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => AddMessage(text)));
                return;
            }
            listView1.Items.Add(new ListViewItem(text));
        }

        private void sendbtn_Click(object sender, EventArgs e) => clienttxtbox.Clear();

        private void Server_FormClosed(object? sender, FormClosedEventArgs e) => StopServer();
    }
}
