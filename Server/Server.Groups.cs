using Microsoft.Data.SqlClient;
using System.Data;

namespace Server
{
    // Phòng chat nhiều người.
    // Dùng chung Conversations / ConversationMessages / ConversationFiles / ConversationReads
    // (đều khoá theo conversation_id). Chỉ thay "2 user cố định" bằng danh sách thành viên.
    //
    // Chat 1-1: thành viên = gmail_user1 + gmail_user2 (như cũ, còn điều kiện là bạn bè).
    // Chat nhóm: is_group = 1, thành viên nằm trong bảng ConversationMembers.
    //
    // Các bản 1-1 cũ của CanJoinConversation, PushToParticipants, ActiveRoom, RemoveInactiveRoomsLocked,
    // TryGetConversationParticipants đã được thay bằng bản dùng danh sách thành viên ở file này.
    public partial class Server
    {
        private const int MaxGroupMembers = 50;

        // Gọi sau EnsureChatTables() trong Connect().
        // Mỗi bước là một batch riêng vì batch không được dùng cột vừa ADD ở chính nó.
        private void EnsureGroupTables()
        {
            string[] steps =
            {
                "IF COL_LENGTH(N'dbo.Conversations', N'is_group') IS NULL " +
                "ALTER TABLE dbo.Conversations ADD is_group BIT NOT NULL " +
                "CONSTRAINT DF_Conversations_IsGroup DEFAULT 0;",

                "IF COL_LENGTH(N'dbo.Conversations', N'title') IS NULL " +
                "ALTER TABLE dbo.Conversations ADD title NVARCHAR(100) NULL;",

                "IF COL_LENGTH(N'dbo.Conversations', N'created_by') IS NULL " +
                "ALTER TABLE dbo.Conversations ADD created_by NVARCHAR(320) NULL;",

                """
                IF OBJECT_ID(N'dbo.ConversationMembers', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.ConversationMembers
                    (
                        conversation_id INT NOT NULL
                            CONSTRAINT FK_ConversationMembers_Conversations
                            REFERENCES dbo.Conversations(conversation_id),
                        user_email NVARCHAR(320) NOT NULL,
                        joined_at DATETIME2 NOT NULL
                            CONSTRAINT DF_ConversationMembers_JoinedAt DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT PK_ConversationMembers PRIMARY KEY (conversation_id, user_email)
                    );
                END;
                """,

                // Nhóm không có cặp user cố định: bỏ UNIQUE cũ, cho phép NULL,
                // rồi chỉ giữ ràng buộc duy nhất cho chat 1-1.
                "IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE name = N'UQ_Conversations_UserPair') " +
                "ALTER TABLE dbo.Conversations DROP CONSTRAINT UQ_Conversations_UserPair;",

                """
                ALTER TABLE dbo.Conversations ALTER COLUMN id_user1 NVARCHAR(320) NULL;
                ALTER TABLE dbo.Conversations ALTER COLUMN id_user2 NVARCHAR(320) NULL;
                ALTER TABLE dbo.Conversations ALTER COLUMN gmail_user1 NVARCHAR(320) NULL;
                ALTER TABLE dbo.Conversations ALTER COLUMN gmail_user2 NVARCHAR(320) NULL;
                """,

                """
                IF NOT EXISTS (SELECT 1 FROM sys.indexes
                               WHERE name = N'UX_Conversations_DirectPair'
                                 AND object_id = OBJECT_ID(N'dbo.Conversations'))
                    CREATE UNIQUE INDEX UX_Conversations_DirectPair
                        ON dbo.Conversations (id_user1, id_user2) WHERE is_group = 0;
                """
            };

            using var con = new SqlConnection(DbConnectionString);
            con.Open();
            foreach (string sql in steps)
            {
                using var cmd = new SqlCommand(sql, con);
                cmd.ExecuteNonQuery();
            }
        }

