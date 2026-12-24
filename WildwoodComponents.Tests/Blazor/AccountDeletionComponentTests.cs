using Bunit;
using Microsoft.Extensions.DependencyInjection;
using WildwoodComponents.Blazor.Components.Account;
using WildwoodComponents.Blazor.Services;
using WildwoodComponents.Shared.Models;

namespace WildwoodComponents.Tests.Blazor;

/// <summary>
/// "Delete my account" and "Download my data" on Blazor: the typed DELETE guard, the confirmation
/// method the API asks for, the scheduled state with "Keep my account", immediate erasure, and the
/// API's refusal text reaching the user.
/// </summary>
public class AccountDeletionComponentTests : IDisposable
{
    private readonly BunitContext _ctx = new();
    private readonly ServiceFake _account;
    private readonly List<string> _calls = new();
    private AccountDeletionStatus _status = new() { Enabled = true, GracePeriodDays = 7, ExportEnabled = true, Confirmation = AccountDeletionConfirmation.Password };

    public AccountDeletionComponentTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var account = ServiceFake.Create<IAccountDeletionService>(out _account);
        var theme = ServiceFake.Create<IComponentThemeService>(out var themeFake);
        themeFake.Handle("GetCurrentThemeAsync", _ => Task.FromResult(new ComponentTheme()));
        _account.Handle("GetStatusAsync", _ => Task.FromResult(_status));
        _account.Handle("SetAuthToken", a => { _calls.Add($"token:{a![0]}"); return null; });

