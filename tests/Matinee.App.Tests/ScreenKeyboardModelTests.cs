using Matinee.App.Focusing;
using Matinee.App.Gamepads;

namespace Matinee.App.Tests;

public sealed class ScreenKeyboardModelTests
{
    private readonly ScreenKeyboardModel _keys = new();

    [Fact]
    public void StartsOnFAndWrapsAtTheEdges()
    {
        Assert.Equal("f", _keys.Current);
        foreach (var (way, key) in new[]
                 {
                     (NavAction.Down, "v"), (NavAction.Down, "4"), (NavAction.Up, "v"), (NavAction.Up, "f"),
                     (NavAction.Left, "d"), (NavAction.Left, "s"), (NavAction.Left, "a"), (NavAction.Left, "-"), (NavAction.Right, "a"),
                 })
        {
            _keys.Move(way);
            Assert.Equal(key, _keys.Current);
        }
    }

    [Fact]
    public void EverySetIsFullAndTheLastLeadsBackToTheLetters()
    {
        var firsts = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal([10, 10, 10, 10], _keys.Rows.Select(r => r.Length));
            firsts.Add(_keys.Rows[1]);
            _keys.NextSet();
        }
        Assert.Equal(["qwertyuiop", "+,-./:;<=>", "éèêëęěíìîï", "īįıķļľĺłņō"], firsts);
        Assert.Equal("qwertyuiop", _keys.Rows[1]);
    }

    /// <summary>Any password that can be typed on a keyboard can be typed here.</summary>
    [Fact]
    public void AllOfAsciiIsThereOnce()
    {
        var letters = string.Concat(_keys.Rows);
        _keys.NextSet();
        var all = letters + string.Concat(_keys.Rows) + letters.ToUpperInvariant();
        for (var c = '!'; c <= '~'; c++) Assert.Contains(c, all);
        Assert.Equal(40, string.Concat(_keys.Rows).Distinct().Count());
    }

    [Fact]
    public void OneCapitalOrCapitalsUntilTurnedOff()
    {
        _keys.Shift();
        Assert.Equal("F", _keys.Current);
        _keys.Move(NavAction.Up);
        _keys.Move(NavAction.Up);
        Assert.Equal("4", _keys.Current);
        _keys.Typed(); // a digit is no letter: the capital is still to come
        _keys.Move(NavAction.Down);
        Assert.Equal("R", _keys.Current);
        _keys.Typed();
        Assert.Equal("r", _keys.Current);

        _keys.Shift();
        _keys.Shift();
        _keys.Typed();
        Assert.Equal("R", _keys.Current);
        _keys.NextSet();
        _keys.NextSet();
        Assert.Equal("ÉÈÊËĘĚÍÌÎÏ", _keys.Rows[1]);
        _keys.NextSet();
        Assert.Equal("ÞŪŲŸŴŶßŊ¿¡", _keys.Rows[3]); // ß has no capital of one letter
        _keys.Shift();
        Assert.Equal("þūųÿŵŷßŋ¿¡", _keys.Rows[3]);
    }
}