        // Danh sách email thành viên của một conversation (1-1 hoặc nhóm).
        private List<string> GetMembers(int conversationId)
        {
            var members = new List<string>();
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                SELECT gmail_user1 FROM dbo.Conversations WHERE conversation_id = @c AND is_group = 0
                UNION
                SELECT gmail_user2 FROM dbo.Conversations WHERE conversation_id = @c AND is_group = 0
                UNION
                SELECT user_email FROM dbo.ConversationMembers WHERE conversation_id = @c;
                """, con);
            cmd.Parameters.Add("@c", SqlDbType.Int).Value = conversationId;
            con.Open();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                if (!reader.IsDBNull(0)) members.Add(reader.GetString(0).Trim());
            return members;
        }

        // nhóm thì phải là thành viên, 1-1 thì như cũ (phải là bạn bè).
        // Kiểm tra user có thuộc conversation hay không.
        private bool CanJoinConversation(int id, string email)
        {
            const string sql = """
                SELECT COUNT(1)
                FROM dbo.Conversations AS c
                WHERE c.conversation_id = @id
                  AND (
                    (c.is_group = 1 AND EXISTS (
                        SELECT 1 FROM dbo.ConversationMembers AS m
                        WHERE m.conversation_id = c.conversation_id AND m.user_email = @email))
                    OR
                    (c.is_group = 0
                      AND (c.gmail_user1 = @email OR c.gmail_user2 = @email)
                      AND EXISTS (
                        SELECT 1
                        FROM dbo.Friendships AS f
                        WHERE f.friendship_status = 'Accepted'
                          AND (
                              (f.user1_email = c.gmail_user1 AND f.user2_email = c.gmail_user2)
                              OR
                              (f.user1_email = c.gmail_user2 AND f.user2_email = c.gmail_user1)
                          )))
                  );
                """;
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand(sql, con);
            cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
            cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email.Trim();
            con.Open();
            return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
        }

        // Quyền + danh sách thành viên cho nhánh JOIN.
        private bool TryGetConversationMembers(int id, string email, out List<string> members)
        {
            members = new List<string>();
            if (!CanJoinConversation(id, email)) return false;
            members = GetMembers(id);
            return members.Count > 0;
        }

        // Gửi tới MỌI session của MỌI thành viên;
        // session đang mở đúng conversation thì tin đó tính là đã đọc.
        private void PushToParticipants(int conversationId, long messageId, string line)
        {
            List<string> members = GetMembers(conversationId);
            if (members.Count == 0) return;

            List<ChatSession> recipients;
            List<string> viewers;
            lock (sessionsLock)
            {
                recipients = sessions
                    .Where(s => members.Contains(s.Email.Trim(), StringComparer.OrdinalIgnoreCase))
                    .ToList();
                viewers = recipients.Where(s => s.ConversationId == conversationId)
                    .Select(s => s.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }

            foreach (string viewer in viewers)
                MarkRead(conversationId, viewer, messageId);
            foreach (var recipient in recipients)
                recipient.Send(line);
        }

        private sealed class ActiveRoom
        {
            private readonly HashSet<string> _memberSet;
            public IReadOnlyList<string> Members { get; }

            public ActiveRoom(IEnumerable<string> members)
            {
                if (members == null)
                    throw new ArgumentNullException(nameof(members));

                var cleaned = members
                    .Where(m => !string.IsNullOrWhiteSpace(m))
                    .Select(m => m.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                Members = cleaned.AsReadOnly();
                _memberSet = new HashSet<string>(cleaned, StringComparer.OrdinalIgnoreCase);
            }

            public bool HasParticipant(string email)
            {
                return !string.IsNullOrWhiteSpace(email) && _memberSet.Contains(email.Trim());
            }
        }

        // Chạy khi đã giữ sessionsLock.
        // Đóng phòng khi không còn thành viên nào online.
        private List<int> RemoveInactiveRoomsLocked()
        {
            var removed = new List<int>();
            foreach (var pair in activeRooms.ToArray())
            {
                bool anyOnline = sessions.Any(s =>
                    pair.Value.Members.Contains(s.Email.Trim(), StringComparer.OrdinalIgnoreCase));
                if (!anyOnline)
                {
                    activeRooms.Remove(pair.Key);
                    removed.Add(pair.Key);
                }
            }
            return removed;
        }

        // ---------------------------------------------------------------
        // GROUP_CREATE
        // Payload (JSON -> Base64): Email, Password, Title, MemberEmails[]
        // Trả về: CONV|<id>  hoặc  ERR|INVALID_INPUT / INVALID_MEMBER_COUNT / NOT_FRIENDS
        // ---------------------------------------------------------------
        private sealed class GroupCreateRequest : Credentials
        {
            public GroupCreateRequest() { }
            public string Title { get; set; } = "";
            public List<string> MemberEmails { get; set; } = new();
        }

        private string HandleGroupCreate(string payload)
        {
            GroupCreateRequest request = DecodePayload<GroupCreateRequest>(payload);
            if (!ValidateCredentials(request.Email, request.Password))
                return "ERR|INVALID_CREDENTIALS";
            return CreateGroup(request);
        }

        private string CreateGroup(GroupCreateRequest request)
        {
            string creator = request.Email.Trim();
            string title = (request.Title ?? "").Trim();
            if (title.Length == 0 || title.Length > 100 || title.Any(char.IsControl))
                return "ERR|INVALID_INPUT";

            var others = (request.MemberEmails ?? new List<string>())
                .Select(e => (e ?? "").Trim())
                .Where(e => e.Length > 0 &&
                            !string.Equals(e, creator, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Nhóm tối thiểu 3 người (2 người là chat 1-1).
            if (others.Count < 2 || others.Count > MaxGroupMembers - 1)
                return "ERR|INVALID_MEMBER_COUNT";
            // Chỉ được thêm bạn bè đã chấp nhận.
            if (others.Any(e => !AreAcceptedFriends(creator, e)))
                return "ERR|NOT_FRIENDS";

            int id;
            using (var con = new SqlConnection(DbConnectionString))
            {
                con.Open();
                using var tx = con.BeginTransaction();

                using (var cmd = new SqlCommand("""
                    INSERT INTO dbo.Conversations (is_group, title, created_by, messages)
                    VALUES (1, @title, @creator, NULL);
                    SELECT CONVERT(INT, SCOPE_IDENTITY());
                    """, con, tx))
                {
                    cmd.Parameters.Add("@title", SqlDbType.NVarChar, 100).Value = title;
                    cmd.Parameters.Add("@creator", SqlDbType.NVarChar, 320).Value = creator;
                    id = Convert.ToInt32(cmd.ExecuteScalar());
                }

                foreach (string member in others.Prepend(creator))
                {
                    using var add = new SqlCommand(
                        "INSERT INTO dbo.ConversationMembers (conversation_id, user_email) VALUES (@c, @e);",
                        con, tx);
                    add.Parameters.Add("@c", SqlDbType.Int).Value = id;
                    add.Parameters.Add("@e", SqlDbType.NVarChar, 320).Value = member;
                    add.ExecuteNonQuery();
                }
                tx.Commit();
            }

            // Tin đầu tiên của nhóm. Push này làm client của các thành viên đang online
            // gặp conversation chưa có trong danh sách và tự tải lại danh bạ.
            string text = $"Nhóm \"{title}\" đã được tạo.";
            var (messageId, sentAt) = SaveMessage(id, creator, text);
            PushToParticipants(id, messageId, $"MSG|{id}|{creator}|{FormatUtc(sentAt)}|{text}");
            AddMessage($"{creator} tạo nhóm \"{title}\" ({others.Count + 1} thành viên).");
            return $"CONV|{id}";
        }

        // ---------------------------------------------------------------
        // Danh bạ: thêm các nhóm mà user là thành viên.
        // Email giả "group:<id>" để client hiện tại (lọc Email rỗng, tra theo Email) vẫn hiện được nhóm.
        // ContactResponse có thêm IsGroup + Members; case "CONTACTS" dùng GetAllContacts(...).
        // ---------------------------------------------------------------
        private List<ContactResponse> GetGroupContacts(string email)
        {
            var groups = new List<ContactResponse>();
            using var con = new SqlConnection(DbConnectionString);
            con.Open();

            using (var cmd = new SqlCommand("""
                SELECT c.conversation_id, c.title,
                       lm.message_text, lm.file_id, lm.sender_email, lm.sent_at,
                       ISNULL(unread.cnt, 0)
                FROM dbo.ConversationMembers AS me
                JOIN dbo.Conversations AS c
                  ON c.conversation_id = me.conversation_id AND c.is_group = 1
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
                WHERE me.user_email = @email;
                """, con))
            {
                cmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email.Trim();
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    int conversationId = reader.GetInt32(0);
                    groups.Add(new ContactResponse
                    {
                        Username = reader.IsDBNull(1) ? "Nhóm" : reader.GetString(1).Trim(),
                        Email = $"group:{conversationId}",
                        ConversationId = conversationId,
                        LastText = reader.IsDBNull(2) ? null : reader.GetString(2),
                        LastIsFile = !reader.IsDBNull(3),
                        LastSenderEmail = reader.IsDBNull(4) ? null : reader.GetString(4).Trim(),
                        LastAt = reader.IsDBNull(5) ? null : DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc),
                        UnreadCount = reader.GetInt32(6),
                        IsGroup = true,
                        VoiceActive = voiceCalls?.IsGroupActive(conversationId) ?? false,
                        Members = new List<GroupMemberResponse>()
                    });
                }
            }
            if (groups.Count == 0) return groups;

            // Tên hiển thị của mọi thành viên (kể cả người chưa là bạn) để client không phải hiện email.
            var byId = groups.ToDictionary(g => g.ConversationId!.Value);
            using var membersCmd = new SqlCommand("""
                SELECT m.conversation_id, m.user_email, ISNULL(t.username, m.user_email)
                FROM dbo.ConversationMembers AS m
                LEFT JOIN dbo.TaiKhoan AS t ON t.email = m.user_email
                WHERE m.conversation_id IN (
                    SELECT conversation_id FROM dbo.ConversationMembers WHERE user_email = @email)
                ORDER BY m.joined_at, m.user_email;
                """, con);
            membersCmd.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email.Trim();
            using var memberReader = membersCmd.ExecuteReader();
            while (memberReader.Read())
            {
                if (byId.TryGetValue(memberReader.GetInt32(0), out ContactResponse? target))
                    target.Members!.Add(new GroupMemberResponse
                    {
                        Email = memberReader.GetString(1).Trim(),
                        Username = memberReader.GetString(2).Trim()
                    });
            }
            return groups;
        }

        // Gộp bạn bè + nhóm, sắp theo tin mới nhất (chưa có tin thì xuống cuối).
        private List<ContactResponse> GetAllContacts(string email)
        {
            var all = GetContacts(email);
            all.AddRange(GetGroupContacts(email));
            return all
                .OrderBy(c => c.LastAt == null ? 1 : 0)
                .ThenByDescending(c => c.LastAt)
                .ThenBy(c => c.Username)
                .ToList();
        }
    }
}

