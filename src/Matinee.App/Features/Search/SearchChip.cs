using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Features.Search;

/// <summary>Which results the search page shows: every kind, grouped, or one kind alone.</summary>
public enum SearchFilter { All, Movies, Shows, Episodes, People, Collections }

/// <summary>One chip of the search page's type row. Exactly one chip is selected.</summary>
public sealed partial class SearchChip(SearchFilter filter, string label, Action<SearchFilter> select) : ObservableObject
{
    public SearchFilter Filter { get; } = filter;
    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>A toggle button unchecks itself on a second click: selecting puts the check back.</summary>
    [RelayCommand]
    private void Select()
    {
        select(Filter);
        IsSelected = true;
    }
}
