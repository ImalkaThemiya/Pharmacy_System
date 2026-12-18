using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.ViewModels;
using MediCarePharmacy.ViewModels.Dashboard;
using MediCarePharmacy.ViewModels.Reports;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Services.Navigation;

/// <summary>
/// Default in-memory implementation of <see cref="INavigationService"/> enforcing RBAC authorization.
/// </summary>
public sealed class NavigationService : INavigationService
{
    private readonly Dictionary<NavigationKey, Func<BaseViewModel>> _factories = new();
    private readonly IAuthorizationService _authorizationService;

    public NavigationService()
        : this(AuthorizationService.Shared)
    {
    }

    public NavigationService(IAuthorizationService authorizationService)
    {
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
    }

    public BaseViewModel? CurrentViewModel { get; private set; }

    public NavigationKey? CurrentKey { get; private set; }

    public event EventHandler? CurrentViewModelChanged;

    public event EventHandler<NavigationKey>? NavigationDenied;

    public void Register(NavigationKey key, Func<BaseViewModel> viewModelFactory)
    {
        ArgumentNullException.ThrowIfNull(viewModelFactory);
        _factories[key] = viewModelFactory;
    }

    public bool IsRegistered(NavigationKey key) => _factories.ContainsKey(key);

    public bool CanNavigateTo(NavigationKey key) =>
        _factories.ContainsKey(key) && _authorizationService.CanAccessNavigation(key);

    public void NavigateTo(NavigationKey key)
    {
        if (!_factories.TryGetValue(key, out Func<BaseViewModel>? factory))
        {
            throw new InvalidOperationException($"No ViewModel is registered for navigation key '{key}'.");
        }

        if (!_authorizationService.CanAccessNavigation(key))
        {
            NavigationDenied?.Invoke(this, key);
            throw new AuthorizationDeniedException(AuthorizationDeniedException.DefaultMessage);
        }

        DetachViewModelIfApplicable(CurrentViewModel);
        CurrentViewModel = factory();
        CurrentKey = key;
        CurrentViewModelChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearCurrentView()
    {
        if (CurrentViewModel is null && CurrentKey is null)
        {
            return;
        }

        DetachViewModelIfApplicable(CurrentViewModel);
        CurrentViewModel = null;
        CurrentKey = null;
        CurrentViewModelChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void DetachViewModelIfApplicable(BaseViewModel? viewModel)
    {
        if (viewModel is SalesPosViewModel posViewModel)
        {
            posViewModel.Detach();
        }
        else if (viewModel is ReportsViewModel reportsViewModel)
        {
            reportsViewModel.FinancialReportsViewModel.Detach();
        }
        else if (viewModel is DashboardViewModel dashboardViewModel)
        {
            dashboardViewModel.Detach();
        }
    }
}
