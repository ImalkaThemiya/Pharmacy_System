using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Auth;
using MediCarePharmacy.Services.Purchasing.Contracts;

namespace MediCarePharmacy.ViewModels.Purchasing;

/// <summary>
/// Root ViewModel for Member 03 — Purchase Management (NavigationKey.Purchases).
/// Coordinates navigation between the Purchase Management overview (with reserved Prompt 05 history)
/// and the multi-item Purchase Creation Form (<see cref="PurchaseEntryViewModel"/>), enforcing
/// <see cref="Permission.ManagePurchases"/> and propagating <see cref="IUnsavedChangesAware"/>
/// to shell logout protection.
/// </summary>
public sealed class PurchasesViewModel : BaseViewModel, IUnsavedChangesAware
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService _dialogService;
    private readonly AsyncRelayCommand _openNewPurchaseCommand;
    private readonly RelayCommand _backToOverviewCommand;

    private bool _isCreatingPurchase;
    private string _accessDeniedMessage = string.Empty;

    public PurchasesViewModel()
        : this(CreateDefaultDependencies())
    {
    }

    private PurchasesViewModel(
        (ISupplierLookupService SupplierLookup,
         IMedicineLookupService MedicineLookup,
         IAuthorizationService Authorization,
         IDialogService Dialog,
         ISettingsService Settings,
         IPurchaseService PurchaseService,
         IPurchaseDialogService PurchaseDialogService) deps)
        : this(
            deps.SupplierLookup,
            deps.MedicineLookup,
            deps.Authorization,
            deps.Dialog,
            deps.Settings,
            purchaseService: deps.PurchaseService,
            purchaseDialogService: deps.PurchaseDialogService)
    {
    }

    public PurchasesViewModel(
        ISupplierLookupService supplierLookupService,
        IMedicineLookupService medicineLookupService,
        IAuthorizationService authorizationService,
        IDialogService dialogService,
        ISettingsService? settingsService = null,
        PurchaseCalculationService? calculationService = null,
        PurchaseValidationService? validationService = null,
        Func<DateOnly>? todayProvider = null,
        TimeSpan? searchDebounceDelay = null,
        IPurchaseService? purchaseService = null,
        IPurchaseDialogService? purchaseDialogService = null,
        IPendingOperationTracker? pendingOperationTracker = null)
    {
        ArgumentNullException.ThrowIfNull(supplierLookupService);
        ArgumentNullException.ThrowIfNull(medicineLookupService);

        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

        PageTitle = "Purchase Management";
        PageSubtitle = "Manage supplier purchases and incoming medicine stock.";

        PurchaseEntry = new PurchaseEntryViewModel(
            supplierLookupService: supplierLookupService,
            medicineLookupService: medicineLookupService,
            authorizationService: _authorizationService,
            dialogService: _dialogService,
            settingsService: settingsService,
            calculationService: calculationService,
            validationService: validationService,
            todayProvider: todayProvider,
            searchDebounceDelay: searchDebounceDelay,
            purchaseService: purchaseService,
            purchaseDialogService: purchaseDialogService,
            pendingOperationTracker: pendingOperationTracker);

        PurchaseEntry.CloseRequested += OnPurchaseEntryCloseRequested;

        _openNewPurchaseCommand = new AsyncRelayCommand(
            OpenNewPurchaseAsync,
            () => CanManagePurchases && !IsCreatingPurchase);
        _backToOverviewCommand = new RelayCommand(
            _ => ReturnToOverview(),
            _ => IsCreatingPurchase && !PurchaseEntry.IsSubmitting);

        if (!CanManagePurchases)
        {
            _accessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
        }
    }

    public PurchaseEntryViewModel PurchaseEntry { get; }

    public bool CanManagePurchases =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManagePurchases);

    public bool CanReceiveStock =>
        CanManagePurchases
        && _authorizationService.HasPermission(Permission.ReceiveStock);

    public bool IsAccessDenied => !CanManagePurchases;

    public string AccessDeniedMessage
    {
        get => _accessDeniedMessage;
        private set => SetProperty(ref _accessDeniedMessage, value);
    }

    public bool IsCreatingPurchase
    {
        get => _isCreatingPurchase;
        private set
        {
            if (SetProperty(ref _isCreatingPurchase, value))
            {
                OnPropertyChanged(nameof(IsOverviewVisible));
                _openNewPurchaseCommand.RaiseCanExecuteChanged();
                _backToOverviewCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsOverviewVisible => CanManagePurchases && !IsCreatingPurchase;

    public string PurchaseHistoryStatusTitle => "Purchase History Unavailable (Scheduled for Prompt 05)";

    public string PurchaseHistoryStatusDescription =>
        "Purchase history listing, search, filtering, and Purchase Details inspection will be added in Prompt 05. Use New Purchase above to record supplier invoices and receive medicine batches into inventory.";

    public bool HasUnsavedChanges => IsCreatingPurchase && PurchaseEntry.HasUnsavedChanges;

    public string? UnsavedChangesDescription =>
        HasUnsavedChanges ? PurchaseEntry.UnsavedChangesDescription : null;

    public ICommand OpenNewPurchaseCommand => _openNewPurchaseCommand;

    public ICommand BackToOverviewCommand => _backToOverviewCommand;

    public async Task OpenNewPurchaseAsync()
    {
        if (!CanManagePurchases)
        {
            AccessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return;
        }

        IsCreatingPurchase = true;
        await PurchaseEntry.InitializeAsync();
    }

    public bool ReturnToOverview()
    {
        if (!IsCreatingPurchase)
        {
            return true;
        }

        if (PurchaseEntry.IsSubmitting)
        {
            return false;
        }

        if (!PurchaseEntry.ConfirmDiscardIfDirty())
        {
            return false;
        }

        PurchaseEntry.DiscardUnsavedChanges();
        IsCreatingPurchase = false;
        return true;
    }

    public void DiscardUnsavedChanges()
    {
        PurchaseEntry.DiscardUnsavedChanges();
        IsCreatingPurchase = false;
    }

    private void OnPurchaseEntryCloseRequested(object? sender, EventArgs e)
    {
        IsCreatingPurchase = false;
    }

    private static (
        ISupplierLookupService SupplierLookup,
        IMedicineLookupService MedicineLookup,
        IAuthorizationService Authorization,
        IDialogService Dialog,
        ISettingsService Settings,
        IPurchaseService PurchaseService,
        IPurchaseDialogService PurchaseDialogService) CreateDefaultDependencies()
    {
        DatabaseConnection db = new();
        IAuthorizationService auth = AuthorizationService.Shared;
        ISessionService session = SessionService.Shared;
        ISupplierLookupService supplierLookup = new SupplierLookupService(new SupplierRepository(db), auth);
        PurchasingSessionAuthorizationAdapter inventoryAuth = new(auth, session);
        IMedicineLookupService medicineLookup = new MedicineService(
            new MedicineRepository(db),
            new MedicineCategoryRepository(db),
            inventoryAuth);
        InventoryStockService inventoryStockService = new(
            db,
            new MedicineBatchRepository(db),
            new StockMovementRepository(db),
            inventoryAuth);
        PurchaseRepository purchaseRepository = new(db);
        IPurchaseService purchaseService = new PurchaseService(
            db,
            purchaseRepository,
            inventoryStockService,
            auth,
            session,
            PendingOperationTracker.Shared);

        return (supplierLookup, medicineLookup, auth, new DialogService(), SettingsService.Shared, purchaseService, new PurchaseDialogService());
    }
}
