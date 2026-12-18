using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Repositories.Sales;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;

namespace MediCarePharmacy.ViewModels.Sales;

public sealed record PosCategoryFilterOption(uint? CategoryId, string DisplayName);

/// <summary>
/// Customer selector item for POS checkout.
/// Explicit walk-in option uses <see cref="CustomerId"/> = <c>null</c> rather than a synthetic database record.
/// </summary>
public sealed record PosCustomerOption(uint? CustomerId, string DisplayName, string? Phone)
{
    public bool IsWalkIn => !CustomerId.HasValue;

    public static PosCustomerOption WalkIn { get; } = new(null, "Walk-In Customer (No Account)", null);
}

/// <summary>
/// ViewModel for Member 04 — Point of Sale (<see cref="MediCarePharmacy.Services.Navigation.NavigationKey.SalesPos"/>).
/// Coordinates two-panel POS medicine search &amp; barcode lookup, live non-mutating FEFO batch preview,
/// shopping cart management, active customer selection (plus Walk-In), role-scoped LKR discounts,
/// prescription-required (Rx) policy enforcement, payment preview dialog, <see cref="IUnsavedChangesAware"/>
/// protection, and automatic cart clearing when the authenticated session ends.
/// </summary>
public sealed class SalesPosViewModel : BaseViewModel, IUnsavedChangesAware
{
    private static readonly PosCategoryFilterOption AllCategoriesOption = new(null, "All Categories");

    private readonly IMedicineLookupService _medicineLookupService;
    private readonly IInventoryStockService _inventoryStockService;
    private readonly IMedicineCategoryRepository _categoryRepository;
    private readonly ICustomerLookupService _customerLookupService;
    private readonly ISaleService? _saleService;
    private readonly PosCartService _posCartService;
    private readonly ISalesCalculationService _calculationService;
    private readonly ICashierDiscountPolicy _discountPolicy;
    private readonly IPrescriptionVerificationPolicy _prescriptionPolicy;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISessionService _sessionService;
    private readonly IDialogService _dialogService;
    private readonly IPosDialogService _posDialogService;
    private readonly ISettingsService _settingsService;
    private readonly TimeSpan _searchDebounceDelay;

    private readonly AsyncRelayCommand _searchMedicinesCommand;
    private readonly AsyncRelayCommand _lookupBarcodeCommand;
    private readonly AsyncRelayCommand _refreshCatalogCommand;
    private readonly AsyncRelayCommand _addToCartCommand;
    private readonly AsyncRelayCommand _incrementQuantityCommand;
    private readonly AsyncRelayCommand _decrementQuantityCommand;
    private readonly RelayCommand _removeCartItemCommand;
    private readonly RelayCommand _clearCartCommand;
    private readonly AsyncRelayCommand _searchCustomersCommand;
    private readonly AsyncRelayCommand _refreshCustomersCommand;
    private readonly RelayCommand _selectWalkInCommand;
    private readonly AsyncRelayCommand _proceedToPaymentCommand;
    private readonly RelayCommand _showPosTabCommand;
    private readonly AsyncRelayCommand _showHistoryTabCommand;

    private CancellationTokenSource? _medicineDebounceCts;
    private CancellationTokenSource? _medicineLoadCts;
    private CancellationTokenSource? _customerLoadCts;
    private long _medicineLoadSequence;
    private long _customerLoadSequence;
    private uint? _boundSessionUserId;
    private bool _isInitialized;
    private bool _suppressAutoSearch;
    private bool _isPosTabActive = true;
    private bool _hasLoadedSalesHistory;

    private string _medicineSearchText = string.Empty;
    private string _barcodeSearchText = string.Empty;
    private PosCategoryFilterOption _selectedCategoryFilter = AllCategoriesOption;

    private string _customerSearchText = string.Empty;
    private PosCustomerOption _selectedCustomer = PosCustomerOption.WalkIn;

    private string _invoiceDiscountText = "0.00";
    private string _invoiceDiscountError = string.Empty;

    private SaleTotalsCalculationResult _currentTotals;
    private bool _isPrescriptionCheckoutBlocked;
    private string _prescriptionBlockMessage = string.Empty;

    private bool _isLoadingCatalog;
    private bool _isLoadingCustomers;
    private string _catalogErrorMessage = string.Empty;
    private string _customerErrorMessage = string.Empty;
    private string _cartStatusMessage = string.Empty;
    private string _cartErrorMessage = string.Empty;
    private string _accessDeniedMessage = string.Empty;

    public SalesPosViewModel()
        : this(CreateDefaultDependencies())
    {
    }

    private SalesPosViewModel(
        (IMedicineLookupService MedicineLookup,
         IInventoryStockService InventoryStock,
         IMedicineCategoryRepository CategoryRepo,
         ICustomerLookupService CustomerLookup,
         ISaleService SaleService,
         ISalesCalculationService Calc,
         IAuthorizationService Auth,
         ISessionService Session,
         IDialogService Dialog,
         IPosDialogService PosDialog,
         ISettingsService Settings) deps)
        : this(
            deps.MedicineLookup,
            deps.InventoryStock,
            deps.CategoryRepo,
            deps.CustomerLookup,
            deps.Auth,
            deps.Session,
            deps.Dialog,
            deps.PosDialog,
            deps.Calc,
            settingsService: deps.Settings,
            saleService: deps.SaleService)
    {
    }

