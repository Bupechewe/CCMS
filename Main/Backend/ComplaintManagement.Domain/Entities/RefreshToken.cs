namespace ComplaintManagement.Domain.Entities;

/// <summary>
/// One refresh token of a signed-in browser. Only its keyed hash is kept. Each use replaces it with a new
/// token of the same family, so a token that is presented twice shows that somebody copied it.
/// </summary>
public sealed class RefreshToken
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public Guid FamilyId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    /// <summary>The account's session version when the token was issued; a later change ends the token.</summary>
    public string SessionVersion { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    /// <summary>The latest time any token of this family may be used, however often it is refreshed.</summary>
    public DateTime FamilyExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
