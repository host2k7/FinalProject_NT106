using SampleChatApp.Ui;
using Xunit;

[Trait("Category", "Unit")]
public class ConversationTabsTests
{
    private static ConversationItem Dm(string email, int conv, int unread = 0) =>
        new() { Username = email, Email = email, ConversationId = conv, UnreadCount = unread };

    private static ConversationItem Group(string name, int conv, int unread = 0) =>
        new() { Username = name, Email = $"group:{conv}", ConversationId = conv, IsGroup = true, UnreadCount = unread };

    private static ConversationList NewList()
    {
        var list = new ConversationList { MyEmail = "me@x" };
        list.SetItems(new[] { Dm("a@x", 1, 2), Group("Nhóm A", 10, 5), Dm("b@x", 2), Group("Nhóm B", 11) });
        return list;
    }

    private static List<int?> Shown(ConversationList list) =>
        list.Items.OfType<ConversationItem>().Select(i => i.ConversationId).ToList();

    [Fact]
    public void DefaultTab_ShowsOnlyDirectMessages()
    {
        Assert.Equal(new int?[] { 1, 2 }, Shown(NewList()));
    }

    [Fact]
    public void GroupTab_ShowsOnlyGroups()
    {
        var list = NewList();
        list.ShowGroups = true;
        Assert.Equal(new int?[] { 10, 11 }, Shown(list));
    }

    [Fact]
    public void Filter_AppliesWithinCurrentTab()
    {
        var list = NewList();
        list.ShowGroups = true;
        list.ApplyFilter("b");
        Assert.Equal(new int?[] { 11 }, Shown(list));
    }

    [Fact]
    public void UnreadIn_CountsPerTab()
    {
        var list = NewList();
        Assert.Equal(2, list.UnreadIn(groups: false));
        Assert.Equal(5, list.UnreadIn(groups: true));
    }

    [Fact]
    public void PushToHiddenTab_UpdatesItsUnreadWithoutShowingIt()
    {
        var list = NewList();
        int changed = 0;
        list.Changed += (_, _) => changed++;
        var push = new PushMessage(10, "a@x", DateTime.UtcNow, "hi", null, 0);
        Assert.True(list.ApplyPush(push, isOpen: false));
        Assert.Equal(6, list.UnreadIn(groups: true));
        Assert.Equal(new int?[] { 1, 2 }, Shown(list));
        Assert.True(changed > 0);
    }

    [Fact]
    public void SelectConversation_InOtherTab_SwitchesTab()
    {
        var list = NewList();
        Assert.True(list.SelectConversation(11));
        Assert.True(list.ShowGroups);
        Assert.Equal(11, list.Selected?.ConversationId);
    }

    [Fact]
    public void EmptyGroupTab_ShowsHint()
    {
        var list = new ConversationList();
        list.SetItems(new[] { Dm("a@x", 1) });
        list.ShowGroups = true;
        Assert.Equal("Chưa có nhóm nào. Bấm + để tạo nhóm.", Assert.Single(list.Items.Cast<object>()));
    }
}
