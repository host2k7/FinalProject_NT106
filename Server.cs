using ChatProtocol;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace Server
{
    public partial class Server : Form
    {
        private readonly object sessionsLock = new();
        private readonly List<ChatSession> sessions = new();
        private readonly Dictionary<int, ActiveRoom> activeRooms = new();
        private Socket? server;
        private volatile bool closing;

        private const int PasswordIterations = 600_000;
        private const int PasswordSaltSize = 16;
        private const int PasswordHashSize = 32;

        // Hàm băm mật khẩu
        private static string HashPassword(string password)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(PasswordSaltSize);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
                password,
                salt,
                PasswordIterations,
                HashAlgorithmName.SHA256,
                PasswordHashSize);

            // Lưu cả thuật toán, số vòng, salt và hash để đăng nhập có thể kiểm tra lại.
            return $"pbkdf2-sha256${PasswordIterations}" +
                   $"${Convert.ToBase64String(salt)}" +
                   $"${Convert.ToBase64String(hash)}";
        }

        private static bool VerifyPassword(string password, string storedValue)
        {
            string[] parts = storedValue.Split('$');
            if (parts.Length != 4 ||
                parts[0] != "pbkdf2-sha256" ||
                !int.TryParse(parts[1], out int iterations) ||
                iterations < 100_000 ||
                iterations > 2_000_000)
            {
                return false;
            }

            try
            {
                byte[] salt = Convert.FromBase64String(parts[2]);
                byte[] expectedHash = Convert.FromBase64String(parts[3]);

                if (salt.Length != PasswordSaltSize ||
                    expectedHash.Length != PasswordHashSize)
                {
                    return false;
                }

                byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
                    password,
                    salt,
                    iterations,
                    HashAlgorithmName.SHA256,
                    expectedHash.Length);

                return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        // Khởi tạo server và bắt đầu lắng nghe client.
        public Server()
        {
            InitializeComponent();
            Connect();
        }

        // Mở socket server và bắt đầu nhận kết nối.
        private string DbConnectionString = "";
        private static readonly string UploadsDir = Path.Combine(AppContext.BaseDirectory, "uploads");

        private void Connect()
        {
            try
            {
<<<<<<< HEAD
                DbConnectionString = "Server=tcp:sampledatabase-myproject.database.windows.net,1433;Initial Catalog=SampleDatabase;Persist Security Info=False;User ID=adminyouguess;Password=H@ck3rmutr@ng!@#;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;";
=======
                DbConnectionString = Environment.GetEnvironmentVariable("CHATAPP_SQL_CONNECTION") is { Length: > 0 } cs
                    ? cs
                    : @"Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=ChatApp;Integrated Security=True;Trust Server Certificate=True";
>>>>>>> origin/main
                Directory.CreateDirectory(UploadsDir);

                if (string.IsNullOrWhiteSpace(DbConnectionString))
                    throw new InvalidOperationException(
                        "Chưa cấu hình CHATAPP_SQL_CONNECTION.");

                EnsureChatTables();
                EnsureGroupTables();

                server = new Socket(AddressFamily.InterNetwork,
                    SocketType.Stream, ProtocolType.Tcp);
                server.Bind(new IPEndPoint(IPAddress.Any, 9999));
                server.Listen(100);
                new Thread(ListenForClients) { IsBackground = true }.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không khởi động được server: " + ex.Message,
                    "Lỗi server", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Chấp nhận client mới và tạo luồng xử lý.
        private void ListenForClients()
        {
            while (!closing && server != null)
            {
                try
                {
                    Socket client = server.Accept();
                    new Thread(() => HandleClient(client)) { IsBackground = true }.Start();
                }
                catch
                {
                    if (!closing) AddMessage("Lỗi khi nhận kết nối client.");
                    break;
                }
            }
        }

        // Xác thực client và xử lý các lệnh chat.
        private void HandleClient(Socket client)
        {
            ChatSession? session = null;
            try
            {
                var stream = new NetworkStream(client, ownsSocket: false);
                // Đọc dòng đầu trước khi tạo StreamReader để byte thô của file không bị đọc lố vào buffer.
                string firstLine = FileFraming.ReadHeaderLine(stream) ?? "";
                using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

                int separator = firstLine.IndexOf('|');
                if (separator <= 0)
                {
                    writer.WriteLine("DENIED");
                    return;
                }

                string command = firstLine[..separator];
                string payload = firstLine[(separator + 1)..];
                if (command is "FILE_UP" or "FILE_GET")
                {
                    client.ReceiveTimeout = 30_000; // client treo giữa chừng không giữ thread mãi
                    if (command == "FILE_UP") HandleFileUpload(stream, writer, payload);
                    else HandleFileDownload(stream, writer, payload);
                    return;
                }
                if (command != "AUTH")
                {
                    writer.WriteLine(ProcessSingleRequest(command, payload));
                    return;
                }

                Credentials credentials;
                try { credentials = DecodePayload<Credentials>(payload); }
                catch { writer.WriteLine("DENIED"); return; }

                if (!ValidateCredentials(credentials.Email, credentials.Password))
                {
                    writer.WriteLine("DENIED");
                    return;
                }

                session = new ChatSession(client, credentials.Email, writer);
                lock (sessionsLock) sessions.Add(session);
                session.Send("OK|AUTH");
                AddMessage($"{session.Email} đã kết nối.");

                string? line;
                while (!closing && (line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("JOIN|", StringComparison.Ordinal) &&
                        int.TryParse(line.AsSpan(5), out int conversationId))
                    {
                        if (TryGetConversationMembers(
                            conversationId, session.Email, out List<string> members))
                        {
                            bool created = false;
                            lock (sessionsLock)
                            {
                                if (!activeRooms.ContainsKey(conversationId))
                                {
                                    activeRooms[conversationId] = new ActiveRoom(members);
                                    created = true;
                                }
                                session.ConversationId = conversationId;
                            }

                            if (created)
                                AddMessage($"Conversation {conversationId}: phòng chat được mở.");
                            MarkRead(conversationId, session.Email, upToMessageId: null);
                            session.Send("OK|JOIN");
                        }
                        else session.Send("DENIED");
                    }
                    else if (line.StartsWith("MSG|", StringComparison.Ordinal))
                    {
                        int? currentConversationId;
                        lock (sessionsLock) currentConversationId = session.ConversationId;
                        if (currentConversationId == null ||
                            !CanJoinConversation(currentConversationId.Value, session.Email))
                        {
                            session.Send("DENIED");
                            continue;
                        }

                        string message = line[4..];
                        if (string.IsNullOrWhiteSpace(message)) continue;
                        var (messageId, sentAt) = SaveMessage(currentConversationId.Value, session.Email, message);
                        AddMessage($"{session.Email}: {message}");
                        PushToParticipants(currentConversationId.Value, messageId,
                            $"MSG|{currentConversationId.Value}|{session.Email}|{FormatUtc(sentAt)}|{message}");
                    }
                }
            }
            catch (Exception ex)
            {
                AddMessage("Lỗi xử lý client: " + ex.Message);
            }
            finally
            {
                if (session != null)
                {
                    List<int> removedRooms;
                    lock (sessionsLock)
                    {
                        sessions.Remove(session);
                        removedRooms = RemoveInactiveRoomsLocked();
                    }

                    AddMessage($"{session.Email} đã ngắt kết nối.");
                    foreach (int roomId in removedRooms)
                        AddMessage($"Conversation {roomId}: phòng chat đã đóng vì mọi thành viên đều thoát app.");
                }
                try { client.Close(); } catch { }
            }
        }

        // Xử lý một yêu cầu ngắn trên một kết nối riêng: đăng ký, đăng nhập,
        // tải danh bạ, lấy/tạo conversation hoặc tải lịch sử.
        private string ProcessSingleRequest(string command, string payload)
        {
            try
            {
                switch (command)
                {
                    case "REGISTER":
                        return RegisterAccount(DecodePayload<RegistrationRequest>(payload));

                    case "LOGIN":
                    {
                        Credentials request = DecodePayload<Credentials>(payload);
                        return ValidateCredentials(request.Email, request.Password)
                            ? "OK|LOGIN"
                            : "ERR|INVALID_CREDENTIALS";
                    }

                    case "CONTACTS":
                    {
                        Credentials request = DecodePayload<Credentials>(payload);
                        if (!ValidateCredentials(request.Email, request.Password))
                            return "ERR|INVALID_CREDENTIALS";
                        return EncodeData(GetAllContacts(request.Email));
                    }
<<<<<<< HEAD
=======

>>>>>>> origin/main
                    case "GROUP_CREATE":
                        return HandleGroupCreate(payload);

                    case "FRIEND_REQUESTS":
                    {
                        Credentials request = DecodePayload<Credentials>(payload);
                        if (!ValidateCredentials(request.Email, request.Password))
                            return "ERR|INVALID_CREDENTIALS";
                        return EncodeData(GetPendingFriendRequests(request.Email));
                    }

                    case "FRIEND_SEND":
                    {
                        FriendSendRequest request = DecodePayload<FriendSendRequest>(payload);
                        if (!ValidateCredentials(request.Email, request.Password))
                            return "ERR|INVALID_CREDENTIALS";
                        return SendFriendRequest(
                            request.Email, request.Username, request.Nametag);
                    }

                    case "FRIEND_ACCEPT":
                    case "FRIEND_REJECT":
                    {
                        FriendRequestAction request = DecodePayload<FriendRequestAction>(payload);
                        if (!ValidateCredentials(request.Email, request.Password))
                            return "ERR|INVALID_CREDENTIALS";
                        bool accepted = command == "FRIEND_ACCEPT";
                        return RespondToFriendRequest(
                            request.Email, request.RequesterEmail, accepted);
                    }

                    case "PROFILE":
                    {
                        Credentials request = DecodePayload<Credentials>(payload);
                        if (!ValidateCredentials(request.Email, request.Password))
                            return "ERR|INVALID_CREDENTIALS";
                        ProfileResponse? profile = GetAccountProfile(request.Email);
                        return profile == null ? "ERR|NOT_FOUND" : EncodeData(profile);
                    }

                    case "GETCONV":
                    {
                        ConversationRequest request = DecodePayload<ConversationRequest>(payload);
                        if (!ValidateCredentials(request.Email, request.Password))
                            return "ERR|INVALID_CREDENTIALS";
                        if (!AccountExists(request.OtherEmail))
                            return "ERR|CONTACT_NOT_FOUND";
                        if (!AreAcceptedFriends(request.Email, request.OtherEmail))
                            return "ERR|NOT_FRIENDS";
                        int id = GetOrCreateConversation(request.Email, request.OtherEmail);
                        return $"CONV|{id}";
                    }

                    case "HISTORY":
                    {
                        HistoryRequest request = DecodePayload<HistoryRequest>(payload);
                        if (!ValidateCredentials(request.Email, request.Password) ||
                            !CanJoinConversation(request.ConversationId, request.Email))
                            return "ERR|DENIED";
                        return EncodeData(GetConversationMessages(request.ConversationId));
                    }

                    default:
                        return "ERR|UNKNOWN_COMMAND";
                }
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                return "ERR|ALREADY_USED";
            }
            catch (Exception ex)
            {
                AddMessage($"Lỗi yêu cầu {command}: {ex.Message}");
                return "ERR|SERVER";
            }
        }

        // FILE_UP: header -> READY -> đúng Size byte -> OK|FILE|<id>, rồi báo cho phòng chat.
        private void HandleFileUpload(Stream stream, StreamWriter writer, string payload)
        {
            FileUploadRequest req;
            try { req = DecodePayload<FileUploadRequest>(payload); }
            catch { writer.WriteLine("ERR|INVALID_INPUT"); return; }

            if (!ValidateCredentials(req.Email, req.Password)) { writer.WriteLine("ERR|INVALID_CREDENTIALS"); return; }
            if (!CanJoinConversation(req.ConversationId, req.Email)) { writer.WriteLine("ERR|DENIED"); return; }

            // Chỉ giữ tên file, bỏ mọi đường dẫn client gửi lên.
            string name = Path.GetFileName(req.FileName.Trim());
            // Ký tự điều khiển (\n...) trong tên sẽ chèn được dòng lệnh giả vào kết nối chat của người nhận.
            if (name.Length == 0 || name.Length > 255 || name.Any(char.IsControl))
            { writer.WriteLine("ERR|INVALID_INPUT"); return; }
            if (req.Size <= 0 || req.Size > FileFraming.MaxFileSize) { writer.WriteLine("ERR|INVALID_SIZE"); return; }

            string email = req.Email.Trim();
            string fileId = Guid.NewGuid().ToString("N");
            string finalPath = Path.Combine(UploadsDir, fileId);
            string partPath = finalPath + ".part";
            bool saved = false;
            long messageId;
            DateTime sentAt;

            writer.WriteLine("READY");
            try
            {
                using (var fs = File.Create(partPath))
                    FileFraming.CopyExactly(stream, fs, req.Size);
                File.Move(partPath, finalPath);
                (messageId, sentAt) = SaveFileMessage(req.ConversationId, email, fileId, name, req.Size);
                saved = true;
            }
            finally
            {
                if (File.Exists(partPath)) File.Delete(partPath);
                if (!saved && File.Exists(finalPath)) File.Delete(finalPath);
            }

            writer.WriteLine($"OK|FILE|{fileId}");
            AddMessage($"{email} gửi file {name} ({req.Size} byte).");
            PushToParticipants(req.ConversationId, messageId,
                $"FILE|{req.ConversationId}|{email}|{FormatUtc(sentAt)}|{fileId}|{req.Size}|{name}");
        }

        // FILE_GET: OK|<size> rồi byte thô, hoặc ERR|...
        private void HandleFileDownload(Stream stream, StreamWriter writer, string payload)
        {
            FileDownloadRequest req;
            try { req = DecodePayload<FileDownloadRequest>(payload); }
            catch { writer.WriteLine("ERR|INVALID_INPUT"); return; }

            if (!ValidateCredentials(req.Email, req.Password)) { writer.WriteLine("ERR|INVALID_CREDENTIALS"); return; }

            int? conversationId;
            using (var con = new SqlConnection(DbConnectionString))
            using (var cmd = new SqlCommand(
                "SELECT conversation_id FROM dbo.ConversationFiles WHERE file_id = @id;", con))
            {
                cmd.Parameters.Add("@id", SqlDbType.NVarChar, 32).Value = req.FileId;
                con.Open();
                conversationId = cmd.ExecuteScalar() as int?;
            }

            // Đường dẫn chỉ dựng từ id đã khớp trong DB (GUID), không từ chuỗi tùy ý của client.
            string path = Path.Combine(UploadsDir, req.FileId);
            if (conversationId == null || !File.Exists(path)) { writer.WriteLine("ERR|NOT_FOUND"); return; }
            if (!CanJoinConversation(conversationId.Value, req.Email)) { writer.WriteLine("ERR|DENIED"); return; }

            using var fs = File.OpenRead(path);
            writer.WriteLine($"OK|{fs.Length}");
            fs.CopyTo(stream);
        }

        private (long MessageId, DateTime SentAt) SaveFileMessage(
            int conversationId, string email, string fileId, string name, long size)
        {
            using var con = new SqlConnection(DbConnectionString);
            con.Open();
            using var tx = con.BeginTransaction();
            using var cmd = new SqlCommand("""
                INSERT INTO dbo.ConversationFiles (file_id, conversation_id, sender_email, file_name, file_size)
                VALUES (@fileId, @convId, @email, @name, @size);
                UPDATE dbo.Conversations SET messages = N'[File] ' + @name WHERE conversation_id = @convId;
                INSERT INTO dbo.ConversationMessages (conversation_id, sender_email, message_text, file_id)
                OUTPUT inserted.message_id, inserted.sent_at
                VALUES (@convId, @email, @name, @fileId);
                """, con, tx);
            cmd.Parameters.Add("@fileId", SqlDbType.NVarChar, 32).Value = fileId;
            cmd.Parameters.Add("@convId", SqlDbType.Int).Value = conversationId;
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email;
            cmd.Parameters.Add("@name", SqlDbType.NVarChar, 260).Value = name;
            cmd.Parameters.Add("@size", SqlDbType.BigInt).Value = size;
            var result = ReadInserted(cmd);
            tx.Commit();
            return result;
        }

        // Đọc dòng OUTPUT inserted.message_id, inserted.sent_at.
        private static (long, DateTime) ReadInserted(SqlCommand cmd)
        {
            using var reader = cmd.ExecuteReader();
            reader.Read();
            return (reader.GetInt64(0), reader.GetDateTime(1));
        }

        // sent_at lưu bằng SYSUTCDATETIME() nhưng đọc ra Kind=Unspecified: đánh dấu UTC để chuỗi có hậu tố Z.
        private static string FormatUtc(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("o");

        // Đánh dấu user đã đọc tới upToMessageId (null = tin mới nhất). Không bao giờ lùi lại.
        private void MarkRead(int conversationId, string email, long? upToMessageId)
        {
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                DECLARE @m BIGINT = ISNULL(@upTo,
                    (SELECT MAX(message_id) FROM dbo.ConversationMessages WHERE conversation_id = @c));
                IF @m IS NOT NULL
                    MERGE dbo.ConversationReads AS t
                    USING (SELECT @c AS conversation_id, @e AS user_email) AS s
                       ON t.conversation_id = s.conversation_id AND t.user_email = s.user_email
                    WHEN MATCHED AND t.last_read_message_id < @m
                        THEN UPDATE SET last_read_message_id = @m
                    WHEN NOT MATCHED
                        THEN INSERT (conversation_id, user_email, last_read_message_id) VALUES (@c, @e, @m);
                """, con);
            cmd.Parameters.Add("@c", SqlDbType.Int).Value = conversationId;
            cmd.Parameters.Add("@e", SqlDbType.NVarChar, 320).Value = email.Trim();
            cmd.Parameters.Add("@upTo", SqlDbType.BigInt).Value = (object?)upToMessageId ?? DBNull.Value;
            con.Open();
            cmd.ExecuteNonQuery();
        }

<<<<<<< HEAD
        // Gửi tin tới MỌI session của hai thành viên (để cập nhật danh sách/chưa đọc),
        // session nào đang mở đúng conversation thì tin đó tính là đã đọc.
        //private void PushToParticipants(int conversationId, long messageId, string line)
        //{
        //    string user1, user2;
        //    using (var con = new SqlConnection(DbConnectionString))
        //    using (var cmd = new SqlCommand(
        //        "SELECT gmail_user1, gmail_user2 FROM dbo.Conversations WHERE conversation_id = @c;", con))
        //    {
        //        cmd.Parameters.Add("@c", SqlDbType.Int).Value = conversationId;
        //        con.Open();
        //        using var reader = cmd.ExecuteReader();
        //        if (!reader.Read()) return;
        //        user1 = reader.GetString(0);
        //        user2 = reader.GetString(1);
        //    }

        //    bool IsMember(string email) =>
        //        string.Equals(email.Trim(), user1, StringComparison.OrdinalIgnoreCase) ||
        //        string.Equals(email.Trim(), user2, StringComparison.OrdinalIgnoreCase);

        //    List<ChatSession> recipients;
        //    List<string> viewers;
        //    lock (sessionsLock)
        //    {
        //        recipients = sessions.Where(s => IsMember(s.Email)).ToList();
        //        viewers = recipients.Where(s => s.ConversationId == conversationId)
        //            .Select(s => s.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        //    }

        //    foreach (string viewer in viewers)
        //        MarkRead(conversationId, viewer, messageId);
        //    foreach (var recipient in recipients)
        //        recipient.Send(line);
        //}

=======
>>>>>>> origin/main
        private string RegisterAccount(RegistrationRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.FullName) ||
                string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.Password) ||
                string.IsNullOrWhiteSpace(request.Username) ||
                string.IsNullOrWhiteSpace(request.Nametag))
                return "ERR|INVALID_INPUT";

            using var con = new SqlConnection(DbConnectionString);
            string passwordHash = HashPassword(request.Password);
            using (var duplicateCheck = new SqlCommand("""
                SELECT COUNT(1) FROM dbo.TaiKhoan
                WHERE email = @email OR username = @username OR nametag = @nametag;
                """, con))
            {
                duplicateCheck.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = request.Email.Trim();
                duplicateCheck.Parameters.Add("@username", SqlDbType.NVarChar, 320).Value = request.Username.Trim();
                duplicateCheck.Parameters.Add("@nametag", SqlDbType.NVarChar, 320).Value = request.Nametag.Trim();
                con.Open();
                if (Convert.ToInt32(duplicateCheck.ExecuteScalar()) > 0)
                    return "ERR|ALREADY_USED";
            }

            using var cmd = new SqlCommand("""
                INSERT INTO dbo.TaiKhoan (hovaten, email, PasswordHash, username, nametag)
                VALUES (@name, @email, @PasswordHash, @username, @nametag);
                """, con);
            cmd.Parameters.Add("@name", SqlDbType.NVarChar, 320).Value = request.FullName.Trim();
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = request.Email.Trim();
            cmd.Parameters.Add("@PasswordHash", SqlDbType.NVarChar, 256).Value = passwordHash;
            cmd.Parameters.Add("@username", SqlDbType.NVarChar, 320).Value = request.Username.Trim();
            cmd.Parameters.Add("@nametag", SqlDbType.NVarChar, 320).Value = request.Nametag.Trim();
            if (con.State != ConnectionState.Open)
                con.Open();
            cmd.ExecuteNonQuery();
            return "OK|REGISTERED";
        }

        private bool ValidateCredentials(string email, string password)
        {
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                SELECT PasswordHash FROM dbo.TaiKhoan WHERE email = @email;
                """, con);
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email.Trim();
            con.Open();
            string? storedHash = cmd.ExecuteScalar() as string;
            return storedHash != null &&
                   VerifyPassword(password, storedHash);
        }

        // Kiểm tra xem có phải bạn bè chưa
        private bool AreAcceptedFriends(string emailA, string emailB)
        {
            if (string.Equals(emailA, emailB, StringComparison.OrdinalIgnoreCase))
                return false;

            const string sql = """
        SELECT COUNT(1)
        FROM dbo.Friendships
        WHERE friendship_status = 'Accepted'
          AND (
              (user1_email = @emailA AND user2_email = @emailB)
              OR
              (user1_email = @emailB AND user2_email = @emailA)
          );
        """;

            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand(sql, con);
            cmd.Parameters.Add("@emailA", SqlDbType.NVarChar, 320).Value = emailA.Trim();
            cmd.Parameters.Add("@emailB", SqlDbType.NVarChar, 320).Value = emailB.Trim();

            con.Open();
            return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
        }

        private List<ContactResponse> GetContacts(string email)
        {
            var contacts = new List<ContactResponse>();
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                SELECT t.username, t.email, c.conversation_id,
                       lm.message_text, lm.file_id, lm.sender_email, lm.sent_at,
                       ISNULL(unread.cnt, 0)
                FROM dbo.Friendships AS f
                JOIN dbo.TaiKhoan AS t
                  ON t.email = CASE
                       WHEN f.user1_email = @email THEN f.user2_email
                       ELSE f.user1_email
                     END
                LEFT JOIN dbo.Conversations AS c
                  ON (c.id_user1 = @email AND c.id_user2 = t.email)
                  OR (c.id_user1 = t.email AND c.id_user2 = @email)
                OUTER APPLY (
                    SELECT TOP 1 m.message_text, m.file_id, m.sender_email, m.sent_at
                    FROM dbo.ConversationMessages AS m
                    WHERE m.conversation_id = c.conversation_id
                    ORDER BY m.message_id DESC) AS lm
                OUTER APPLY (
                    SELECT COUNT(*) AS cnt
                    FROM dbo.ConversationMessages AS m
                    WHERE m.conversation_id = c.conversation_id
                      AND m.sender_email <> @email
                      AND m.message_id > ISNULL((
                          SELECT r.last_read_message_id FROM dbo.ConversationReads AS r
                          WHERE r.conversation_id = c.conversation_id AND r.user_email = @email), 0)) AS unread
                WHERE f.friendship_status = 'Accepted'
                  AND (f.user1_email = @email OR f.user2_email = @email)
                ORDER BY CASE WHEN lm.sent_at IS NULL THEN 1 ELSE 0 END, lm.sent_at DESC, t.username, t.email;
                """, con);
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email.Trim();
            con.Open();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                contacts.Add(new ContactResponse
                {
                    Username = reader.IsDBNull(0) ? "" : reader.GetString(0).Trim(),
                    Email = reader.IsDBNull(1) ? "" : reader.GetString(1).Trim(),
                    ConversationId = reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    LastText = reader.IsDBNull(3) ? null : reader.GetString(3),
                    LastIsFile = !reader.IsDBNull(4),
                    LastSenderEmail = reader.IsDBNull(5) ? null : reader.GetString(5).Trim(),
                    LastAt = reader.IsDBNull(6) ? null : DateTime.SpecifyKind(reader.GetDateTime(6), DateTimeKind.Utc),
                    UnreadCount = reader.GetInt32(7)
                });
            }
            return contacts;
        }

        private List<FriendRequestResponse> GetPendingFriendRequests(string email)
        {
            var requests = new List<FriendRequestResponse>();
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                SELECT f.requested_by_email, t.username, t.nametag
                FROM dbo.Friendships AS f
                JOIN dbo.TaiKhoan AS t ON t.email = f.requested_by_email
                WHERE f.friendship_status = 'Pending'
                  AND f.requested_by_email <> @email
                  AND (f.user1_email = @email OR f.user2_email = @email)
                ORDER BY f.requested_at, t.username;
                """, con);
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email.Trim();
            con.Open();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                requests.Add(new FriendRequestResponse
                {
                    RequesterEmail = reader.IsDBNull(0) ? "" : reader.GetString(0).Trim(),
                    Username = reader.IsDBNull(1) ? "" : reader.GetString(1).Trim(),
                    Nametag = reader.IsDBNull(2) ? "" : reader.GetString(2).Trim()
                });
            }
            return requests;
        }

        private string RespondToFriendRequest(string recipientEmail, string requesterEmail, bool accept)
        {
            if (string.IsNullOrWhiteSpace(requesterEmail) ||
                string.Equals(recipientEmail.Trim(), requesterEmail.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                return "ERR|REQUEST_NOT_FOUND";

            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand(accept
                ? """
                  UPDATE dbo.Friendships
                  SET friendship_status = 'Accepted', accepted_at = SYSUTCDATETIME()
                  WHERE friendship_status = 'Pending'
                    AND requested_by_email = @requester
                    AND ((user1_email = @recipient AND user2_email = @requester)
                      OR (user1_email = @requester AND user2_email = @recipient));
                  """
                : """
                  UPDATE dbo.Friendships
                  SET friendship_status = 'Rejected'
                  WHERE friendship_status = 'Pending'
                    AND requested_by_email = @requester
                    AND ((user1_email = @recipient AND user2_email = @requester)
                      OR (user1_email = @requester AND user2_email = @recipient));
                  """, con);
            cmd.Parameters.Add("@recipient", SqlDbType.NVarChar, 320).Value = recipientEmail.Trim();
            cmd.Parameters.Add("@requester", SqlDbType.NVarChar, 320).Value = requesterEmail.Trim();
            con.Open();
            if (cmd.ExecuteNonQuery() != 1)
                return "ERR|REQUEST_NOT_FOUND";
            return accept ? "OK|ACCEPTED" : "OK|REJECTED";
        }

        private string SendFriendRequest(string senderEmail, string username, string nametag)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(nametag))
                return "ERR|INVALID_INPUT";

            using var con = new SqlConnection(DbConnectionString);
            con.Open();
            using var transaction = con.BeginTransaction(IsolationLevel.Serializable);

            using var findUser = new SqlCommand("""
                SELECT email
                FROM dbo.TaiKhoan
                WHERE username = @username AND nametag = @nametag;
                """, con, transaction);
            findUser.Parameters.Add("@username", SqlDbType.NVarChar, 320).Value = username.Trim();
            findUser.Parameters.Add("@nametag", SqlDbType.NVarChar, 320).Value = nametag.Trim();
            string? targetEmail = findUser.ExecuteScalar() as string;
            if (string.IsNullOrWhiteSpace(targetEmail))
                return "ERR|NOT_FOUND";

            senderEmail = senderEmail.Trim();
            targetEmail = targetEmail.Trim();
            if (string.Equals(senderEmail, targetEmail, StringComparison.OrdinalIgnoreCase))
                return "ERR|SELF_REQUEST";

            using var findFriendship = new SqlCommand("""
                SELECT friendship_status, requested_by_email
                FROM dbo.Friendships WITH (UPDLOCK, HOLDLOCK)
                WHERE (user1_email = @sender AND user2_email = @target)
                   OR (user1_email = @target AND user2_email = @sender);
                """, con, transaction);
            findFriendship.Parameters.Add("@sender", SqlDbType.NVarChar, 320).Value = senderEmail;
            findFriendship.Parameters.Add("@target", SqlDbType.NVarChar, 320).Value = targetEmail;

            bool friendshipExists = false;
            string? status = null;
            string? requestedBy = null;
            using (var reader = findFriendship.ExecuteReader())
            {
                if (reader.Read())
                {
                    friendshipExists = true;
                    status = reader.GetString(0).Trim();
                    requestedBy = reader.GetString(1).Trim();
                }
            }

            if (status == "Accepted")
                return "ERR|ALREADY_FRIENDS";
            if (status == "Pending")
            {
                if (string.Equals(requestedBy, senderEmail, StringComparison.OrdinalIgnoreCase))
                    return "ERR|ALREADY_SENT";
                return "ERR|INCOMING_PENDING";
            }

            if (friendshipExists)
            {
                using var update = new SqlCommand("""
                    UPDATE dbo.Friendships
                    SET requested_by_email = @sender,
                        friendship_status = 'Pending',
                        requested_at = SYSUTCDATETIME(),
                        accepted_at = NULL
                    WHERE friendship_status = 'Rejected'
                      AND ((user1_email = @sender AND user2_email = @target)
                        OR (user1_email = @target AND user2_email = @sender));
                    """, con, transaction);
                update.Parameters.Add("@sender", SqlDbType.NVarChar, 320).Value = senderEmail;
                update.Parameters.Add("@target", SqlDbType.NVarChar, 320).Value = targetEmail;
                if (update.ExecuteNonQuery() != 1)
                    return "ERR|REQUEST_EXISTS";
            }
            else
            {
                string user1 = string.Compare(senderEmail, targetEmail,
                    StringComparison.OrdinalIgnoreCase) <= 0 ? senderEmail : targetEmail;
                string user2 = string.Equals(user1, senderEmail,
                    StringComparison.OrdinalIgnoreCase) ? targetEmail : senderEmail;

                using var insert = new SqlCommand("""
                    INSERT INTO dbo.Friendships
                        (user1_email, user2_email, requested_by_email,
                         friendship_status, requested_at)
                    VALUES
                        (@user1, @user2, @sender, 'Pending', SYSUTCDATETIME());
                    """, con, transaction);
                insert.Parameters.Add("@user1", SqlDbType.NVarChar, 320).Value = user1;
                insert.Parameters.Add("@user2", SqlDbType.NVarChar, 320).Value = user2;
                insert.Parameters.Add("@sender", SqlDbType.NVarChar, 320).Value = senderEmail;
                insert.ExecuteNonQuery();
            }

            transaction.Commit();
            return "OK|REQUEST_SENT";
        }

        private ProfileResponse? GetAccountProfile(string email)
        {
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                SELECT hovaten, username, email, nametag
                FROM dbo.TaiKhoan WHERE email = @email;
                """, con);
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email;
            con.Open();
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            return new ProfileResponse
            {
                FullName = reader.IsDBNull(0) ? "" : reader.GetString(0).Trim(),
                Username = reader.IsDBNull(1) ? "" : reader.GetString(1).Trim(),
                Email = reader.IsDBNull(2) ? "" : reader.GetString(2).Trim(),
                Nametag = reader.IsDBNull(3) ? "" : reader.GetString(3).Trim()
            };
        }

        private int GetOrCreateConversation(string firstEmail, string secondEmail)
        {
            string user1 = string.Compare(firstEmail, secondEmail,
                StringComparison.OrdinalIgnoreCase) <= 0 ? firstEmail : secondEmail;
            string user2 = string.Equals(user1, firstEmail,
                StringComparison.OrdinalIgnoreCase) ? secondEmail : firstEmail;

            const string sql = """
                DECLARE @id INT;
                SELECT @id = conversation_id FROM dbo.Conversations
                WHERE id_user1 = @user1 AND id_user2 = @user2;
                IF @id IS NULL
                BEGIN
                    INSERT INTO dbo.Conversations
                        (id_user1, id_user2, gmail_user1, gmail_user2, messages)
                    VALUES (@user1, @user2, @user1, @user2, NULL);
                    SET @id = CONVERT(INT, SCOPE_IDENTITY());
                END;
                SELECT @id;
                """;
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand(sql, con);
            cmd.Parameters.Add("@user1", SqlDbType.NVarChar, 320).Value = user1;
            cmd.Parameters.Add("@user2", SqlDbType.NVarChar, 320).Value = user2;
            con.Open();
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        private List<MessageResponse> GetConversationMessages(int conversationId)
        {
            var messages = new List<MessageResponse>();
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                SELECT x.sender_email, x.message_text, x.file_id, x.file_size, x.sent_at
                FROM (
                    SELECT TOP 100 m.message_id, m.sender_email, m.message_text, m.file_id, f.file_size, m.sent_at
                    FROM dbo.ConversationMessages AS m
                    LEFT JOIN dbo.ConversationFiles AS f ON f.file_id = m.file_id
                    WHERE m.conversation_id = @id
                    ORDER BY m.message_id DESC) AS x
                ORDER BY x.message_id;
                """, con);
            cmd.Parameters.Add("@id", SqlDbType.Int).Value = conversationId;
            con.Open();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                messages.Add(new MessageResponse
                {
                    SenderEmail = reader.GetString(0),
                    MessageText = reader.GetString(1),
                    FileId = reader.IsDBNull(2) ? null : reader.GetString(2),
                    FileSize = reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
                    SentAt = DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc)
                });
            }
            return messages;
        }

        private static T DecodePayload<T>(string payload)
        {
            byte[] json = Convert.FromBase64String(payload);
            return JsonSerializer.Deserialize<T>(json)
                ?? throw new InvalidDataException("Yêu cầu không hợp lệ.");
        }

        private static string EncodeData<T>(T value)
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(value);
            return "DATA|" + Convert.ToBase64String(json);
        }

        private class Credentials
        {
            public Credentials() { }
            public string Email { get; set; } = "";
            public string Password { get; set; } = "";
        }

        private sealed class RegistrationRequest : Credentials
        {
            public RegistrationRequest() { }
            public string FullName { get; set; } = "";
            public string Username { get; set; } = "";
            public string Nametag { get; set; } = "";
        }

        private sealed class ConversationRequest : Credentials
        {
            public ConversationRequest() { }
            public string OtherEmail { get; set; } = "";
        }

        private sealed class HistoryRequest : Credentials
        {
            public HistoryRequest() { }
            public int ConversationId { get; set; }
        }

        private sealed class FriendRequestAction : Credentials
        {
            public FriendRequestAction() { }
            public string RequesterEmail { get; set; } = "";
        }

        private sealed class FriendSendRequest : Credentials
        {
            public FriendSendRequest() { }
            public string Username { get; set; } = "";
            public string Nametag { get; set; } = "";
        }

        private sealed class FriendRequestResponse
        {
            public FriendRequestResponse() { }
            public string RequesterEmail { get; set; } = "";
            public string Username { get; set; } = "";
            public string Nametag { get; set; } = "";
        }

        private sealed class ContactResponse
        {
            public ContactResponse() { }
            public string Username { get; set; } = "";
            public string Email { get; set; } = "";
            public int? ConversationId { get; set; }
            public string? LastText { get; set; }
            public bool LastIsFile { get; set; }
            public string? LastSenderEmail { get; set; }
            public DateTime? LastAt { get; set; }
            public int UnreadCount { get; set; }
            public bool IsGroup { get; set; }
            public List<GroupMemberResponse>? Members { get; set; }
        }

        private sealed class GroupMemberResponse
        {
            public GroupMemberResponse() { }
            public string Email { get; set; } = "";
            public string Username { get; set; } = "";
        }

        private sealed class ProfileResponse
        {
            public ProfileResponse() { }
            public string FullName { get; set; } = "";
            public string Username { get; set; } = "";
            public string Email { get; set; } = "";
            public string Nametag { get; set; } = "";
        }

        private sealed class MessageResponse
        {
            public MessageResponse() { }
            public string SenderEmail { get; set; } = "";
            public string MessageText { get; set; } = "";
            public string? FileId { get; set; }
            public long FileSize { get; set; }
            public DateTime SentAt { get; set; }
        }

        private sealed class FileUploadRequest : Credentials
        {
            public int ConversationId { get; set; }
            public string FileName { get; set; } = "";
            public long Size { get; set; }
        }

        private sealed class FileDownloadRequest : Credentials
        {
            public string FileId { get; set; } = "";
        }

        // Tạo các bảng chat nếu chúng chưa tồn tại.
        private void EnsureChatTables()
        {
            const string sql = """
                IF OBJECT_ID(N'dbo.TaiKhoan', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.TaiKhoan
                    (
                        UserId INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        hovaten NVARCHAR(320) NOT NULL,
                        email NVARCHAR(320) NOT NULL CONSTRAINT UQ_TaiKhoan_Email UNIQUE,
                        PasswordHash NVARCHAR(256) NOT NULL,
                        username NVARCHAR(320) NOT NULL,
                        nametag NVARCHAR(320) NOT NULL,
                        CONSTRAINT UQ_TaiKhoan_UsernameNametag UNIQUE (username, nametag)
                    );
                END;
                IF OBJECT_ID(N'dbo.Conversations', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Conversations
                    (
                        conversation_id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        id_user1 NVARCHAR(320) NOT NULL,
                        id_user2 NVARCHAR(320) NOT NULL,
                        gmail_user1 NVARCHAR(320) NOT NULL,
                        gmail_user2 NVARCHAR(320) NOT NULL,
                        messages NVARCHAR(MAX) NULL,
                        CONSTRAINT UQ_Conversations_UserPair UNIQUE (id_user1, id_user2)
                    );
                END;
                IF OBJECT_ID(N'dbo.ConversationMessages', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.ConversationMessages
                    (
                        message_id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        conversation_id INT NOT NULL,
                        sender_email NVARCHAR(320) NOT NULL,
                        message_text NVARCHAR(MAX) NOT NULL,
                        sent_at DATETIME2 NOT NULL
                            CONSTRAINT DF_ConversationMessages_SentAt DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT FK_ConversationMessages_Conversations
                            FOREIGN KEY (conversation_id)
                            REFERENCES dbo.Conversations(conversation_id)
                    );
                END;
                IF OBJECT_ID(N'dbo.Friendships', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Friendships
                    (
                        friendship_id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        user1_email NVARCHAR(320) NOT NULL,
                        user2_email NVARCHAR(320) NOT NULL,
                        requested_by_email NVARCHAR(320) NOT NULL,
                        friendship_status NVARCHAR(20) NOT NULL
                            CONSTRAINT DF_Friendships_Status DEFAULT 'Pending',
                        requested_at DATETIME2 NOT NULL
                            CONSTRAINT DF_Friendships_RequestedAt DEFAULT SYSUTCDATETIME(),
                        accepted_at DATETIME2 NULL,
                        CONSTRAINT CK_Friendships_DifferentUsers CHECK (user1_email <> user2_email),
                        CONSTRAINT CK_Friendships_RequesterIsMember
                            CHECK (requested_by_email = user1_email OR requested_by_email = user2_email),
                        CONSTRAINT CK_Friendships_Status
                            CHECK (friendship_status IN ('Pending', 'Accepted', 'Rejected')),
                        CONSTRAINT UQ_Friendships_UserPair UNIQUE (user1_email, user2_email)
                    );
                END;
                IF OBJECT_ID(N'dbo.ConversationFiles', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.ConversationFiles
                    (
                        file_id NVARCHAR(32) NOT NULL PRIMARY KEY,
                        conversation_id INT NOT NULL
                            CONSTRAINT FK_ConversationFiles_Conversations
                            REFERENCES dbo.Conversations(conversation_id),
                        sender_email NVARCHAR(320) NOT NULL,
                        file_name NVARCHAR(260) NOT NULL,
                        file_size BIGINT NOT NULL,
                        uploaded_at DATETIME2 NOT NULL
                            CONSTRAINT DF_ConversationFiles_UploadedAt DEFAULT SYSUTCDATETIME()
                    );
                END;
                IF OBJECT_ID(N'dbo.ConversationReads', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.ConversationReads
                    (
                        conversation_id INT NOT NULL,
                        user_email NVARCHAR(320) NOT NULL,
                        last_read_message_id BIGINT NOT NULL,
                        CONSTRAINT PK_ConversationReads PRIMARY KEY (conversation_id, user_email)
                    );
                END;
                IF COL_LENGTH(N'dbo.ConversationMessages', N'file_id') IS NULL
                    ALTER TABLE dbo.ConversationMessages ADD file_id NVARCHAR(32) NULL;
                """;
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand(sql, con);
            con.Open();
            cmd.ExecuteNonQuery();
        }

        // Kiểm tra email có trong bảng tài khoản.
        private bool AccountExists(string email)
        {
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand(
                "SELECT COUNT(1) FROM dbo.TaiKhoan WHERE email = @email", con);
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email;
            con.Open();
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

<<<<<<< HEAD
        // Lấy hai thành viên và kiểm tra quyền tham gia.
        private bool TryGetConversationParticipants(
            int id, string email, out string user1, out string user2)
        {
            const string sql = """
                SELECT c.gmail_user1, c.gmail_user2
                FROM dbo.Conversations AS c
                WHERE c.conversation_id = @id
                  AND (c.gmail_user1 = @email OR c.gmail_user2 = @email)
                  AND EXISTS
                  (
                      SELECT 1
                      FROM dbo.Friendships AS f
                      WHERE f.friendship_status = 'Accepted'
                        AND (
                            (f.user1_email = c.gmail_user1 AND f.user2_email = c.gmail_user2)
                            OR
                            (f.user1_email = c.gmail_user2 AND f.user2_email = c.gmail_user1)
                        )
                  );
                """;

            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand(sql, con);
            cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email.Trim();
            con.Open();

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                user1 = reader.GetString(0);
                user2 = reader.GetString(1);
                return string.Equals(user1, email, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(user2, email, StringComparison.OrdinalIgnoreCase);
            }

            user1 = "";
            user2 = "";
            return false;
        }

        // Chạy khi đã giữ sessionsLock. Phòng chỉ hết hạn khi không còn app
        // nào đang kết nối dưới danh tính của cả hai người tham gia.
        // Xóa phòng khi cả hai user đều offline.
        //private List<int> RemoveInactiveRoomsLocked()
        //{
        //    var removed = new List<int>();
        //    foreach (var pair in activeRooms.ToArray())
        //    {
        //        bool user1Online = sessions.Any(s =>
        //            string.Equals(s.Email, pair.Value.User1, StringComparison.OrdinalIgnoreCase));
        //        bool user2Online = sessions.Any(s =>
        //            string.Equals(s.Email, pair.Value.User2, StringComparison.OrdinalIgnoreCase));

        //        if (!user1Online && !user2Online)
        //        {
        //            activeRooms.Remove(pair.Key);
        //            removed.Add(pair.Key);
        //        }
        //    }
        //    return removed;
        //}

=======
>>>>>>> origin/main
        // Lưu tin nhắn vào database.
        private (long MessageId, DateTime SentAt) SaveMessage(int id, string email, string message)
        {
            using var con = new SqlConnection(DbConnectionString);
            con.Open();
            using var tx = con.BeginTransaction();
            using var cmd = new SqlCommand("""
                UPDATE dbo.Conversations SET messages = @message WHERE conversation_id = @id;
                INSERT INTO dbo.ConversationMessages (conversation_id, sender_email, message_text)
                OUTPUT inserted.message_id, inserted.sent_at
                VALUES (@id, @email, @message);
                """, con, tx);
            cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email;
            cmd.Parameters.Add("@message", SqlDbType.NVarChar).Value = message;
            var result = ReadInserted(cmd);
            tx.Commit();
            return result;
        }

        // Hiển thị trạng thái hoặc tin nhắn trên giao diện server.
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

        // Xử lý nút gửi trên giao diện server.
        private void sendbtn_Click(object sender, EventArgs e)
        {
            // Không phát thông báo toàn phòng trong chế độ conversation riêng.
            clienttxtbox.Clear();
        }

        // Dọn socket và các phòng khi server đóng.
        private void Server_FormClosed(object? sender, FormClosedEventArgs e)
        {
            closing = true;
            try { server?.Close(); } catch { }
            List<ChatSession> active;
            lock (sessionsLock)
            {
                active = sessions.ToList();
                sessions.Clear();
                activeRooms.Clear();
            }
            foreach (var session in active)
                try { session.Socket.Close(); } catch { }
        }

<<<<<<< HEAD
        //private sealed class ActiveRoom
        //{
        //    public string User1 { get; }
        //    public string User2 { get; }

        //    // Lưu email của hai thành viên trong phòng.
        //    public ActiveRoom(string user1, string user2)
        //    {
        //        User1 = user1;
        //        User2 = user2;
        //    }

        //    // Kiểm tra email có thuộc phòng này.
        //    public bool HasParticipant(string email)
        //    {
        //        return string.Equals(User1, email, StringComparison.OrdinalIgnoreCase) ||
        //               string.Equals(User2, email, StringComparison.OrdinalIgnoreCase);
        //    }
        //}
=======
>>>>>>> origin/main
        private sealed class ChatSession
        {
            private readonly object writeLock = new();
            public Socket Socket { get; }
            public string Email { get; }
            public StreamWriter Writer { get; }
            public int? ConversationId { get; set; }

            // Lưu socket, email và luồng gửi của client.
            public ChatSession(Socket socket, string email, StreamWriter writer)
            {
                Socket = socket;
                Email = email;
                Writer = writer;
            }

            // Gửi một dòng dữ liệu tới client.
            public void Send(string line)
            {
                try
                {
                    lock (writeLock) Writer.WriteLine(line);
                }
                catch { try { Socket.Close(); } catch { } }
            }
        }
    }
}





