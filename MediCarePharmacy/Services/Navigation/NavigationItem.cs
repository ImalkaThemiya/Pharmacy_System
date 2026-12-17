using System.Windows.Media;
using MediCarePharmacy.Helpers;

namespace MediCarePharmacy.Services.Navigation;

/// <summary>
/// Represents a single entry in the left sidebar navigation menu.
/// </summary>
public sealed class NavigationItem : ObservableObject
{
    private bool _isSelected;

    public NavigationItem(NavigationKey key, string title, string iconPathData)
    {
        Key = key;
        Title = title;

        Geometry geometry = Geometry.Parse(iconPathData);
        geometry.Freeze();
        IconGeometry = geometry;
    }

    public NavigationKey Key { get; }

    public string Title { get; }

    /// <summary>
    /// Frozen vector geometry rendered inside the sidebar navigation item.
    /// </summary>
    public Geometry IconGeometry { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
