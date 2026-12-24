using WildwoodComponents.Tests.Blazor;
using WildwoodComponents.Tests.TestHelpers;

namespace WildwoodComponents.Tests.Razor;

/// <summary>
/// The Razor "Delete my account" card says what is kept after a deletion, in the same words as the
/// other stacks. The .cshtml is not rendered in this test project (see
/// <see cref="AIChatViewComponentTests"/>), so the markup is pinned by reading the file: the
/// paragraph has to sit inside the ready block, after both grace-period sentences, so that
/// account-deletion.js hides it whenever it hides that block.
/// </summary>
public class AccountDeletionViewSourceTests
{
    private static string ViewSource() => File.ReadAllText(Path.Combine(
        NodeSelfTest.RepoRoot(), "WildwoodComponents.Razor", "Views", "Shared", "Components",
        "AccountDeletion", "Default.cshtml"));

    private static string ReadyBlock(string source)
    {
        var start = source.IndexOf("data-ww-account-deletion-state=\"ready\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "the ready block is missing");
        var end = source.IndexOf("data-ww-account-deletion-state=\"scheduled\"", start, StringComparison.Ordinal);
        Assert.True(end > start, "the scheduled block should follow the ready block");
        return source[start..end];
    }

    [Fact]
    public void The_ready_block_says_what_is_kept_after_the_grace_period_sentence()
    {
        var ready = ReadyBlock(ViewSource());

        var kept = $"<p class=\"small text-muted\">{AccountDeletionComponentTests.WhatIsKept}</p>";
        var keptAt = ready.IndexOf(kept, StringComparison.Ordinal);
        Assert.True(keptAt >= 0, "the what-is-kept paragraph is missing from the ready block");

        // After both grace-period sentences (it is shown whatever the grace period is), and before
        // the confirmation inputs.
        Assert.True(ready.IndexOf("right away. It cannot be undone.", StringComparison.Ordinal) < keptAt);
        Assert.True(ready.IndexOf("Sign back in before then to keep your account.", StringComparison.Ordinal) < keptAt);
        Assert.True(keptAt < ready.IndexOf("data-ww-account-deletion-confirm", StringComparison.Ordinal));
    }

    [Fact]
    public void What_is_kept_appears_once_and_only_in_the_ready_block()
    {
        var source = ViewSource();
        var first = source.IndexOf(AccountDeletionComponentTests.WhatIsKept, StringComparison.Ordinal);

        Assert.True(first >= 0);
        Assert.Equal(-1, source.IndexOf(AccountDeletionComponentTests.WhatIsKept, first + 1, StringComparison.Ordinal));
        Assert.Contains(AccountDeletionComponentTests.WhatIsKept, ReadyBlock(source));
    }
}