    public SalesPosViewModel(
        IMedicineLookupService medicineLookupService,
        IInventoryStockService inventoryStockService,
        IMedicineCategoryRepository categoryRepository,
        ICustomerLookupService customerLookupService,
        IAuthorizationService authorizationService,
        ISessionService sessionService,
        IDialogService dialogService,
        IPosDialogService posDialogService,
        ISalesCalculationService? calculationService = null,
        ICashierDiscountPolicy? discountPolicy = null,
        IPrescriptionVerificationPolicy? prescriptionPolicy = null,
        ISettingsService? settingsService = null,
        TimeSpan? searchDebounceDelay = null,
        ISaleService? saleService = null,
        ISaleVoidReturnPolicy? voidReturnPolicy = null)
    {
        _medicineLookupService = medicineLookupService ?? throw new ArgumentNullException(nameof(medicineLookupService));
        _inventoryStockService = inventoryStockService ?? throw new ArgumentNullException(nameof(inventoryStockService));
        _categoryRepository = categoryRepository ?? throw new ArgumentNullException(nameof(categoryRepository));
        _customerLookupService = customerLookupService ?? throw new ArgumentNullException(nameof(customerLookupService));
        _saleService = saleService;
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _posDialogService = posDialogService ?? throw new ArgumentNullException(nameof(posDialogService));
        _calculationService = calculationService ?? new SalesCalculationService();
        _posCartService = new PosCartService(_inventoryStockService, _calculationService);
        _discountPolicy = discountPolicy ?? new DefaultRestrictedCashierDiscountPolicy();
        _prescriptionPolicy = prescriptionPolicy ?? new DefaultDenyPrescriptionVerificationPolicy();
        _settingsService = settingsService ?? SettingsService.Shared;
        _searchDebounceDelay = searchDebounceDelay ?? TimeSpan.FromMilliseconds(300);

        PageTitle = "Sales / Point of Sale (POS)";
        PageSubtitle = "Medicine search, FEFO batch allocation preview, customer selection, and LKR billing.";

        CatalogMedicines = new ObservableCollection<PosCatalogMedicineItem>();
        CategoryFilters = new ObservableCollection<PosCategoryFilterOption> { AllCategoriesOption };
        AvailableCustomers = new ObservableCollection<PosCustomerOption> { PosCustomerOption.WalkIn };
        CartItems = new ObservableCollection<CartItemViewModel>();

        _currentTotals = _calculationService.CalculateInvoiceTotals(Array.Empty<SaleLineCalculationResult>(), 0m);
        _boundSessionUserId = _sessionService.UserId;
        _sessionService.SessionChanged += OnSessionChanged;

        _searchMedicinesCommand = new AsyncRelayCommand(ExecuteImmediateMedicineSearchAsync, () => CanProcessSales && !IsLoadingCatalog);
        _lookupBarcodeCommand = new AsyncRelayCommand(LookupBarcodeAndAddAsync, () => CanProcessSales && !IsBusy && !string.IsNullOrWhiteSpace(BarcodeSearchText));
        _refreshCatalogCommand = new AsyncRelayCommand(RefreshAllLookupsAsync, () => CanProcessSales && !IsLoadingCatalog);
        _addToCartCommand = new AsyncRelayCommand(
            param => AddCatalogMedicineToCartAsync(param as PosCatalogMedicineItem),
            param => CanProcessSales && !IsBusy && param is PosCatalogMedicineItem { LiveSellableQuantity: > 0 });
        _incrementQuantityCommand = new AsyncRelayCommand(
            param => ChangeCartQuantityAsync(param as CartItemViewModel, +1),
            param => CanProcessSales && !IsBusy && param is CartItemViewModel item && item.CanIncrement);
        _decrementQuantityCommand = new AsyncRelayCommand(
            param => ChangeCartQuantityAsync(param as CartItemViewModel, -1),
            param => CanProcessSales && !IsBusy && param is CartItemViewModel item && item.CanDecrement);
        _removeCartItemCommand = new RelayCommand(
            param => RemoveCartItem(param as CartItemViewModel),
            param => CanProcessSales && !IsBusy && param is CartItemViewModel);
        _clearCartCommand = new RelayCommand(
            _ => ClearCartWithConfirmation(),
            _ => CanProcessSales && !IsBusy && HasCartItems);
        _searchCustomersCommand = new AsyncRelayCommand(LoadCustomersAsync, () => CanProcessSales && !IsLoadingCustomers);
        _refreshCustomersCommand = new AsyncRelayCommand(RefreshCustomersAsync, () => CanProcessSales && !IsLoadingCustomers);
        _selectWalkInCommand = new RelayCommand(_ => SelectedCustomer = PosCustomerOption.WalkIn, _ => CanProcessSales);
        _proceedToPaymentCommand = new AsyncRelayCommand(OpenPaymentAndCheckoutAsync, () => CanProceedToPayment);
        _showPosTabCommand = new RelayCommand(_ => SwitchToPosTab(), _ => CanProcessSales);
        _showHistoryTabCommand = new AsyncRelayCommand(SwitchToHistoryTabAsync, () => CanProcessSales && HasSalesHistory);

        if (_saleService is not null)
        {
            SalesHistory = new SalesHistoryViewModel(
                saleService: _saleService,
                authorizationService: _authorizationService,
                sessionService: _sessionService,
                dialogService: _dialogService,
                posDialogService: _posDialogService,
                settingsService: _settingsService,
                voidReturnPolicy: voidReturnPolicy);
            SalesHistory.SaleVoided += OnSaleVoided;
        }

        if (!CanProcessSales)
        {
            _accessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
        }
    }

    public SalesHistoryViewModel? SalesHistory { get; }
    public bool HasSalesHistory => SalesHistory is not null;

    public bool IsPosTabActive
    {
        get => _isPosTabActive;
        private set
        {
            if (SetProperty(ref _isPosTabActive, value))
            {
                OnPropertyChanged(nameof(IsHistoryTabActive));
                OnPropertyChanged(nameof(ActiveSectionHeading));
                OnPropertyChanged(nameof(ActiveSectionSubtitle));
            }
        }
    }

    public bool IsHistoryTabActive => !IsPosTabActive && HasSalesHistory;

    public string ActiveSectionHeading => IsHistoryTabActive
        ? "Sales History & Audit"
        : "Point of Sale (POS) Checkout";

    public string ActiveSectionSubtitle => IsHistoryTabActive
        ? "Search invoices, view historical transaction details, reprint receipts, and manage authorized full-sale voids."
        : "Medicine search, FEFO batch allocation preview, customer selection, and LKR billing.";

    public ObservableCollection<PosCatalogMedicineItem> CatalogMedicines { get; }
    public ObservableCollection<PosCategoryFilterOption> CategoryFilters { get; }
    public ObservableCollection<PosCustomerOption> AvailableCustomers { get; }
    public ObservableCollection<CartItemViewModel> CartItems { get; }

