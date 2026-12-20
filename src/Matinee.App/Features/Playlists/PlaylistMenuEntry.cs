using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Features.Playlists;

/// <summary>One line of a card's "Add to playlist" submenu: a playlist, or "New playlist…".</summary>
public sealed record PlaylistMenuEntry(string Label, IAsyncRelayCommand Command);
