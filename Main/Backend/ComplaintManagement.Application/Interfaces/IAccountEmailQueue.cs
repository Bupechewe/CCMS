namespace ComplaintManagement.Application.Interfaces;

/// <summary>
/// Account emails that anyone may ask for are looked up and sent after the answer has gone, so the response
/// takes the same time whether or not the address has an account.
/// </summary>
public interface IAccountEmailQueue
{
    /// <summary>
    /// Runs the work later, with services of its own. It is held in memory only, so a code is never written
    /// anywhere, and work still waiting when the application stops abruptly is lost: the person asks again.
    /// </summary>
    void Enqueue(string? correlationId, Func<IServiceProvider, CancellationToken, Task> work);
}
