namespace Matinee.Core.Account;

/// <summary>The pre-profiles <c>account.json</c>: read only by <see cref="LegacyMigration"/>.</summary>
internal sealed record SavedAccount(Uri ServerUri, string ServerName, string UserId, string UserName);

internal sealed record DeviceIdentity(string DeviceId);
