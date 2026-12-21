using Avalonia.Input;
using Matinee.App.Shortcuts;

namespace Matinee.App.Tests;

/// <summary>A keyboard layout the test picks: US, or Hungarian as Windows has it.</summary>
public sealed class FakeKeyNames : IKeyNames
{
    private static readonly Dictionary<PhysicalKey, (string Plain, string Shift)> HungarianKeys = new()
    {
        [PhysicalKey.BracketLeft] = ("ő", "Ő"),
        [PhysicalKey.BracketRight] = ("ú", "Ú"),
        [PhysicalKey.Y] = ("z", "Z"),
        [PhysicalKey.Z] = ("y", "Y"),
        [PhysicalKey.Digit0] = ("ö", "Ö"),
        [PhysicalKey.Slash] = ("-", "_"),
        [PhysicalKey.Comma] = (",", "?"),
    };

    private readonly UsKeyNames _us = new();

    public bool Hungarian { get; set; }

    public string? Typed(PhysicalKey key, bool shift) =>
        Hungarian && HungarianKeys.TryGetValue(key, out var typed) ? shift ? typed.Shift : typed.Plain : _us.Typed(key, shift);
}