    public bool CanProcessSales =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ProcessSales);

    public bool IsAccessDenied => !CanProcessSales;

    public string AccessDeniedMessage
    {
        get => _accessDeniedMessage;
        private set => SetProperty(ref _accessDeniedMessage, value);
    }

    public SystemRole CurrentOperatorRole =>
        SystemRoleNames.TryParse(_sessionService.RoleName, out SystemRole parsed) ? parsed : default;

    /// <summary>
    /// True only when the current operator role is permitted to enter discretionary discounts
    /// under <see cref="ICashierDiscountPolicy"/> (Admin/Pharmacist, or Cashier once an approved cap is configured).
    /// </summary>
    public bool CanApplyDiscounts
    {
        get
        {
            if (!CanProcessSales)
            {
                return false;
            }

            if (CurrentOperatorRole is SystemRole.Administrator or SystemRole.Pharmacist)
            {
                return true;
            }

            return CurrentOperatorRole == SystemRole.Cashier && _discountPolicy.IsCashierDiscountCapConfigured;
        }
    }

    public bool ShowCashierDiscountPolicyNote =>
        CanProcessSales && !CanApplyDiscounts;

    public string CashierDiscountPolicyNote =>
        DefaultRestrictedCashierDiscountPolicy.CashierDiscountBlockedMessage;

    public string MedicineSearchText
    {
        get => _medicineSearchText;
        set
        {
            if (SetProperty(ref _medicineSearchText, value) && _isInitialized && !_suppressAutoSearch && CanProcessSales)
            {
                ScheduleDebouncedMedicineSearch();
            }
        }
    }

    public string BarcodeSearchText
    {
        get => _barcodeSearchText;
        set
        {
            if (SetProperty(ref _barcodeSearchText, value))
            {
                _lookupBarcodeCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public PosCategoryFilterOption SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedCategoryFilter, value) && _isInitialized && !_suppressAutoSearch && CanProcessSales)
            {
                CancelMedicineDebounce();
                _ = LoadCatalogMedicinesAsync();
            }
        }
    }

    public string CustomerSearchText
    {
        get => _customerSearchText;
        set => SetProperty(ref _customerSearchText, value);
    }

    public PosCustomerOption SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            if (value is not null && SetProperty(ref _selectedCustomer, value))
            {
                OnPropertyChanged(nameof(SelectedCustomerSummary));
                OnPropertyChanged(nameof(IsWalkInSelected));
            }
        }
    }

    public bool IsWalkInSelected => SelectedCustomer.IsWalkIn;

    public string SelectedCustomerSummary => SelectedCustomer.IsWalkIn
        ? "Walk-In Customer (sales.customer_id = NULL)"
        : SelectedCustomer.DisplayName;

    public string InvoiceDiscountText
    {
        get => _invoiceDiscountText;
        set
        {
            if (SetProperty(ref _invoiceDiscountText, value))
            {
                RecalculateCartTotals();
            }
        }
    }

    public string InvoiceDiscountError
    {
        get => _invoiceDiscountError;
        private set
        {
            if (SetProperty(ref _invoiceDiscountError, value))
            {
                OnPropertyChanged(nameof(HasInvoiceDiscountError));
                RaiseCommandStates();
            }
        }
    }

    public bool HasInvoiceDiscountError => !string.IsNullOrWhiteSpace(InvoiceDiscountError);

    public SaleTotalsCalculationResult CurrentTotals => _currentTotals;

    public int TotalCartLines => _currentTotals.MedicineLineCount;
    public int TotalCartUnits => _currentTotals.TotalUnits;
    public decimal SubtotalAmountLkr => _currentTotals.SubtotalAmountLkr;
    public decimal TotalDiscountsAmountLkr => _currentTotals.TotalDiscountsLkr;
    public decimal FinalAmountPayableLkr => _currentTotals.GrandTotalAmountLkr;

    public string SubtotalDisplay => SalesCalculationService.FormatCurrency(_currentTotals.SubtotalAmountLkr);
    public string TotalDiscountsDisplay => SalesCalculationService.FormatCurrency(_currentTotals.TotalDiscountsLkr);
    public string FinalAmountPayableDisplay => SalesCalculationService.FormatCurrency(_currentTotals.GrandTotalAmountLkr);

    public bool HasCartItems => CartItems.Count > 0;
    public bool IsCartEmpty => CartItems.Count == 0;

    public bool HasPrescriptionItems => CartItems.Any(i => i.RequiresPrescription);

    public bool IsPrescriptionCheckoutBlocked
    {
        get => _isPrescriptionCheckoutBlocked;
        private set
        {
            if (SetProperty(ref _isPrescriptionCheckoutBlocked, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public string PrescriptionBlockMessage
    {
        get => _prescriptionBlockMessage;
        private set => SetProperty(ref _prescriptionBlockMessage, value);
    }

    public bool IsLoadingCatalog
    {
        get => _isLoadingCatalog;
        private set
        {
            if (SetProperty(ref _isLoadingCatalog, value))
            {
                OnPropertyChanged(nameof(IsCatalogEmpty));
                RaiseCommandStates();
            }
        }
    }

    public bool IsLoadingCustomers
    {
        get => _isLoadingCustomers;
        private set
        {
            if (SetProperty(ref _isLoadingCustomers, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public bool HasCatalogMedicines => CatalogMedicines.Count > 0;
    public bool IsCatalogEmpty => CanProcessSales && !IsLoadingCatalog && !HasCatalogMedicines && !HasCatalogError;

    public string CatalogErrorMessage
    {
        get => _catalogErrorMessage;
        private set
        {
            if (SetProperty(ref _catalogErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasCatalogError));
                OnPropertyChanged(nameof(IsCatalogEmpty));
            }
        }
    }

    public bool HasCatalogError => !string.IsNullOrWhiteSpace(CatalogErrorMessage);

    public string CustomerErrorMessage
    {
        get => _customerErrorMessage;
        private set
        {
            if (SetProperty(ref _customerErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasCustomerError));
            }
        }
    }

    public bool HasCustomerError => !string.IsNullOrWhiteSpace(CustomerErrorMessage);

    public string CartStatusMessage
    {
        get => _cartStatusMessage;
        private set
        {
            if (SetProperty(ref _cartStatusMessage, value))
            {
                OnPropertyChanged(nameof(HasCartStatusMessage));
            }
        }
    }

    public bool HasCartStatusMessage => !string.IsNullOrWhiteSpace(CartStatusMessage);

    public string CartErrorMessage
    {
        get => _cartErrorMessage;
        private set
        {
            if (SetProperty(ref _cartErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasCartErrorMessage));
            }
        }
    }

    public bool HasCartErrorMessage => !string.IsNullOrWhiteSpace(CartErrorMessage);

    public bool CanProceedToPayment =>
        CanProcessSales
        && !IsBusy
        && HasCartItems
        && !IsPrescriptionCheckoutBlocked
        && !HasInvoiceDiscountError
        && !CartItems.Any(i => i.HasDiscountError);

    public bool HasUnsavedChanges => CartItems.Count > 0;

    public string UnsavedChangesDescription =>
        $"Active POS cart contains {CartItems.Count} medicine line(s) ({TotalCartUnits} unit(s), {FinalAmountPayableDisplay}).";

    public void DiscardUnsavedChanges()
    {
        ClearCartInternal();
    }

    public void Detach()
    {
        _sessionService.SessionChanged -= OnSessionChanged;
        if (SalesHistory is not null)
        {
            SalesHistory.SaleVoided -= OnSaleVoided;
            SalesHistory.Detach();
        }
        CancelMedicineDebounce();
        _medicineLoadCts?.Cancel();
        _medicineLoadCts?.Dispose();
        _customerLoadCts?.Cancel();
        _customerLoadCts?.Dispose();
    }

    public ICommand SearchMedicinesCommand => _searchMedicinesCommand;
    public ICommand LookupBarcodeCommand => _lookupBarcodeCommand;
    public ICommand RefreshCatalogCommand => _refreshCatalogCommand;
    public ICommand AddToCartCommand => _addToCartCommand;
    public ICommand IncrementQuantityCommand => _incrementQuantityCommand;
    public ICommand DecrementQuantityCommand => _decrementQuantityCommand;
    public ICommand RemoveCartItemCommand => _removeCartItemCommand;
    public ICommand ClearCartCommand => _clearCartCommand;
    public ICommand SearchCustomersCommand => _searchCustomersCommand;
    public ICommand RefreshCustomersCommand => _refreshCustomersCommand;
    public ICommand SelectWalkInCommand => _selectWalkInCommand;
    public ICommand ProceedToPaymentCommand => _proceedToPaymentCommand;
    public ICommand ShowPosTabCommand => _showPosTabCommand;
    public ICommand ShowHistoryTabCommand => _showHistoryTabCommand;

    public void SwitchToPosTab()
    {
        if (!CanProcessSales)
        {
            return;
        }

        IsPosTabActive = true;
    }

    public async Task SwitchToHistoryTabAsync()
    {
        if (!CanProcessSales || SalesHistory is null)
        {
            return;
        }

        IsPosTabActive = false;
        if (!_hasLoadedSalesHistory)
        {
            _hasLoadedSalesHistory = true;
            await SalesHistory.InitializeAsync();
        }
        else
        {
            await SalesHistory.RefreshAllAsync();
        }
    }

    public async Task InitializeAsync()
    {
        if (!CanProcessSales)
        {
            AccessDeniedMessage = AuthorizationDeniedException.DefaultMessage;
            OnPropertyChanged(nameof(CanProcessSales));
            OnPropertyChanged(nameof(IsAccessDenied));
            RaiseCommandStates();
            return;
        }

        _isInitialized = true;
        await LoadCategoriesAsync();
        await Task.WhenAll(LoadCatalogMedicinesAsync(), LoadCustomersAsync());
    }

    public async Task RefreshAllLookupsAsync()
    {
        if (!CanProcessSales)
        {
            return;
        }

        await LoadCategoriesAsync();
        await Task.WhenAll(LoadCatalogMedicinesAsync(), LoadCustomersAsync());
    }

    public async Task LoadCategoriesAsync()
    {
        if (!CanProcessSales)
        {
            return;
        }

        try
        {
            IReadOnlyList<MedicineCategory> categories = await _categoryRepository.GetAllAsync(includeInactive: false);
            uint? prevCategoryId = SelectedCategoryFilter?.CategoryId;

            _suppressAutoSearch = true;
            try
            {
                CategoryFilters.Clear();
                CategoryFilters.Add(AllCategoriesOption);
                foreach (MedicineCategory cat in categories.Where(c => c.IsActive).OrderBy(c => c.CategoryName, StringComparer.OrdinalIgnoreCase))
                {
                    CategoryFilters.Add(new PosCategoryFilterOption(cat.CategoryId, cat.CategoryName));
                }

                SelectedCategoryFilter = prevCategoryId.HasValue
                    ? CategoryFilters.FirstOrDefault(c => c.CategoryId == prevCategoryId.Value) ?? AllCategoriesOption
                    : AllCategoriesOption;
            }
            finally
            {
                _suppressAutoSearch = false;
            }
        }
        catch
        {
            // Keep default AllCategoriesOption if category fetch fails; catalog error banner surfaces DB connectivity issues.
        }
    }

    public async Task LoadCatalogMedicinesAsync()
    {
        if (!CanProcessSales)
        {
            CatalogMedicines.Clear();
            return;
        }

        CancellationTokenSource cts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _medicineLoadCts, cts);
        if (prev is not null)
        {
            prev.Cancel();
            prev.Dispose();
        }

        long seq = Interlocked.Increment(ref _medicineLoadSequence);

        try
        {
            IsLoadingCatalog = true;
            CatalogErrorMessage = string.Empty;

            string? query = string.IsNullOrWhiteSpace(MedicineSearchText) ? null : MedicineSearchText.Trim();
            IReadOnlyList<MedicineLookupItem> matches = await _medicineLookupService.SearchActiveMedicinesAsync(
                searchTerm: query,
                categoryId: SelectedCategoryFilter?.CategoryId,
                cancellationToken: cts.Token);

            if (cts.IsCancellationRequested || seq != Volatile.Read(ref _medicineLoadSequence))
            {
                return;
            }

            List<PosCatalogMedicineItem> sellableRows = new();
            foreach (MedicineLookupItem med in matches)
            {
                // Strictly exclude inactive medicines and zero sellable (unexpired) stock.
                if (!med.IsActive || med.SellableQuantity <= 0)
                {
                    continue;
                }

                (int liveSellable, string priceSummary, decimal? earliestPrice) =
                    await _posCartService.GetSellablePricingPreviewAsync(med.MedicineId, cts.Token);

                if (cts.IsCancellationRequested || seq != Volatile.Read(ref _medicineLoadSequence))
                {
                    return;
                }

                if (liveSellable > 0)
                {
                    sellableRows.Add(new PosCatalogMedicineItem(med, liveSellable, priceSummary, earliestPrice));
                }
            }

            CatalogMedicines.Clear();
            foreach (PosCatalogMedicineItem row in sellableRows)
            {
                CatalogMedicines.Add(row);
            }

            OnPropertyChanged(nameof(HasCatalogMedicines));
            OnPropertyChanged(nameof(IsCatalogEmpty));
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer search query.
        }
        catch (Exception ex)
        {
            if (seq == Volatile.Read(ref _medicineLoadSequence))
            {
                CatalogErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (seq == Volatile.Read(ref _medicineLoadSequence))
            {
                IsLoadingCatalog = false;
            }
        }
    }

    public async Task<bool> LookupBarcodeAndAddAsync()
    {
        if (!CanProcessSales)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return false;
        }

        string barcode = BarcodeSearchText?.Trim() ?? string.Empty;
        if (barcode.Length == 0)
        {
            return false;
        }

        try
        {
            IsBusy = true;
            CartErrorMessage = string.Empty;
            CartStatusMessage = string.Empty;

            MedicineLookupItem? med = await _medicineLookupService.GetByBarcodeAsync(barcode);
            if (med is null)
            {
                CartErrorMessage = $"No active medicine found for barcode '{barcode}'.";
                return false;
            }

            if (!med.IsActive)
            {
                CartErrorMessage = $"Medicine '{med.BrandName}' is inactive and cannot be sold.";
                return false;
            }

            bool added = await AddMedicineToCartCoreAsync(med, quantityToAdd: 1);
            if (added)
            {
                BarcodeSearchText = string.Empty;
            }

            return added;
        }
        catch (Exception ex)
        {
            CartErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    public async Task<bool> AddCatalogMedicineToCartAsync(PosCatalogMedicineItem? item)
    {
        if (item is null)
        {
            return false;
        }

        if (!CanProcessSales)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            return false;
        }

        try
        {
            IsBusy = true;
            CartErrorMessage = string.Empty;
            CartStatusMessage = string.Empty;

            return await AddMedicineToCartCoreAsync(item.Medicine, quantityToAdd: 1);
        }
        catch (Exception ex)
        {
            CartErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    public async Task<bool> ChangeCartQuantityAsync(CartItemViewModel? item, int delta)
    {
        if (item is null || delta == 0 || !CanProcessSales)
        {
            return false;
        }

        int targetQuantity = item.Quantity + delta;
        if (targetQuantity <= 0)
        {
            RemoveCartItem(item);
            return true;
        }

        try
        {
            IsBusy = true;
            CartErrorMessage = string.Empty;
            CartStatusMessage = string.Empty;

            decimal requestedDiscount = ParseAuthorizedItemDiscount(item);
            (SaleLineCalculationResult lineResult, int liveSellable) =
                await _posCartService.PreviewCartLineAsync(item.MedicineId, targetQuantity, requestedDiscount);

            item.DiscountError = string.Empty;
            item.UpdateCalculation(lineResult, liveSellable, syncDiscountText: false);
            RecalculateCartTotals();
            await EvaluatePrescriptionPolicyAsync();
            NotifyCartChanged();
            return true;
        }
        catch (Exception ex)
        {
            CartErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    public void RemoveCartItem(CartItemViewModel? item)
    {
        if (item is null || !CanProcessSales)
        {
            return;
        }

        CartItems.Remove(item);
        CartErrorMessage = string.Empty;
        CartStatusMessage = $"Removed {item.DisplayTitle} from cart.";
        RecalculateCartTotals();
        _ = EvaluatePrescriptionPolicyAsync();
        NotifyCartChanged();
    }

    public void ClearCartWithConfirmation()
    {
        if (!HasCartItems)
        {
            return;
        }

        bool confirmed = _dialogService.Confirm(
            title: "Clear Shopping Cart?",
            message: $"Remove all {CartItems.Count} item(s) ({TotalCartUnits} unit(s)) from the current POS cart?",
            confirmText: "Clear Cart",
            cancelText: "Keep Cart",
            isDestructive: true);

        if (confirmed)
        {
            ClearCartInternal();
            CartStatusMessage = "Shopping cart cleared.";
        }
    }

    public async Task LoadCustomersAsync()
    {
        if (!CanProcessSales)
        {
            return;
        }

        CancellationTokenSource cts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _customerLoadCts, cts);
        if (prev is not null)
        {
            prev.Cancel();
            prev.Dispose();
        }

        long seq = Interlocked.Increment(ref _customerLoadSequence);

        try
        {
            IsLoadingCustomers = true;
            CustomerErrorMessage = string.Empty;

            uint? previousCustomerId = SelectedCustomer?.CustomerId;
            string? term = string.IsNullOrWhiteSpace(CustomerSearchText) ? null : CustomerSearchText.Trim();

            IReadOnlyList<CustomerLookupItem> activeCustomers = await _customerLookupService
                .SearchActiveCustomersAsync(term, cts.Token);

            if (cts.IsCancellationRequested || seq != Volatile.Read(ref _customerLoadSequence))
            {
                return;
            }

            AvailableCustomers.Clear();
            AvailableCustomers.Add(PosCustomerOption.WalkIn);

            foreach (CustomerLookupItem c in activeCustomers)
            {
                AvailableCustomers.Add(new PosCustomerOption(c.CustomerId, c.DisplayName, c.Phone));
            }

            SelectedCustomer = previousCustomerId.HasValue
                ? AvailableCustomers.FirstOrDefault(c => c.CustomerId == previousCustomerId.Value) ?? PosCustomerOption.WalkIn
                : PosCustomerOption.WalkIn;
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer customer lookup.
        }
        catch (Exception ex)
        {
            if (seq == Volatile.Read(ref _customerLoadSequence))
            {
                CustomerErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (seq == Volatile.Read(ref _customerLoadSequence))
            {
                IsLoadingCustomers = false;
            }
        }
    }

    public async Task RefreshCustomersAsync()
    {
        CustomerSearchText = string.Empty;
        await LoadCustomersAsync();
    }

    public event EventHandler<SaleReceiptResult>? SaleCompleted;

    public PaymentPreviewViewModel? OpenPaymentPreview()
    {
        if (!CanProceedToPayment)
        {
            return null;
        }

        SaleCartItemRequest[] snapshotItems = CartItems.Select(i => i.ToCartRequest()).ToArray();
        PaymentPreviewViewModel previewVm = new(
            totals: CurrentTotals,
            customerDisplayName: SelectedCustomer.IsWalkIn ? "Walk-In Customer" : SelectedCustomer.DisplayName,
            calculationService: _calculationService,
            saleService: _saleService,
            customerId: SelectedCustomer.CustomerId,
            invoiceDiscountLkr: CurrentTotals.InvoiceDiscountAmountLkr,
            cartItems: snapshotItems);

        _posDialogService.ShowPaymentPreviewDialog(previewVm);
        return previewVm;
    }

    public async Task<SaleReceiptResult?> OpenPaymentAndCheckoutAsync()
    {
        PaymentPreviewViewModel? dialogVm = OpenPaymentPreview();
        if (dialogVm is null)
        {
            return null;
        }

        if (dialogVm.CommittedReceipt is not null)
        {
            SaleReceiptResult committed = dialogVm.CommittedReceipt;

            // Generate customer invoice strictly from persisted sale data (never mutable cart state)
            if (_saleService is not null)
            {
                try
                {
                    SaleInvoiceDto? persistedInvoice = await _saleService.GetSaleInvoiceAsync(committed.SaleId);
                    if (persistedInvoice is not null)
                    {
                        _posDialogService.ShowInvoiceReceiptDialog(
                            persistedInvoice,
                            _settingsService.CurrentSettings.DateFormat);
                    }
                }
                catch (Exception ex)
                {
                    // Invoice display failure never duplicates or rolls back the committed sale.
                    CartErrorMessage = $"Sale {committed.InvoiceNumber} committed, but invoice preview failed to open: {ex.Message}";
                }
            }

            ClearCartInternal();
            CartStatusMessage = $"Sale {committed.InvoiceNumber} completed ({SalesCalculationService.FormatCurrency(committed.TotalAmountLkr)}). Ready for next transaction.";
            await LoadCatalogMedicinesAsync();
            if (SalesHistory is not null && _hasLoadedSalesHistory)
            {
                await SalesHistory.RefreshAllAsync();
            }
            SaleCompleted?.Invoke(this, committed);
            return committed;
        }

        if (dialogVm.RequiresCartRefresh)
        {
            await RefreshCartAllocationsAfterDriftAsync();
        }

        return null;
    }

    private async Task RefreshCartAllocationsAfterDriftAsync()
    {
        try
        {
            IsBusy = true;
            await LoadCatalogMedicinesAsync();

            List<CartItemViewModel> toRemove = new();
            foreach (CartItemViewModel item in CartItems.ToList())
            {
                try
                {
                    decimal disc = ParseAuthorizedItemDiscount(item);
                    (SaleLineCalculationResult refreshedLine, int liveSellable) =
                        await _posCartService.PreviewCartLineAsync(item.MedicineId, item.Quantity, disc);
                    item.UpdateCalculation(refreshedLine, liveSellable, syncDiscountText: false);
                }
                catch
                {
                    int liveStock = await _inventoryStockService.GetSellableStockAsync(item.MedicineId);
                    if (liveStock <= 0)
                    {
                        toRemove.Add(item);
                    }
                    else
                    {
                        (SaleLineCalculationResult clamped, int stock) =
                            await _posCartService.PreviewCartLineAsync(item.MedicineId, Math.Min(item.Quantity, liveStock), 0m);
                        item.UpdateCalculation(clamped, stock, syncDiscountText: true);
                    }
                }
            }

            foreach (CartItemViewModel gone in toRemove)
            {
                CartItems.Remove(gone);
            }

            RecalculateCartTotals();
            await EvaluatePrescriptionPolicyAsync();
            NotifyCartChanged();
            CartErrorMessage = "Stock quantities or batch selling prices changed concurrently. Cart totals have been refreshed — please review before proceeding to payment.";
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private async Task<bool> AddMedicineToCartCoreAsync(MedicineLookupItem medicine, int quantityToAdd)
    {
        if (!medicine.IsActive)
        {
            CartErrorMessage = $"Medicine '{medicine.BrandName}' is inactive and cannot be added to the cart.";
            return false;
        }

        CartItemViewModel? existing = CartItems.FirstOrDefault(i => i.MedicineId == medicine.MedicineId);
        int targetQuantity = existing is null ? quantityToAdd : checked(existing.Quantity + quantityToAdd);
        decimal existingDiscount = existing is null ? 0m : ParseAuthorizedItemDiscount(existing);

        (SaleLineCalculationResult lineResult, int liveSellable) =
            await _posCartService.PreviewCartLineAsync(medicine.MedicineId, targetQuantity, existingDiscount);

        if (existing is not null)
        {
            existing.DiscountError = string.Empty;
            existing.UpdateCalculation(lineResult, liveSellable, syncDiscountText: false);
            CartStatusMessage = $"Updated {existing.DisplayTitle} quantity to {existing.Quantity}.";
        }
        else
        {
            CartItemViewModel newItem = new(
                medicine: medicine,
                initialCalculation: lineResult,
                maxSellableQuantity: liveSellable,
                canEditDiscount: CanApplyDiscounts,
                dateFormat: _settingsService.CurrentSettings.DateFormat,
                onDiscountInputChanged: HandleItemDiscountChanged);

            CartItems.Add(newItem);
            CartStatusMessage = $"Added {newItem.DisplayTitle} to cart.";
        }

        RecalculateCartTotals();
        await EvaluatePrescriptionPolicyAsync();
        NotifyCartChanged();
        return true;
    }

    private void HandleItemDiscountChanged(CartItemViewModel item)
    {
        if (!CanApplyDiscounts)
        {
            item.DiscountError = CashierDiscountPolicyNote;
            RaiseCommandStates();
            return;
        }

        if (!SalesCalculationService.TryParseDecimalInput(item.ItemDiscountText, out decimal parsedDiscount, out bool isOverflow))
        {
            item.DiscountError = isOverflow
                ? $"Discount exceeds {SalesCalculationService.FormatCurrency(Sale.MaxDecimalAmountLkr)}."
                : "Enter a valid numeric LKR discount.";
            RaiseCommandStates();
            return;
        }

        decimal roundedDiscount = decimal.Round(parsedDiscount, 2, SalesCalculationService.RoundingPolicy);
        DiscountAuthorizationResult decision = _discountPolicy.EvaluateDiscount(CurrentOperatorRole, roundedDiscount, item.GrossAmountLkr);
        if (!decision.IsAllowed)
        {
            item.DiscountError = decision.ErrorMessage ?? "Discount is not allowed.";
            RaiseCommandStates();
            return;
        }

        try
        {
            IReadOnlyList<FefoBatchAllocation> currentSlices = item.CalculationResult.BatchSlices
                .Select(s => new FefoBatchAllocation(
                    s.BatchId, s.MedicineId, s.BatchNumber, s.ExpiryDate,
                    s.Quantity, s.Quantity, s.UnitPurchasePriceLkr, s.UnitSellingPriceLkr))
                .ToArray();

            SaleLineCalculationResult recalculated = _calculationService.CalculateLineFromFefoSlices(currentSlices, roundedDiscount);
            item.DiscountError = string.Empty;
            item.UpdateCalculation(recalculated, item.MaxSellableQuantity, syncDiscountText: false);
            RecalculateCartTotals();
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException or InvalidOperationException)
        {
            item.DiscountError = ex.Message;
            RaiseCommandStates();
        }
    }

    private decimal ParseAuthorizedItemDiscount(CartItemViewModel item)
    {
        if (!CanApplyDiscounts)
        {
            return 0m;
        }

        if (SalesCalculationService.TryParseDecimalInput(item.ItemDiscountText, out decimal parsed, out _)
            && parsed >= 0m)
        {
            return decimal.Round(parsed, 2, SalesCalculationService.RoundingPolicy);
        }

        return 0m;
    }

    private void RecalculateCartTotals()
    {
        SaleLineCalculationResult[] lines = CartItems.Select(i => i.CalculationResult).ToArray();
        decimal subtotalOnly = lines.Sum(l => l.NetLineTotalLkr);

        decimal invoiceDiscount = 0m;
        if (!CanApplyDiscounts)
        {
            if (SalesCalculationService.TryParseDecimalInput(InvoiceDiscountText, out decimal attempted, out _) && attempted > 0m)
            {
                InvoiceDiscountError = CashierDiscountPolicyNote;
            }
            else
            {
                InvoiceDiscountError = string.Empty;
            }
        }
        else if (!SalesCalculationService.TryParseDecimalInput(InvoiceDiscountText, out decimal parsedDiscount, out bool isOverflow))
        {
            InvoiceDiscountError = isOverflow
                ? $"Discount exceeds {SalesCalculationService.FormatCurrency(Sale.MaxDecimalAmountLkr)}."
                : "Enter a valid numeric LKR invoice discount.";
        }
        else
        {
            SalesValidationResult discValidation = SalesValidationHelper.ValidateInvoiceDiscount(
                subtotalOnly,
                parsedDiscount,
                CurrentOperatorRole,
                _discountPolicy);

            if (!discValidation.IsValid)
            {
                InvoiceDiscountError = discValidation.GetError(SalesValidationHelper.SaleFields.InvoiceDiscount)
                    ?? discValidation.ErrorSummary;
            }
            else
            {
                InvoiceDiscountError = string.Empty;
                invoiceDiscount = decimal.Round(parsedDiscount, 2, SalesCalculationService.RoundingPolicy);
            }
        }

        try
        {
            _currentTotals = _posCartService.CalculateCartTotals(lines, invoiceDiscount);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException or InvalidOperationException)
        {
            InvoiceDiscountError = ex.Message;
            _currentTotals = _posCartService.CalculateCartTotals(lines, 0m);
        }

        OnPropertyChanged(nameof(CurrentTotals));
        OnPropertyChanged(nameof(TotalCartLines));
        OnPropertyChanged(nameof(TotalCartUnits));
        OnPropertyChanged(nameof(SubtotalAmountLkr));
        OnPropertyChanged(nameof(TotalDiscountsAmountLkr));
        OnPropertyChanged(nameof(FinalAmountPayableLkr));
        OnPropertyChanged(nameof(SubtotalDisplay));
        OnPropertyChanged(nameof(TotalDiscountsDisplay));
        OnPropertyChanged(nameof(FinalAmountPayableDisplay));
        RaiseCommandStates();
    }

    private async Task EvaluatePrescriptionPolicyAsync()
    {
        uint[] rxMedicineIds = CartItems
            .Where(i => i.RequiresPrescription)
            .Select(i => i.MedicineId)
            .Distinct()
            .ToArray();

        if (rxMedicineIds.Length == 0)
        {
            IsPrescriptionCheckoutBlocked = false;
            PrescriptionBlockMessage = string.Empty;
            OnPropertyChanged(nameof(HasPrescriptionItems));
            return;
        }

        PrescriptionVerificationContext ctx = new(
            OperatorRole: CurrentOperatorRole,
            OperatorUserId: _sessionService.UserId ?? 0,
            PrescriptionMedicineIds: rxMedicineIds,
            VerificationReference: null);

        PrescriptionVerificationResult result = await _prescriptionPolicy.VerifyAsync(ctx);
        IsPrescriptionCheckoutBlocked = !result.IsApproved;
        PrescriptionBlockMessage = result.IsApproved
            ? string.Empty
            : (result.DenialMessage ?? DefaultDenyPrescriptionVerificationPolicy.DefaultDenialMessage);
        OnPropertyChanged(nameof(HasPrescriptionItems));
    }

    private void ClearCartInternal()
    {
        CartItems.Clear();
        SelectedCustomer = PosCustomerOption.WalkIn;
        _invoiceDiscountText = "0.00";
        OnPropertyChanged(nameof(InvoiceDiscountText));
        InvoiceDiscountError = string.Empty;
        CartErrorMessage = string.Empty;
        IsPrescriptionCheckoutBlocked = false;
        PrescriptionBlockMessage = string.Empty;
        RecalculateCartTotals();
        NotifyCartChanged();
    }

    private void OnSaleVoided(object? sender, uint saleId)
    {
        _ = LoadCatalogMedicinesAsync();
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(HandleSessionChangedOnUiThread);
            return;
        }

        HandleSessionChangedOnUiThread();
    }

    private void HandleSessionChangedOnUiThread()
    {
        uint? currentUserId = _sessionService.HasValidSession() ? _sessionService.UserId : null;
        if (!currentUserId.HasValue || currentUserId != _boundSessionUserId)
        {
            _boundSessionUserId = currentUserId;
            ClearCartInternal();
            CatalogMedicines.Clear();
            AvailableCustomers.Clear();
            AvailableCustomers.Add(PosCustomerOption.WalkIn);
            SalesHistory?.ClearStateOnSessionChange();
            _hasLoadedSalesHistory = false;
            IsPosTabActive = true;
            OnPropertyChanged(nameof(CanProcessSales));
            OnPropertyChanged(nameof(IsAccessDenied));
            OnPropertyChanged(nameof(CanApplyDiscounts));
            OnPropertyChanged(nameof(ShowCashierDiscountPolicyNote));
            RaiseCommandStates();
        }
    }

    private async Task ExecuteImmediateMedicineSearchAsync()
    {
        CancelMedicineDebounce();
        await LoadCatalogMedicinesAsync();
    }

    private void ScheduleDebouncedMedicineSearch()
    {
        CancelMedicineDebounce();

        if (_searchDebounceDelay <= TimeSpan.Zero)
        {
            _ = LoadCatalogMedicinesAsync();
            return;
        }

        CancellationTokenSource cts = new();
        _medicineDebounceCts = cts;
        _ = RunDebouncedMedicineSearchAsync(cts);
    }

    private async Task RunDebouncedMedicineSearchAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_searchDebounceDelay, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                await LoadCatalogMedicinesAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke.
        }
    }

    private void CancelMedicineDebounce()
    {
        if (_medicineDebounceCts is not null)
        {
            _medicineDebounceCts.Cancel();
            _medicineDebounceCts.Dispose();
            _medicineDebounceCts = null;
        }
    }

    private void NotifyCartChanged()
    {
        OnPropertyChanged(nameof(HasCartItems));
        OnPropertyChanged(nameof(IsCartEmpty));
        OnPropertyChanged(nameof(HasPrescriptionItems));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(UnsavedChangesDescription));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        OnPropertyChanged(nameof(CanProceedToPayment));
        _searchMedicinesCommand.RaiseCanExecuteChanged();
        _lookupBarcodeCommand.RaiseCanExecuteChanged();
        _refreshCatalogCommand.RaiseCanExecuteChanged();
        _addToCartCommand.RaiseCanExecuteChanged();
        _incrementQuantityCommand.RaiseCanExecuteChanged();
        _decrementQuantityCommand.RaiseCanExecuteChanged();
        _removeCartItemCommand.RaiseCanExecuteChanged();
        _clearCartCommand.RaiseCanExecuteChanged();
        _searchCustomersCommand.RaiseCanExecuteChanged();
        _refreshCustomersCommand.RaiseCanExecuteChanged();
        _selectWalkInCommand.RaiseCanExecuteChanged();
        _proceedToPaymentCommand.RaiseCanExecuteChanged();
        _showPosTabCommand.RaiseCanExecuteChanged();
        _showHistoryTabCommand.RaiseCanExecuteChanged();
    }

    private static (
        IMedicineLookupService MedicineLookup,
        IInventoryStockService InventoryStock,
        IMedicineCategoryRepository CategoryRepo,
        ICustomerLookupService CustomerLookup,
        ISaleService SaleService,
        ISalesCalculationService Calc,
        IAuthorizationService Auth,
        ISessionService Session,
        IDialogService Dialog,
        IPosDialogService PosDialog,
        ISettingsService Settings) CreateDefaultDependencies()
    {
        DatabaseConnection db = new();
        IAuthorizationService auth = AuthorizationService.Shared;
        ISessionService session = SessionService.Shared;
        MedicineCategoryRepository catRepo = new(db);
        IMedicineLookupService medLookup = new MedicineService(new MedicineRepository(db), catRepo);
        IInventoryStockService stockSvc = new InventoryStockService(db, new MedicineBatchRepository(db), new StockMovementRepository(db));
        CustomerRepository custRepo = new(db);
        ICustomerLookupService custLookup = new CustomerLookupService(custRepo, auth);
        ISalesCalculationService calc = new SalesCalculationService();
        ISaleService saleService = new SaleService(
            db,
            new SaleRepository(db),
            custRepo,
            medLookup,
            stockSvc,
            auth,
            session,
            PendingOperationTracker.Shared,
            SettingsService.Shared,
            calc);

        return (
            medLookup,
            stockSvc,
            catRepo,
            custLookup,
            saleService,
            calc,
            auth,
            session,
            new DialogService(),
            new PosDialogService(),
            SettingsService.Shared);
    }
}
