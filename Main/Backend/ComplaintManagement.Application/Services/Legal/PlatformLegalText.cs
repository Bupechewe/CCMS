namespace ComplaintManagement.Application.Services.Legal;

public static class LegalKinds
{
    public const string Privacy = "privacy";
    public const string Terms = "terms";

    public static bool IsKnown(string? kind) => kind is Privacy or Terms;
}

/// <summary>
/// The platform's placeholder wording. It is a draft, used wherever an organization has not published its own.
/// Plain text: a line starting with "## " is a heading and a blank line separates paragraphs.
/// </summary>
public static class PlatformLegalText
{
    /// <summary>Raise this, with the date, when the terms below change; accounts are then asked again.</summary>
    public const int TermsVersion = 1;
    public const int PrivacyVersion = 1;
    public static readonly DateTime TermsPublishedAt = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Shown with every privacy and terms text, including an organization's own, so it cannot be left out.</summary>
    public const string SuspensionRetentionNotice =
        "If the platform suspends an organization, scheduled deletion of its data is paused. " +
        "Complaints, attachments and account details connected with that organization may then be kept longer " +
        "than usual, until the organization is restored.";

    public const string Terms = """
        ## Using this service
        This service records complaints made to organizations and the replies to them. Use it only to raise, follow and handle genuine complaints. Do not use it to harass anyone, to send unlawful material or to try to reach information that is not yours.

        ## Your account
        Keep your password and backup codes private. You are responsible for what is done with your account. An account may be suspended if it is misused.

        ## What you submit
        You remain responsible for what you write and upload. The organization you send a complaint to can read it, keep it as part of its records and act on it. Do not include other people's personal details unless the complaint needs them.

        ## Deleting your account
        You can ask for your account to be deleted. It is deactivated at once, you have 30 days to change your mind, and your name, email address and profile are then removed. Complaints, messages and audit records are kept for the organization's records.

        ## No guarantee of outcome
        The service passes complaints on. It does not promise that a complaint will be upheld or answered within a particular time, and it is not an emergency service.

        ## Changes
        When these terms change you are asked to accept the new version before you continue.
        """;

    public const string Privacy = """
        ## What is collected
        Your name, email address and password (stored only as a one-way hash); complaints, messages and files you send; the terms you accepted; and security records such as sign-in times and network addresses.

        ## Why
        To run your account, deliver and handle complaints, tell you about replies, keep the service secure and give the organization a record of what happened.

        ## Who can see it
        Staff of the organization you complain to can see the complaint and what you send with it, according to their role. Internal notes are visible to staff only. Platform administrators manage accounts and organizations but cannot open complaints. Anonymous complaints carry no name or email address.

        ## How long it is kept
        Anonymous complaint content is removed after the period the organization sets. Account security records are kept for five years. After an account is deleted, personal account details are removed while complaints, messages and audit records are kept.

        ## Your choices
        You can correct your name in account settings, ask the organization about the complaints it holds, and ask for your account to be deleted.

        ## Contact
        Contact the organization you dealt with, using the contact details on its complaint page.
        """;
}
