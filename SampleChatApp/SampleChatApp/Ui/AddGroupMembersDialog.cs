namespace SampleChatApp.Ui
{
    internal sealed class AddGroupMembersDialog : Form
    {
        private readonly CheckedListBox members = new();
        private readonly Button add = new() { Text = "Thêm", Enabled = false };

        public List<string> SelectedEmails =>
            members.CheckedItems.Cast<ConversationItem>().Select(c => c.Email).ToList();

        public AddGroupMembersDialog(IEnumerable<ConversationItem> friends)
        {
            Text = "Thêm thành viên";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(380, 380);

            var label = new Label { Text = "Chọn bạn bè để thêm vào nhóm", Bounds = new Rectangle(16, 12, 340, 24) };
            members.Bounds = new Rectangle(16, 42, 348, 278);
            members.CheckOnClick = true;
            foreach (var friend in friends) members.Items.Add(friend);
            add.Bounds = new Rectangle(256, 334, 108, 32);
            add.DialogResult = DialogResult.OK;
            var cancel = new Button { Text = "Hủy", Bounds = new Rectangle(140, 334, 108, 32), DialogResult = DialogResult.Cancel };
            members.ItemCheck += (_, e) =>
                add.Enabled = members.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : -1) > 0;
            Controls.AddRange(new Control[] { label, members, add, cancel });
            Theme.StyleForm(this);
            Theme.StylePrimary(add);
            Theme.StyleSecondary(cancel);
            AcceptButton = add;
            CancelButton = cancel;
        }
    }
}
