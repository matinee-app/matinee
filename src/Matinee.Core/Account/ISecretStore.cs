namespace Matinee.Core.Account;

/// <summary>Where access tokens are kept (Windows: DPAPI). Platform code implements it; Core never sees how.</summary>
public interface ISecretStore
{
    /// <summary>The stored token, or null when there is none or it can't be read (corrupt, another user).</summary>
    string? ReadToken();

    void WriteToken(string token);

    void DeleteToken();

    /// <summary>The token kept for a sign-in, or null when there is none or it can't be read.</summary>
    string? ReadToken(string signInId);

    void WriteToken(string signInId, string token);

    void DeleteToken(string signInId);

    /// <summary>Copies the pre-profiles token (token.bin), if any, to signInId; the old copy stays. False when there's none.</summary>
    bool AdoptLegacyToken(string signInId);
}
