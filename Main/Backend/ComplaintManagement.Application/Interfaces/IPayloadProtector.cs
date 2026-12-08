namespace ComplaintManagement.Application.Interfaces;

/// <summary>Encrypts text that is stored for a short time, such as a saved response.</summary>
public interface IPayloadProtector
{
    string Protect(string value);
    string Unprotect(string value);
}
