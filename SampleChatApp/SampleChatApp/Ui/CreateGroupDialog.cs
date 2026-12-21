using System.Drawing;

namespace SampleChatApp.Ui
{
    // Hộp thoại tạo phòng chat nhóm: đặt tên + tick chọn bạn bè (tối thiểu 2 người, cộng người tạo là 3).
    internal sealed class CreateGroupDialog : Form
    {
        public const int MinFriends = 2;

        private readonly TextBox titleBox = new();
        private readonly CheckedListBox friendList = new();
        private readonly Label hint = new();
        private readonly Button createButton = new();
        private readonly Button cancelButton = new();

        public string GroupTitle => titleBox.Text.Trim();

        public List<string> SelectedEmails =>
            friendList.CheckedItems.Cast<ConversationItem>().Select(f => f.Email).ToList();

        public CreateGroupDialog(IReadOnlyList<ConversationItem> friends)
        {
            Text = "Tạo nhóm chat";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(400, 470);

            var titleLabel = new Label
            {
                Text = "Tên nhóm",
                Bounds = new Rectangle(20, 16, 360, 20),
            };
            titleBox.Bounds = new Rectangle(24, 46, 352, 24);
            titleBox.MaxLength = 100;
            titleBox.PlaceholderText = "Đặt tên cho nhóm";

            var friendLabel = new Label
            {
                Text = $"Chọn thành viên (ít nhất {MinFriends} bạn)",
                Bounds = new Rectangle(20, 92, 360, 20),
            };

            friendList.Bounds = new Rectangle(20, 118, 360, 270);
            friendList.BorderStyle = BorderStyle.None;
            friendList.BackColor = Theme.Input;
            friendList.ForeColor = Theme.Text;
            friendList.Font = Theme.Body;
            friendList.CheckOnClick = true;
            friendList.IntegralHeight = false;
            foreach (ConversationItem f in friends)
                friendList.Items.Add(f);

            hint.Bounds = new Rectangle(20, 394, 360, 20);
            createButton.Text = "Tạo nhóm";
            createButton.Bounds = new Rectangle(276, 424, 104, 34);
            cancelButton.Text = "Hủy";
            cancelButton.Bounds = new Rectangle(160, 424, 104, 34);
            cancelButton.DialogResult = DialogResult.Cancel;
            createButton.DialogResult = DialogResult.OK;

            Controls.AddRange(
                new Control[]
                {
                    titleLabel,
                    titleBox,
                    friendLabel,
                    friendList,
                    hint,
                    createButton,
                    cancelButton,
                }
            );
            Theme.StyleForm(this);
            Theme.StylePrimary(createButton);
            Theme.StyleSecondary(cancelButton);
            hint.ForeColor = Theme.Faint;
            hint.Font = Theme.Small;
            AcceptButton = createButton;
            CancelButton = cancelButton;

            titleBox.TextChanged += (_, _) => UpdateState();
            // ItemCheck chạy trước khi CheckedItems đổi: đợi một nhịp rồi mới đếm.
            friendList.ItemCheck += (_, _) => BeginInvoke(new Action(UpdateState));
            UpdateState();
        }

        private void UpdateState()
        {
            int picked = friendList.CheckedItems.Count;
            bool titleOk = GroupTitle.Length > 0;
            createButton.Enabled = titleOk && picked >= MinFriends;
            createButton.BackColor = createButton.Enabled ? Theme.Accent : Theme.Hex(0x4E5058);
            hint.Text =
                $"Đã chọn {picked} bạn"
                + (picked < MinFriends ? $" (cần ít nhất {MinFriends})" : "");
        }
    }
}
