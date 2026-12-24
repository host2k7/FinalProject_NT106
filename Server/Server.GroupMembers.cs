using Microsoft.Data.SqlClient;
using System.Data;

namespace Server
{
    public partial class Server
    {
        private sealed class GroupAddRequest : Credentials
        {
            public GroupAddRequest() { }
            public int ConversationId { get; set; }
            public List<string> MemberEmails { get; set; } = new();
        }

        // Chỉ trả thành viên của nhóm. ID của cuộc trò chuyện 1-1 không hợp lệ ở đây.
        private IReadOnlyList<string> GetGroupCallMembers(int id)
        {
            using var con = new SqlConnection(DbConnectionString);
            using var cmd = new SqlCommand("""
                SELECT m.user_email
                FROM dbo.ConversationMembers m
                JOIN dbo.Conversations c ON c.conversation_id = m.conversation_id
                WHERE c.conversation_id = @id AND c.is_group = 1;
                """, con);
            cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
            con.Open();
            using var reader = cmd.ExecuteReader();
            var members = new List<string>();
            while (reader.Read()) members.Add(reader.GetString(0).Trim());
            return members;
        }

        // Thành viên nhóm được thêm bạn bè đã xác nhận của chính mình.
        private string HandleGroupAdd(string payload)
        {
            GroupAddRequest request = DecodePayload<GroupAddRequest>(payload);
            if (!ValidateCredentials(request.Email, request.Password)) return "ERR|INVALID_CREDENTIALS";
            string actor = request.Email.Trim();
            int id = request.ConversationId;
            var requested = (request.MemberEmails ?? new List<string>())
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (requested.Count == 0 || requested.Count > MaxGroupMembers) return "ERR|INVALID_INPUT";
            if (requested.Any(e => !AreAcceptedFriends(actor, e))) return "ERR|NOT_FRIENDS";

            using var con = new SqlConnection(DbConnectionString);
            con.Open();
            using var tx = con.BeginTransaction(IsolationLevel.Serializable);
            // Khóa hàng nhóm để hai yêu cầu thêm đồng thời không vượt giới hạn.
            using (var group = new SqlCommand("""
                SELECT is_group FROM dbo.Conversations WITH (UPDLOCK, HOLDLOCK)
                WHERE conversation_id = @id;
                """, con, tx))
            {
                group.Parameters.Add("@id", SqlDbType.Int).Value = id;
                if (group.ExecuteScalar() is not bool isGroup || !isGroup) return "ERR|DENIED";
            }
            var members = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var list = new SqlCommand(
                "SELECT user_email FROM dbo.ConversationMembers WHERE conversation_id = @id;", con, tx))
            {
                list.Parameters.Add("@id", SqlDbType.Int).Value = id;
                using var reader = list.ExecuteReader();
                while (reader.Read()) members.Add(reader.GetString(0).Trim());
            }
            if (!members.Contains(actor)) return "ERR|DENIED";
            var added = requested.Where(e => !members.Contains(e)).ToList();
            if (members.Count + added.Count > MaxGroupMembers) return "ERR|GROUP_FULL";
            foreach (string email in added)
            {
                using var insert = new SqlCommand("""
                    INSERT INTO dbo.ConversationMembers (conversation_id, user_email)
                    VALUES (@id, @email);
                    """, con, tx);
                insert.Parameters.Add("@id", SqlDbType.Int).Value = id;
                insert.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = email;
                insert.ExecuteNonQuery();
                members.Add(email);
            }
            tx.Commit();

            // Cập nhật danh sách nhóm cho cả thành viên mới đang trực tuyến.
            foreach (string email in members)
                foreach (var session in GetOnlineVoiceSessions(email))
                    session.Send($"GROUP_UPDATED|{id}");
            string? activeCall = voiceCalls?.GetGroupCallId(id);
            if (activeCall != null)
                foreach (string email in added)
                    foreach (var session in GetOnlineVoiceSessions(email))
                        session.Send($"CALL_GROUP_AVAILABLE|{id}|{activeCall}");
            return "OK|GROUP_ADD";
        }
    }
}

