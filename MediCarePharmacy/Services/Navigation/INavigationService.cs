using MediCarePharmacy.ViewModels;

namespace MediCarePharmacy.Services.Navigation;

/// <summary>
/// Centralized MVVM navigation service and ViewModel factory registry.
/// </summary>
public interface INavigationService
{
    BaseViewModel? CurrentViewModel { get; }

    NavigationKey? CurrentKey { get; }

    event EventHandler? CurrentViewModelChanged;

    event EventHandler<NavigationKey>? NavigationDenied;

    /// <summary>
    /// Registers or replaces the ViewModel factory for a navigation destination.
    /// </summary>
    void Register(NavigationKey key, Func<BaseViewModel> viewModelFactory);

    bool IsRegistered(NavigationKey key);

    bool CanNavigateTo(NavigationKey key);

    void NavigateTo(NavigationKey key);

    void ClearCurrentView();
}