        _ctx.Services.AddSingleton(account);
        _ctx.Services.AddSingleton(theme);
        _ctx.Services.AddSingleton(ServiceFake.Create<ILocalStorageService>(out _));
        _ctx.Services.AddLogging();
    }

    public void Dispose() => _ctx.Dispose();

    private IRenderedComponent<AccountDeletionComponent> Render(
        Action<AccountDeletionResult>? scheduled = null,
        Action<AccountDeletionResult>? completed = null,
        Action? cancelled = null) =>
        _ctx.Render<AccountDeletionComponent>(p => p
            .Add(c => c.AuthToken, "jwt-1")
            .Add(c => c.OnDeletionScheduled, r => scheduled?.Invoke(r))
            .Add(c => c.OnDeletionCompleted, r => completed?.Invoke(r))
            .Add(c => c.OnDeletionCancelled, () => cancelled?.Invoke()));

    [Fact]
    public void Delete_StaysDisabled_UntilThePasswordAndTheTypedWordAreBothThere()
    {
        var cut = Render();
        var submit = () => cut.Find("[data-ww-account-deletion-submit]");

        Assert.True(submit().HasAttribute("disabled"));
        cut.Find("[data-ww-account-deletion-confirm]").Input("DELETE");
        Assert.True(submit().HasAttribute("disabled"), "no password yet");
        cut.Find("[data-ww-account-deletion-password]").Input("hunter2");
        Assert.False(submit().HasAttribute("disabled"));
        cut.Find("[data-ww-account-deletion-confirm]").Input("delete");
        Assert.True(submit().HasAttribute("disabled"), "the word must match exactly");
    }

    [Fact]
    public void Delete_SendsThePassword_ShowsTheScheduledDate_AndRaisesOnDeletionScheduled()
    {
        string? sentPassword = null;
        _account.Handle("RequestDeletionAsync", a =>
        {
            sentPassword = (string?)a![0];
            return Task.FromResult(new AccountDeletionResult { RequestId = "req-1", Status = "Scheduled", ScheduledFor = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc) });
        });
        AccountDeletionResult? raised = null;
        var cut = Render(scheduled: r => raised = r);

        cut.Find("[data-ww-account-deletion-password]").Input("hunter2");
        cut.Find("[data-ww-account-deletion-confirm]").Input("DELETE");
        cut.Find("[data-ww-account-deletion-submit]").Click();

        Assert.Equal("hunter2", sentPassword);
        Assert.Equal("req-1", raised?.RequestId);
        cut.WaitForElement("[data-ww-account-deletion-state='scheduled']");
        // Every session is revoked by now, so cancelling here could only be refused.
        Assert.Empty(cut.FindAll("[data-ww-account-deletion-cancel]"));
    }

    [Fact]
    public void AScheduledDeletion_ShowsKeepMyAccount_AndCancellingReturnsToTheForm()
    {
        _status.Pending = new PendingDeletion { RequestId = "req-9", ScheduledFor = DateTime.UtcNow.AddDays(3) };
        var cancelCalled = false;
        _account.Handle("CancelAsync", _ => { cancelCalled = true; return Task.CompletedTask; });
        var raised = false;
        var cut = Render(cancelled: () => raised = true);

        Assert.NotNull(cut.Find("[data-ww-account-deletion-state='pending']"));
        cut.Find("[data-ww-account-deletion-cancel]").Click();

        Assert.True(cancelCalled);
        Assert.True(raised);
        cut.WaitForElement("[data-ww-account-deletion-state='ready']");
    }

    [Fact]
    public void AnImmediateErasure_ShowsTheErasureReference_AndRaisesOnDeletionCompleted()
    {
        _status.GracePeriodDays = 0;
        _account.Handle("RequestDeletionAsync", _ => Task.FromResult(new AccountDeletionResult { RequestId = "req-2", Status = "Completed", ErasureReference = "ref-42" }));
        AccountDeletionResult? raised = null;
        var cut = Render(completed: r => raised = r);

        Assert.Contains("right away", cut.Markup);
        cut.Find("[data-ww-account-deletion-password]").Input("hunter2");
        cut.Find("[data-ww-account-deletion-confirm]").Input("DELETE");
        cut.Find("[data-ww-account-deletion-submit]").Click();

        Assert.Equal("ref-42", raised?.ErasureReference);
        Assert.Equal("ref-42", cut.Find("[data-ww-erasure-reference]").TextContent);
    }

    [Fact]
    public void WithoutAPassword_TheUserGetsAnEmailedCode_AndDeleteNeedsIt()
    {
        _status.Confirmation = AccountDeletionConfirmation.EmailCode;
        var codeSent = false;
        string? sentCode = null;
        _account.Handle("SendConfirmationCodeAsync", _ => { codeSent = true; return Task.CompletedTask; });
        _account.Handle("RequestDeletionAsync", a =>
        {
            sentCode = (string?)a![1];
            return Task.FromResult(new AccountDeletionResult { RequestId = "req-3", Status = "Scheduled", ScheduledFor = DateTime.UtcNow.AddDays(7) });
        });
        var cut = Render();

        Assert.Empty(cut.FindAll("[data-ww-account-deletion-password]"));
        cut.Find("[data-ww-account-deletion-confirm]").Input("DELETE");
        Assert.True(cut.Find("[data-ww-account-deletion-submit]").HasAttribute("disabled"), "no code yet");

        cut.Find("[data-ww-account-deletion-send-code]").Click();
        Assert.True(codeSent);
        cut.Find("[data-ww-account-deletion-code]").Input("123456");
        cut.Find("[data-ww-account-deletion-submit]").Click();

        Assert.Equal("123456", sentCode);
    }

    [Fact]
    public void TheApisRefusal_IsWhatTheUserSees()
    {
        _account.Handle("RequestDeletionAsync", _ => Task.FromException<AccountDeletionResult>(
            new AccountDeletionException("That confirmation did not match.", "CONFIRMATION_INVALID", System.Net.HttpStatusCode.Unauthorized)));
        var cut = Render();

        cut.Find("[data-ww-account-deletion-password]").Input("wrong");
        cut.Find("[data-ww-account-deletion-confirm]").Input("DELETE");
        cut.Find("[data-ww-account-deletion-submit]").Click();

        Assert.Contains("That confirmation did not match.", cut.Find("[data-ww-account-deletion-error]").TextContent);
    }

    /// <summary>The same words React, React Native and Swift show under the grace-period sentence.</summary>
    internal const string WhatIsKept =
        "We delete your account and your personal data. An organization you belong to may keep the work you did there, no longer linked to your account. Records the law requires us to keep, such as payments, are kept without your name or email.";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(30)]
    public void TheReadyCard_SaysWhatIsKept_RightAfterTheGracePeriodSentence(int graceDays)
    {
        _status.GracePeriodDays = graceDays;
        var cut = Render();

        var paragraphs = cut.Find("[data-ww-account-deletion-state='ready']").QuerySelectorAll("p");
        var grace = paragraphs.Select((p, i) => (p, i)).Single(x => x.p.TextContent.Contains(graceDays <= 0 ? "right away" : "Sign back in before then")).i;
        var kept = paragraphs[grace + 1];
        Assert.Equal(WhatIsKept, kept.TextContent);
        Assert.Contains("text-muted", kept.ClassList);
        Assert.Contains("small", kept.ClassList);
    }

    [Fact]
    public void WhatIsKept_IsNotShown_WhileADeletionIsPending()
    {
        _status.Pending = new PendingDeletion { RequestId = "req-9", ScheduledFor = DateTime.UtcNow.AddDays(3) };
        var cut = Render();

        Assert.NotNull(cut.Find("[data-ww-account-deletion-state='pending']"));
        Assert.DoesNotContain(WhatIsKept, cut.Markup);
    }

    [Fact]
    public void WhatIsKept_IsNotShown_WhenSelfServiceIsOff()
    {
        _status.Enabled = false;
        var cut = Render();

        Assert.NotNull(cut.Find("[data-ww-account-deletion-state='disabled']"));
        Assert.DoesNotContain(WhatIsKept, cut.Markup);
    }

    [Fact]
    public void WhatIsKept_IsGone_OnceTheDeletionIsScheduled()
    {
        _account.Handle("RequestDeletionAsync", _ => Task.FromResult(new AccountDeletionResult { RequestId = "req-1", Status = "Scheduled", ScheduledFor = DateTime.UtcNow.AddDays(7) }));
        var cut = Render();

        cut.Find("[data-ww-account-deletion-password]").Input("hunter2");
        cut.Find("[data-ww-account-deletion-confirm]").Input("DELETE");
        cut.Find("[data-ww-account-deletion-submit]").Click();

        cut.WaitForElement("[data-ww-account-deletion-state='scheduled']");
        Assert.DoesNotContain(WhatIsKept, cut.Markup);
    }

    [Fact]
    public void WhatIsKept_IsGone_OnceTheAccountIsErased()
    {
        _status.GracePeriodDays = 0;
        _account.Handle("RequestDeletionAsync", _ => Task.FromResult(new AccountDeletionResult { RequestId = "req-2", Status = "Completed", ErasureReference = "ref-42" }));
        var cut = Render();

        cut.Find("[data-ww-account-deletion-password]").Input("hunter2");
        cut.Find("[data-ww-account-deletion-confirm]").Input("DELETE");
        cut.Find("[data-ww-account-deletion-submit]").Click();

        cut.WaitForElement("[data-ww-account-deletion-state='erased']");
        Assert.DoesNotContain(WhatIsKept, cut.Markup);
    }

    [Fact]
    public void WhenTheAppTurnedSelfServiceOff_ThereIsNoDeleteButton_ButExportStillWorks()
    {
        _status.Enabled = false;
        var cut = Render();

        Assert.Empty(cut.FindAll("[data-ww-account-deletion-submit]"));
        Assert.NotNull(cut.Find("[data-ww-account-deletion-state='disabled']"));
        Assert.NotNull(cut.Find("[data-ww-account-export-button]"));
    }

    [Fact]
    public void Export_DownloadsTheFileTheApiReturned()
    {
        _account.Handle("ExportAsync", _ => Task.FromResult(new AccountDataExport
        {
            Content = System.Text.Encoding.UTF8.GetBytes("{}"), FileName = "account-export-2026-12-18.json", ContentType = "application/json",
        }));
        var module = _ctx.JSInterop.SetupModule(m => m.Identifier == "import");
        var cut = Render();

        cut.Find("[data-ww-account-export-button]").Click();

        var call = module.VerifyInvoke("downloadFile");
        Assert.Equal("account-export-2026-12-18.json", call.Arguments[0]);
        Assert.Equal(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{}")), call.Arguments[2]);
    }

    [Fact]
    public void ExportHidden_WhenTheAppTurnedItOff()
    {
        _status.ExportEnabled = false;
        var cut = Render();

        Assert.Empty(cut.FindAll("[data-ww-account-export-button]"));
    }

    [Fact]
    public void Banner_ShowsOnlyWhileADeletionIsPending_AndCancels()
    {
        var hidden = _ctx.Render<PendingDeletionBanner>(p => p.Add(c => c.AuthToken, "jwt-1"));
        Assert.Empty(hidden.FindAll("[data-ww-pending-deletion]"));

        var cancelCalled = false;
        _account.Handle("CancelAsync", _ => { cancelCalled = true; return Task.CompletedTask; });
        var shown = _ctx.Render<PendingDeletionBanner>(p => p
            .Add(c => c.AuthToken, "jwt-1")
            .Add(c => c.Pending, new PendingDeletion { RequestId = "req-1", ScheduledFor = DateTime.UtcNow.AddDays(2) }));
        shown.Find("[data-ww-pending-deletion-cancel]").Click();

        Assert.True(cancelCalled);
        Assert.Empty(shown.FindAll("[data-ww-pending-deletion]"));
    }

    [Fact]
    public void Banner_RendersNothing_WhenSignedOut()
    {
        _status.Pending = new PendingDeletion { RequestId = "req-1", ScheduledFor = DateTime.UtcNow.AddDays(2) };
        var cut = _ctx.Render<PendingDeletionBanner>();

        Assert.Empty(cut.FindAll("[data-ww-pending-deletion]"));
    }
}
