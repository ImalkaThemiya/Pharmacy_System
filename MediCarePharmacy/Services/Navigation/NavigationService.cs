using MediCarePharmacy.ViewModels;

namespace MediCarePharmacy.Services.Navigation;

/// <summary>
/// Default in-memory implementation of <see cref="INavigationService"/>.
/// </summary>
public sealed class NavigationService : INavigationService
{
    private readonly Dictionary<NavigationKey, Func<BaseViewModel>> _factories = new();

    public BaseViewModel? CurrentViewModel { get; private set; }

    public NavigationKey? CurrentKey { get; private set; }

    public event EventHandler? CurrentViewModelChanged;

    public void Register(NavigationKey key, Func<BaseViewModel> viewModelFactory)
    {
        ArgumentNullException.ThrowIfNull(viewModelFactory);
        _factories[key] = viewModelFactory;
    }

    public bool IsRegistered(NavigationKey key) => _factories.ContainsKey(key);

    public void NavigateTo(NavigationKey key)
    {
        if (!_factories.TryGetValue(key, out Func<BaseViewModel>? factory))
        {
            throw new InvalidOperationException($"No ViewModel is registered for navigation key '{key}'.");
        }

        CurrentViewModel = factory();
        CurrentKey = key;
        CurrentViewModelChanged?.Invoke(this, EventArgs.Empty);
    }
}
