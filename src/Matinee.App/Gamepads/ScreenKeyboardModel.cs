using Matinee.App.Focusing;

namespace Matinee.App.Gamepads;

/// <summary>What the on-screen keyboard shows and which key it is on. Four sets of four rows of ten: letters, symbols, and the
/// accented letters of Europe in two.</summary>
public sealed class ScreenKeyboardModel
{
    private const int RowLength = 10;

    private static readonly string[][] Sets =
    [
        ["1234567890", "qwertyuiop", "asdfghjkl-", "zxcvbnm._@"],
        ["!\"#$%&'()*", "+,-./:;<=>", "?@[\\]^_`{|", "}~€£§°«»…–"],
        ["áàâäãåąæçć", "éèêëęěíìîï", "ñńňóòôöõőø", "úùûüűůýžźż"],
        ["ăāčďđðēėğģ", "īįıķļľĺłņō", "œřŕșšśşťțţ", "þūųÿŵŷßŋ¿¡"],
    ];

    private static readonly string[] Names = ["Letters", "Symbols", "Accents", "More accents"];

    private int _set;

    public int Row { get; private set; } = 2; // on F, in the middle
    public int Column { get; private set; } = 3;
    public CapitalLetters Capitals { get; private set; }

    /// <summary>The rows as they are typed now.</summary>
    public IReadOnlyList<string> Rows => Capitals == CapitalLetters.Off ? Sets[_set] : [.. Sets[_set].Select(r => r.ToUpperInvariant())];

    public string Current => Rows[Row][Column].ToString();

    /// <summary>What <see cref="NextSet"/> leads to.</summary>
    public string NextSetName => Names[(_set + 1) % Sets.Length];

    public void Move(NavAction way)
    {
        switch (way)
        {
            case NavAction.Up:
                Row = (Row + Sets[_set].Length - 1) % Sets[_set].Length;
                break;
            case NavAction.Down:
                Row = (Row + 1) % Sets[_set].Length;
                break;
            case NavAction.Left:
                Column = (Column + RowLength - 1) % RowLength;
                break;
            case NavAction.Right:
                Column = (Column + 1) % RowLength;
                break;
        }
    }

    /// <summary>With the mouse.</summary>
    public void MoveTo(int row, int column) => (Row, Column) = (row, column);

    /// <summary>A capital for the next letter; again, for all of them; again, none.</summary>
    public void Shift() => Capitals = (CapitalLetters)(((int)Capitals + 1) % 3);

    public void NextSet() => _set = (_set + 1) % Sets.Length;

    /// <summary>The current key was typed.</summary>
    public void Typed()
    {
        if (Capitals == CapitalLetters.Next && char.IsLetter(Current[0])) Capitals = CapitalLetters.Off;
    }
}

public enum CapitalLetters { Off, Next, All }
