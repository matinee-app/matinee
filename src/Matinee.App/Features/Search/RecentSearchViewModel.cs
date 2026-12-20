using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Features.Search;

/// <summary>One recent search under an empty search box: running it searches again at once; ✕ forgets it.</summary>
public sealed partial class RecentSearchViewModel(string text, Action<string> run, Action<string> remove)
{
    public string Text { get; } = text;

    [RelayCommand]
    private void Run() => run(Text);

    [RelayCommand]
    private void Remove() => remove(Text);
}
