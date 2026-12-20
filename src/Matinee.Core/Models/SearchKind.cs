namespace Matinee.Core;

/// <summary>What one title search asks the server for. People have their own search
/// (<see cref="IMediaServer.SearchPeopleAsync"/>).</summary>
public enum SearchKind { Movie, Series, Episode, Collection }
