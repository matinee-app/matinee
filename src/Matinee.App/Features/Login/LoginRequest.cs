using Matinee.Core.Account;

namespace Matinee.App.Features.Login;

/// <summary>What one login screen starts with.</summary>
/// <param name="Message">A line shown above the form (why login came up), or null.</param>
/// <param name="Prefill">The account whose server address the form starts with; null leaves the form empty.</param>
/// <param name="Cancel">Runs when the user backs out; null means there is no Cancel button.</param>
/// <param name="SwitchProfile">Opens the profile picker (another profile exists and this one has nowhere to go back
/// to); null means there is no Switch profile button.</param>
public sealed record LoginRequest(string? Message, ServerAccount? Prefill, Action? Cancel = null, Action? SwitchProfile = null);
