using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

/// <summary>Each event reaches exactly the people it is meant for.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class NotificationRecipientTests(SqlServerFixture sqlServer) : NotificationTestBase(sqlServer)
{
    [Fact]
    public async Task RemovingAMember_UnassignsTheirOpenComplaints_AuditsIt_AndTellsAdministrators()
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var administrator = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await ArrangeComplaintAsync(complainant, handler.UserId);
        var resolvedId = await Db(async db =>
        {
            var resolved = new Complaint
            {
                OrganizationId = _organizationAId, Subject = "Already resolved", Description = "Done",
                SubmittedAt = DateTime.UtcNow.AddDays(-2), ResolvedAt = DateTime.UtcNow.AddDays(-1),
                AssignedToUserId = handler.UserId
            };
            db.Complaints.Add(resolved);
            await db.SaveChangesAsync(Ct);
            return resolved.Id;
        });

        await ReadAsync(_userId, HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{handler.MembershipId}", expected: HttpStatusCode.NoContent);

        var assignees = await Db(db => db.Complaints.Where(c => c.Id == _complaintAId || c.Id == resolvedId)
            .ToDictionaryAsync(c => c.Id, c => c.AssignedToUserId, Ct));
        Assert.Null(assignees[_complaintAId]);
        Assert.Equal(handler.UserId, assignees[resolvedId]);

        var audit = await Db(db => db.OrganizationAuditEvents.SingleAsync(
            a => a.EventType == NotificationEvents.Unassigned, Ct));
        Assert.Equal((_complaintAId, handler.UserId, _userId),
            (audit.TargetComplaintId, audit.TargetUserId, audit.ActorUserId));
        var history = await Db(db => db.ComplaintAssignmentHistory.SingleAsync(h => h.ComplaintId == _complaintAId, Ct));
        Assert.Equal((handler.UserId, null), (history.PreviousAssigneeUserId, history.AssignedToUserId));

        // The owner and the administrator, not the other handler, the removed member or the complainant.
        await AssertToldOnly(NotificationEvents.Unassigned, _userId, administrator.UserId);
        Assert.Equal(4, await NotificationCountAsync());
        await DeliverAsync();
        Assert.Equal(2, _emailService.Sent.Count);
    }

    [Fact]
    public async Task PublicReply_TellsOnlyTheRegisteredNonMemberComplainant()
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await ArrangeComplaintAsync(complainant, handler.UserId);

        await StaffMessageAsync(handler.UserId, "PublicReply", "We are looking into it.");

        await AssertToldOnly(NotificationEvents.PublicReply, complainant);
        Assert.Equal(2, await NotificationCountAsync());

        await DeliverAsync();
        var email = Assert.Single(_emailService.Sent);
        Assert.Equal(await EmailOf(complainant), email.Recipient);
    }

    [Fact]
    public async Task PublicReply_TellsAMemberComplainant()
    {
        var complainant = await CreateMemberAsync("Complainant", _organizationAId);
        await ArrangeComplaintAsync(complainant.UserId);

        await StaffMessageAsync(_userId, "PublicReply", "Noted.");

        await AssertToldOnly(NotificationEvents.PublicReply, complainant.UserId);
    }

    [Fact]
    public async Task InternalNote_NeverNotifiesTheComplainantInAnyChannel()
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await ArrangeComplaintAsync(complainant, handler.UserId);

        await StaffMessageAsync(handler.UserId, "InternalNote", "Private staff remark");
        await StaffMessageAsync(_userId, "InternalNote", "Another private remark");
        await DeliverAsync();

        Assert.Equal(0, await NotificationCountAsync());
        Assert.Empty(_emailService.Sent);
        var inbox = await ReadAsync(complainant, HttpMethod.Get, "/api/me/notifications");
        Assert.Empty(inbox.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task ComplainantReply_TellsOnlyTheAssignedHandler()
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        var reference = await ArrangeComplaintAsync(complainant, handler.UserId);

        await ComplainantReplyAsync(complainant, reference);

        await AssertToldOnly(NotificationEvents.ComplainantReplied, handler.UserId);
    }

    [Fact]
    public async Task ComplainantReply_WhenUnassigned_TellsOwnerAndAdministratorsOnly()
    {
        var complainant = await CreateOutsiderAsync();
        var administrator = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await CreateMemberAsync("Member", _organizationAId);
        await CreateMemberAsync("Complainant", _organizationAId);
        await CreateMemberAsync("OrganizationAdministrator", _organizationBId);
        var deactivated = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await DeactivateMembershipAsync(deactivated.MembershipId);
        var disabled = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await Db(db => db.Users.Where(u => u.Id == disabled.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, false), Ct));
        var reference = await ArrangeComplaintAsync(complainant);

        await ComplainantReplyAsync(complainant, reference);

        await AssertToldOnly(NotificationEvents.ComplainantReplied, _userId, administrator.UserId);
    }

    [Theory]
    [InlineData("deactivated")]
    [InlineData("removed-role")]
    public async Task ComplainantReply_WhenTheHandlerLostAccess_TellsAdministratorsInstead(string how)
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var reference = await ArrangeComplaintAsync(complainant, handler.UserId);
        if (how == "deactivated") await DeactivateMembershipAsync(handler.MembershipId);
        else await Db(db => db.OrganizationMemberships.Where(m => m.Id == handler.MembershipId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Role, "Complainant"), Ct));

        await ComplainantReplyAsync(complainant, reference);

        await AssertToldOnly(NotificationEvents.ComplainantReplied, _userId);
    }

    [Theory]
    [InlineData("guest")]
    [InlineData("anonymous")]
    public async Task ComplainantWithoutAnAccount_IsNeverToldOrEmailed_ButStaffAre(string mode)
    {
        await Db(db => db.Organizations.Where(o => o.Id == _organizationAId).ExecuteUpdateAsync(set => set
            .SetProperty(o => o.AllowGuestSubmissions, true)
            .SetProperty(o => o.AllowAnonymousSubmissions, true), Ct));
        var named = mode == "guest";
        using var submit = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints",
            new
            {
                acceptedTerms = "platform:1", subject = "No account", description = "Details", submissionMode = mode,
                guestName = named ? "Visitor" : null, guestEmail = named ? "visitor@example.invalid" : null
            }, Ct);
        Assert.Equal(HttpStatusCode.Created, submit.StatusCode);
        using var created = JsonDocument.Parse(await submit.Content.ReadAsStringAsync(Ct));
        var reference = created.RootElement.GetProperty("reference").GetString()!;
        var credential = created.RootElement.GetProperty("guestAccessToken").GetString()!;
        var complaintId = await Db(db => db.Complaints.Where(c => c.PublicReference == reference).Select(c => c.Id).SingleAsync(Ct));

        await SendAsync(AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{complaintId}/messages"),
            new { messageType = "PublicReply", body = "Thank you." });
        var toNobody = await RecipientsAsync(NotificationEvents.PublicReply, complaintId);
        Assert.Empty(toNobody.Email);
        Assert.Empty(toNobody.InApp);

        var reply = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/messages");
        reply.Headers.Add("X-Guest-Access-Token", credential);
        await SendAsync(reply, new { body = "Anything further?" });
        var staff = await RecipientsAsync(NotificationEvents.ComplainantReplied, complaintId);
        Assert.Equal([_userId], staff.Email);
        Assert.Equal([_userId], staff.InApp);

        await DeliverAsync();
        var owner = await EmailOf(_userId);
        Assert.NotEmpty(_emailService.Sent);
        Assert.All(_emailService.Sent, sent =>
        {
            Assert.Equal(owner, sent.Recipient);
            Assert.DoesNotContain(credential, sent.HtmlBody);
        });
    }

    [Fact]
    public async Task StatusChange_ReachesANonMemberComplainant()
    {
        var complainant = await CreateOutsiderAsync();
        await ArrangeComplaintAsync(complainant);
        var stateId = await Db(async db =>
        {
            var workflow = new WorkflowDefinition { OrganizationId = _organizationAId, Name = "Notify", IsActive = true };
            db.WorkflowDefinitions.Add(workflow);
            await db.SaveChangesAsync(Ct);
            var open = new WorkflowState { WorkflowDefinitionId = workflow.Id, Name = "Open", Code = "OPEN", IsInitial = true, LifecycleStage = "Active" };
            var working = new WorkflowState { WorkflowDefinitionId = workflow.Id, Name = "Working", Code = "WORKING", LifecycleStage = "Active" };
            db.WorkflowStates.AddRange(open, working);
            await db.SaveChangesAsync(Ct);
            db.WorkflowTransitions.Add(new WorkflowTransition { WorkflowDefinitionId = workflow.Id, FromStateId = open.Id, ToStateId = working.Id, Name = "Start" });
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct);
            complaint.WorkflowStateId = open.Id;
            await db.SaveChangesAsync(Ct);
            return working.Id;
        });

        await SendAsync(AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status"),
            new { targetStateId = stateId }, HttpStatusCode.OK);

        await AssertToldOnly(NotificationEvents.StatusChanged, complainant);
        await DeliverAsync();
        Assert.Equal(await EmailOf(complainant), Assert.Single(_emailService.Sent).Recipient);
    }

    [Fact]
    public async Task TheActorAndDeactivatedMembersAreNeverTold()
    {
        var administrator = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        var gone = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await DeactivateMembershipAsync(gone.MembershipId);
        // The complainant is also an administrator; replying on their own complaint tells the others only.
        var reference = await ArrangeComplaintAsync(administrator.UserId);

        await ComplainantReplyAsync(administrator.UserId, reference);

        await AssertToldOnly(NotificationEvents.ComplainantReplied, _userId);
    }

    [Fact]
    public async Task AComplainantIsNeverToldAboutStaffEvents()
    {
        // An administrator who submitted the complaint is a complainant for it, deadline alerts included.
        var submitter = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await ArrangeComplaintAsync(submitter.UserId);
        await Db(async db =>
        {
            var policy = new OrganizationSlaPolicy { OrganizationId = _organizationAId, IsActive = true, ResponseTargetMinutes = 30, ResolutionTargetMinutes = 60 };
            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync(Ct);
            var started = DateTime.UtcNow.AddHours(-3);
            db.ComplaintSlas.Add(new ComplaintSla
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, PolicyId = policy.Id, CycleNumber = 1,
                ResponseTargetMinutes = 30, ResolutionTargetMinutes = 60, StartedAt = started,
                ResponseDueAt = started.AddMinutes(30), ResolutionDueAt = started.AddMinutes(60)
            });
            await db.SaveChangesAsync(Ct);
            return 0;
        });

        await ActivatorUtilities.CreateInstance<SlaEscalationWorker>(Factory.Services).ProcessPendingOnceAsync(Ct);

        await AssertToldOnly(NotificationEvents.ResponseOverdue, _userId);
        await AssertToldOnly(NotificationEvents.ResolutionOverdue, _userId);
    }

    [Fact]
    public async Task SomeoneWhoLosesAccessBeforeDelivery_GetsNoEmail()
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var reference = await ArrangeComplaintAsync(complainant, handler.UserId);
        await ComplainantReplyAsync(complainant, reference);
        await ArrangeComplaintAsync(complainant); // The handler is removed from the complaint.

        await DeliverAsync();

        Assert.Empty(_emailService.Sent);
        Assert.Equal("RecipientIneligible", await Db(db => db.NotificationOutboxMessages
            .Select(n => n.LastErrorCode).SingleAsync(Ct)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Preferences_SwitchEmailAndInAppOffIndependently(bool email, bool inApp)
    {
        var outsider = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var reference = await ArrangeComplaintAsync(outsider, handler.UserId);
        // The non-member sets account-level choices; the member sets organization choices.
        await ReadAsync(outsider, HttpMethod.Put, "/api/me/notifications/preferences",
            new { emailEnabled = email, inAppEnabled = inApp });
        await ReadAsync(handler.UserId, HttpMethod.Put,
            $"/api/organizations/{_organizationAId}/notifications/preferences/",
            new { emailEnabled = email, inAppEnabled = inApp });

        await StaffMessageAsync(handler.UserId, "PublicReply", "Reply");
        await ComplainantReplyAsync(outsider, reference);

        foreach (var (eventType, recipient) in new[]
        {
            (NotificationEvents.PublicReply, outsider), (NotificationEvents.ComplainantReplied, handler.UserId)
        })
        {
            var told = await RecipientsAsync(eventType);
            Assert.Equal(email ? new[] { recipient } : [], told.Email);
            Assert.Equal(inApp ? new[] { recipient } : [], told.InApp);
        }
    }

    [Fact]
    public async Task AccountPreferences_DefaultOn_AndKeepOneRowPerAccount()
    {
        var outsider = await CreateOutsiderAsync();
        var initial = await ReadAsync(outsider, HttpMethod.Get, "/api/me/notifications/preferences");
        Assert.True(initial.GetProperty("emailEnabled").GetBoolean());
        Assert.True(initial.GetProperty("inAppEnabled").GetBoolean());

        await ReadAsync(outsider, HttpMethod.Put, "/api/me/notifications/preferences", new { emailEnabled = false, inAppEnabled = true });
        await ReadAsync(outsider, HttpMethod.Put, "/api/me/notifications/preferences", new { emailEnabled = true, inAppEnabled = false });

        var saved = await Db(db => db.UserNotificationPreferences.SingleAsync(p => p.UserId == outsider, Ct));
        Assert.Null(saved.OrganizationId);
        Assert.True(saved.EmailEnabled);
        Assert.False(saved.InAppEnabled);
    }
}
