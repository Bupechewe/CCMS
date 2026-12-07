namespace ComplaintManagement.Application.Interfaces;

/// <summary>Signs and hides paging cursors so a client cannot forge or read them.</summary>
public interface ICursorProtector
{
    string Protect(string value);
    string Unprotect(string value);
}
