using Matinee.Core.Account;
using Matinee.Jellyfin;

namespace Matinee.App.Navigation;

/// <summary>
/// Wraps server calls. An expired or revoked token (401, <see cref="AuthExpiredException"/>) deletes the token stored
/// for <paramref name="signInId"/>, and only that one, and calls <paramref name="onExpired"/> (which sends the user to login) exactly once, however many calls
/// fail together. Other exceptions pass through. The account stays in <c>profiles.json</c>, so login can offer the
/// same server again.
/// One guard per session: once the session ends it is <see cref="Retire"/>d, so a late 401 from a request of the old
/// session can never sign out the next one.
/// </summary>
public sealed class SessionGuard(Action onExpired, ISecretStore secrets, string signInId)
{
    public const string ExpiredMessage = "Your session expired. Sign in again.";
    private int _expired;
    private volatile bool _retired;

    public async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (AuthExpiredException)
        {
            if (_retired || Interlocked.Exchange(ref _expired, 1) == 1) return;
            try
            {
                secrets.DeleteToken(signInId);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The next start reads the old token, gets a 401 and lands here again; login must still show now.
            }
            onExpired();
        }
    }

    /// <summary>The session this guard protects has ended; its late failures are ignored.</summary>
    public void Retire() => _retired = true;
}
