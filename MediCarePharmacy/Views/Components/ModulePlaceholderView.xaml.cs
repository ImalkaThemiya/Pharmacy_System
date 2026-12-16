using System.Windows;
using System.Windows.Controls;

namespace MediCarePharmacy.Views.Components;

/// <summary>
/// Lightweight placeholder container used for navigation destinations prior to module implementation.
/// </summary>
public partial class ModulePlaceholderView : UserControl
{
    public static readonly DependencyProperty ModuleTitleProperty =
        DependencyProperty.Register(nameof(ModuleTitle), typeof(string), typeof(ModulePlaceholderView), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty OwnerLabelProperty =
        DependencyProperty.Register(nameof(OwnerLabel), typeof(string), typeof(ModulePlaceholderView), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ScopeSummaryProperty =
        DependencyProperty.Register(nameof(ScopeSummary), typeof(string), typeof(ModulePlaceholderView), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PlaceholderNoteProperty =
        DependencyProperty.Register(nameof(PlaceholderNote), typeof(string), typeof(ModulePlaceholderView), new PropertyMetadata(string.Empty));

    public ModulePlaceholderView()
    {
        InitializeComponent();
    }

    public string ModuleTitle
    {
        get => (string)GetValue(ModuleTitleProperty);
        set => SetValue(ModuleTitleProperty, value);
    }

    public string OwnerLabel
    {
        get => (string)GetValue(OwnerLabelProperty);
        set => SetValue(OwnerLabelProperty, value);
    }

    public string ScopeSummary
    {
        get => (string)GetValue(ScopeSummaryProperty);
        set => SetValue(ScopeSummaryProperty, value);
    }

    public string PlaceholderNote
    {
        get => (string)GetValue(PlaceholderNoteProperty);
        set => SetValue(PlaceholderNoteProperty, value);
    }
}
