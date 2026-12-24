using SampleChatApp.Ui;

namespace SampleChatApp
{
    public partial class Main
    {
        private sealed class GroupAddPayload : CredentialsPayload
        {
            public int ConversationId { get; set; }
            public List<string> MemberEmails { get; set; } = new();
        }

        private async Task AddGroupMembersAsync()
        {
            if (conversations.Selected is not ConversationItem { IsGroup: true, ConversationId: int id } group)
            {
                MessageBox.Show(this, "Hãy chọn một nhóm trước.", "Thêm thành viên");
                return;
            }

            var existing = new HashSet<string>(
                group.Members?.Select(m => m.Email) ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            var candidates = conversations.Friends().Where(f => !existing.Contains(f.Email)).ToList();
            if (candidates.Count == 0)
            {
                MessageBox.Show(this, "Không còn bạn bè nào để thêm vào nhóm.", "Thêm thành viên");
                return;
            }

            using var dialog = new AddGroupMembersDialog(candidates);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            var payload = new GroupAddPayload
            {
                Email = email_login, Password = password_login,
                ConversationId = id, MemberEmails = dialog.SelectedEmails
            };
            try
            {
                string response = await Task.Run(() => ServerApi.Send("GROUP_ADD", payload));
                if (IsDisposed) return;
                if (response != "OK|GROUP_ADD")
                {
                    string message = response switch
                    {
                        "ERR|GROUP_FULL" => "Nhóm đã đạt giới hạn 50 thành viên.",
                        "ERR|NOT_FRIENDS" => "Chỉ có thể thêm bạn bè đã xác nhận.",
                        "ERR|DENIED" => "Bạn không có quyền thêm thành viên.",
                        _ => "Không thêm được thành viên: " + response
                    };
                    MessageBox.Show(this, message, "Thêm thành viên", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                await LoadContactsAsync();
            }
            catch (Exception ex)
            {
                if (!IsDisposed) MessageBox.Show(this, "Không thêm được thành viên: " + ex.Message, "Thêm thành viên");
            }
        }

        // Thành viên có thể bỏ qua lời mời và vào sau bằng nút gọi của nhóm.
        private void OnGroupCallAvailable(int groupId, string callId)
        {
            if (voiceCall == null || voiceCall.State != VoiceCallState.Idle) return;
            string title = conversations.FindByConversation(groupId)?.DisplayName ?? $"Nhóm {groupId}";
            if (MessageBox.Show(this, $"Cuộc gọi nhóm {title} đang diễn ra. Bạn muốn tham gia?",
                "Cuộc gọi nhóm", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                voiceCall.StartGroupCall(groupId, title, callId);
        }
    }
}

