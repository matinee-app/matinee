namespace Matinee.App.Features.Profiles;

/// <summary>How one picker screen starts.</summary>
/// <param name="Manage">Opens in manage mode (tiles open the editor), as from the rail's "Manage profiles…".</param>
/// <param name="Back">Returns to the shell it was opened over; null at start-up, where there is nothing to go back to.</param>
public sealed record ProfilesRequest(bool Manage, Action? Back);
