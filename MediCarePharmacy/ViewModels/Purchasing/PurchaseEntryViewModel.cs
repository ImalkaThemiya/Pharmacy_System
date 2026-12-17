using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Admin;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory.Contracts;
using MediCarePharmacy.Services.Purchasing;
using MediCarePharmacy.Services.Purchasing.Contracts;

namespace MediCarePharmacy.ViewModels.Purchasing;

/// <summary>
/// ViewModel for the multi-item Purchase Creation Form (Prompt 03).
/// Integrates with <see cref="ISupplierLookupService"/> and Member 02's <see cref="IMedicineLookupService"/>,
/// manages draft purchase items, computes exact LKR totals, validates inputs, tracks unsaved changes,
/// and builds validated <see cref="PurchaseCreateRequest"/> snapshots for Prompt 04 persistence.
/// Does not perform database writes.
/// </summary>
public sealed class PurchaseEntryViewModel : BaseViewModel, IUnsavedChangesAware
{
    public const string DefaultPurchaseNumberDisplay = "Assigned when saved.";
    public const string ReceivingUnavailableMessage =
        "Purchase recording and stock intake will be enabled in Prompt 04. This form validates and prepares draft entries without saving to MySQL.";
    public const string DefaultLookupLoadingMessage = "Loading supplier and medicine lookup data...";
    public const string SubmittingLoadingMessage = "Recording purchase and receiving medicine batches...";

    private readonly ISupplierLookupService _supplierLookupService;
    private readonly IMedicineLookupService _medicineLookupService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService _settingsService;
    private readonly PurchaseCalculationService _calculationService;
    private readonly PurchaseValidationService _validationService;
    private readonly Func<DateOnly> _todayProvider;
    private readonly TimeSpan _searchDebounceDelay;
    private readonly IPurchaseService? _purchaseService;
    private readonly IPurchaseDialogService _purchaseDialogService;
    private readonly IPendingOperationTracker _pendingOperationTracker;
    private readonly PurchaseNumberGenerator _purchaseNumberGenerator;

    private readonly AsyncRelayCommand _loadSuppliersCommand;
    private readonly AsyncRelayCommand _searchMedicinesCommand;
    private readonly RelayCommand _addPurchaseItemCommand;
    private readonly RelayCommand _editPurchaseItemCommand;
    private readonly RelayCommand _updatePurchaseItemCommand;
    private readonly RelayCommand _removePurchaseItemCommand;
    private readonly RelayCommand _clearItemCommand;
    private readonly RelayCommand _cancelPurchaseCommand;
    private readonly AsyncRelayCommand _refreshLookupCommand;
    private readonly AsyncRelayCommand _recordAndReceivePurchaseCommand;
    private readonly AsyncRelayCommand _verifyPendingPurchaseCommand;

    private CancellationTokenSource? _supplierLoadCts;
    private CancellationTokenSource? _medicineDebounceCts;
    private CancellationTokenSource? _medicineSearchCts;
    private long _supplierLoadSequence;
    private long _medicineSearchSequence;

    private bool _isInitialized;
    private bool _suppressUnsavedTracking;
    private bool _suppressMedicineAutoSearch;
    private Guid? _editingLineKey;
    private string? _pendingSubmissionPurchaseNumber;
    private PurchaseCreateRequest? _pendingUncertainRequest;

    private string _supplierSearchText = string.Empty;
    private SupplierLookupItem? _selectedSupplier;
    private DateTime? _purchaseDate;
    private string _supplierInvoiceNumber = string.Empty;
    private string _purchaseNumberDisplay = DefaultPurchaseNumberDisplay;

    private string _medicineSearchText = string.Empty;
    private MedicineLookupItem? _selectedMedicine;
    private string _batchNumber = string.Empty;
    private DateTime? _manufactureDate;
    private DateTime? _expiryDate;
    private string _quantity = string.Empty;
    private string _unitPurchasePrice = string.Empty;
    private string _unitSellingPrice = string.Empty;

    private PurchaseLineViewModel? _selectedPurchaseItem;
    private string _notes = string.Empty;

    private decimal _subtotal;
    private string _discountAmount = "0.00";
    private decimal _discountAmountValue;
    private decimal _grandTotal;
    private int _totalItemCount;
    private int _totalQuantity;

    private bool _isLoadingSuppliers;
    private bool _isSearchingMedicines;
    private bool _isSubmitting;
    private bool _hasUnsavedChanges;
    private bool _hasUncertainCommitOutcome;
    private string _loadingMessage = DefaultLookupLoadingMessage;
    private string _supplierLookupError = string.Empty;
    private string _medicineLookupError = string.Empty;
    private string _errorMessage = string.Empty;
    private string _infoMessage = string.Empty;
    private string _pricingWarningMessage = string.Empty;
    private PurchaseReceiptResult? _lastReceipt;

    private Dictionary<string, string> _validationErrors = new(StringComparer.Ordinal);

    public PurchaseEntryViewModel(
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
        IPendingOperationTracker? pendingOperationTracker = null,
        PurchaseNumberGenerator? purchaseNumberGenerator = null)
    {
        _supplierLookupService = supplierLookupService ?? throw new ArgumentNullException(nameof(supplierLookupService));
        _medicineLookupService = medicineLookupService ?? throw new ArgumentNullException(nameof(medicineLookupService));
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _settingsService = settingsService ?? SettingsService.Shared;
        _calculationService = calculationService ?? new PurchaseCalculationService();
        _validationService = validationService ?? new PurchaseValidationService(_calculationService);
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Today));
        _searchDebounceDelay = searchDebounceDelay ?? TimeSpan.FromMilliseconds(250);
        _purchaseService = purchaseService;
        _purchaseDialogService = purchaseDialogService ?? new PurchaseDialogService();
        _pendingOperationTracker = pendingOperationTracker ?? PendingOperationTracker.Shared;
        _purchaseNumberGenerator = purchaseNumberGenerator ?? new PurchaseNumberGenerator();

        PageTitle = "New Purchase";
        PageSubtitle = "Record supplier invoice details and medicine batches to receive stock into inventory.";

        AvailableSuppliers = new ObservableCollection<SupplierLookupItem>();
        MedicineSearchResults = new ObservableCollection<MedicineLookupItem>();
        PurchaseItems = new ObservableCollection<PurchaseLineViewModel>();

        _purchaseDate = _todayProvider().ToDateTime(TimeOnly.MinValue);

        _loadSuppliersCommand = new AsyncRelayCommand(
            LoadSuppliersAsync,
            () => CanManagePurchases && !IsLoadingSuppliers && !IsSubmitting);
        _searchMedicinesCommand = new AsyncRelayCommand(
            ExecuteImmediateMedicineSearchAsync,
            () => CanManagePurchases && !IsSearchingMedicines && !IsSubmitting);
        _addPurchaseItemCommand = new RelayCommand(
            _ => AddPurchaseItem(),
            _ => CanManagePurchases && IsFormEditable && !IsEditingLine);
        _editPurchaseItemCommand = new RelayCommand(
            param => BeginEditPurchaseItem(ResolveTargetLine(param)),
            param => CanManagePurchases && IsFormEditable && ResolveTargetLine(param) is not null);
        _updatePurchaseItemCommand = new RelayCommand(
            _ => UpdatePurchaseItem(),
            _ => CanManagePurchases && IsFormEditable && IsEditingLine);
        _removePurchaseItemCommand = new RelayCommand(
            param => RemovePurchaseItem(ResolveTargetLine(param)),
            param => CanManagePurchases && IsFormEditable && ResolveTargetLine(param) is not null);
        _clearItemCommand = new RelayCommand(
            _ => ClearItemEntry(),
            _ => CanManagePurchases && IsFormEditable);
        _cancelPurchaseCommand = new RelayCommand(
            _ => CancelPurchase(),
            _ => !IsBusy && !IsSubmitting);
        _refreshLookupCommand = new AsyncRelayCommand(
            RefreshLookupsAsync,
            () => CanManagePurchases && !IsBusy && !IsSubmitting);
        _recordAndReceivePurchaseCommand = new AsyncRelayCommand(
            RecordAndReceivePurchaseAsync,
            CanExecuteRecordAndReceive);
        _verifyPendingPurchaseCommand = new AsyncRelayCommand(
            VerifyPendingPurchaseAsync,
            () => HasUncertainCommitOutcome && IsReceivingAvailable && CanManagePurchases && !IsBusy && !IsSubmitting);
    }

    public event EventHandler? CloseRequested;

    public event EventHandler<PurchaseReceiptResult>? PurchaseRecorded;

    public ObservableCollection<SupplierLookupItem> AvailableSuppliers { get; }

    public ObservableCollection<MedicineLookupItem> MedicineSearchResults { get; }

    public ObservableCollection<PurchaseLineViewModel> PurchaseItems { get; }

    public bool CanManagePurchases =>
        _authorizationService.IsAuthenticated()
        && _authorizationService.HasPermission(Permission.ManagePurchases);

    public bool CanReceiveStock =>
        CanManagePurchases
        && _authorizationService.HasPermission(Permission.ReceiveStock);

    public bool IsReceivingAvailable => _purchaseService is not null;

    public bool ShowReceivingUnavailableNotice => !IsReceivingAvailable;

    public string ReceivingUnavailableNotice => ReceivingUnavailableMessage;

    public bool IsSubmitting
    {
        get => _isSubmitting;
        private set
        {
            if (SetProperty(ref _isSubmitting, value))
            {
                OnPropertyChanged(nameof(IsFormEditable));
                UpdateAggregateBusy();
            }
        }
    }

    public bool IsFormEditable => !IsBusy && !IsSubmitting && !HasUncertainCommitOutcome;

    public string LoadingMessage
    {
        get => _loadingMessage;
        private set => SetProperty(ref _loadingMessage, value);
    }

    public bool HasUncertainCommitOutcome
    {
        get => _hasUncertainCommitOutcome;
        private set
        {
            if (SetProperty(ref _hasUncertainCommitOutcome, value))
            {
                OnPropertyChanged(nameof(IsFormEditable));
                OnPropertyChanged(nameof(UncertainCommitPurchaseNumber));
                RaiseCommandStates();
            }
        }
    }

    public string? UncertainCommitPurchaseNumber =>
        HasUncertainCommitOutcome ? _pendingSubmissionPurchaseNumber : null;

    public string? PendingSubmissionPurchaseNumber => _pendingSubmissionPurchaseNumber;

    public PurchaseReceiptResult? LastReceipt
    {
        get => _lastReceipt;
        private set => SetProperty(ref _lastReceipt, value);
    }

    public string InfoMessage
    {
        get => _infoMessage;
        private set
        {
            if (SetProperty(ref _infoMessage, value))
            {
                OnPropertyChanged(nameof(HasInfoMessage));
            }
        }
    }

    public bool HasInfoMessage => !string.IsNullOrWhiteSpace(InfoMessage);

    public string SupplierSearchText
    {
        get => _supplierSearchText;
        set => SetProperty(ref _supplierSearchText, value);
    }

    public SupplierLookupItem? SelectedSupplier
    {
        get => _selectedSupplier;
        set
        {
            if (SetProperty(ref _selectedSupplier, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.Supplier);
                MarkUnsavedIfTracking();
                RaiseCommandStates();
            }
        }
    }

    public DateTime? PurchaseDate
    {
        get => _purchaseDate;
        set
        {
            if (SetProperty(ref _purchaseDate, value))
            {
                ValidateHeaderField(PurchaseValidationService.Fields.PurchaseDate);
                MarkUnsavedIfTracking();
            }
        }
    }

    public string SupplierInvoiceNumber
    {
        get => _supplierInvoiceNumber;
        set
        {
            if (SetProperty(ref _supplierInvoiceNumber, value))
            {
                ValidateHeaderField(PurchaseValidationService.Fields.SupplierInvoiceNumber);
                MarkUnsavedIfTracking();
            }
        }
    }

    public string PurchaseNumberDisplay
    {
        get => _purchaseNumberDisplay;
        private set => SetProperty(ref _purchaseNumberDisplay, value);
    }

    public string MedicineSearchText
    {
        get => _medicineSearchText;
        set
        {
            if (SetProperty(ref _medicineSearchText, value))
            {
                if (_isInitialized && !_suppressMedicineAutoSearch && CanManagePurchases)
                {
                    ScheduleDebouncedMedicineSearch();
                }
            }
        }
    }

    public MedicineLookupItem? SelectedMedicine
    {
        get => _selectedMedicine;
        set
        {
            if (SetProperty(ref _selectedMedicine, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.Medicine);
                OnPropertyChanged(nameof(SelectedMedicineSummary));
                OnPropertyChanged(nameof(HasSelectedMedicine));
                RaiseCommandStates();
            }
        }
    }

    public bool HasSelectedMedicine => SelectedMedicine is not null;

    public string SelectedMedicineSummary => SelectedMedicine is null
        ? "No medicine selected."
        : $"{SelectedMedicine.MedicineCode} · {SelectedMedicine.BrandName} ({SelectedMedicine.GenericName} {SelectedMedicine.DosageStrength}) · {SelectedMedicine.UnitOfMeasure} · Sellable Stock: {SelectedMedicine.SellableQuantity}";

    public string BatchNumber
    {
        get => _batchNumber;
        set
        {
            if (SetProperty(ref _batchNumber, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.BatchNumber);
            }
        }
    }

    public DateTime? ManufactureDate
    {
        get => _manufactureDate;
        set
        {
            if (SetProperty(ref _manufactureDate, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.ManufactureDate);
                ClearFieldError(PurchaseValidationService.Fields.ExpiryDate);
            }
        }
    }

    public DateTime? ExpiryDate
    {
        get => _expiryDate;
        set
        {
            if (SetProperty(ref _expiryDate, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.ExpiryDate);
                ClearFieldError(PurchaseValidationService.Fields.ManufactureDate);
            }
        }
    }

    public string Quantity
    {
        get => _quantity;
        set
        {
            if (SetProperty(ref _quantity, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.Quantity);
                OnPropertyChanged(nameof(LinePreviewTotalDisplay));
            }
        }
    }

    public string UnitPurchasePrice
    {
        get => _unitPurchasePrice;
        set
        {
            if (SetProperty(ref _unitPurchasePrice, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.UnitPurchasePrice);
                UpdatePricingWarningPreview();
                OnPropertyChanged(nameof(LinePreviewTotalDisplay));
            }
        }
    }

    public string UnitSellingPrice
    {
        get => _unitSellingPrice;
        set
        {
            if (SetProperty(ref _unitSellingPrice, value))
            {
                ClearFieldError(PurchaseValidationService.Fields.UnitSellingPrice);
                UpdatePricingWarningPreview();
            }
        }
    }

    public string LinePreviewTotalDisplay
    {
        get
        {
            if (PurchaseCalculationService.TryParsePositiveInt(Quantity, out int qty, out _, out _)
                && qty > 0
                && PurchaseCalculationService.TryParseDecimalInput(UnitPurchasePrice, out decimal price, out _)
                && price >= 0m)
            {
                try
                {
                    decimal preview = _calculationService.CalculateLineTotal(qty, price);
                    return PurchaseCalculationService.FormatCurrency(preview);
                }
                catch (OverflowException)
                {
                    return "Exceeds limit";
                }
            }

            return PurchaseCalculationService.FormatCurrency(0m);
        }
    }

    public bool IsEditingLine => _editingLineKey.HasValue;

    public string EditingLineBannerText => IsEditingLine
        ? $"Editing existing batch line ({BatchNumber.Trim()}). Update the fields and click Update Item, or click Clear to cancel editing."
        : string.Empty;

    public PurchaseLineViewModel? SelectedPurchaseItem
    {
        get => _selectedPurchaseItem;
        set
        {
            if (SetProperty(ref _selectedPurchaseItem, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public bool HasPurchaseItems => PurchaseItems.Count > 0;

    public bool IsItemsEmptyVisible => PurchaseItems.Count == 0;

    public string Notes
    {
        get => _notes;
        set
        {
            if (SetProperty(ref _notes, value))
            {
                OnPropertyChanged(nameof(NotesCharacterCountDisplay));
                ValidateHeaderField(PurchaseValidationService.Fields.Notes);
                MarkUnsavedIfTracking();
            }
        }
    }

    public string NotesCharacterCountDisplay =>
        $"{(Notes?.Trim().Length ?? 0)} / {Purchase.MaxNotesLength}";

    public decimal Subtotal
    {
        get => _subtotal;
        private set
        {
            if (SetProperty(ref _subtotal, value))
            {
                OnPropertyChanged(nameof(SubtotalDisplay));
            }
        }
    }

    public string DiscountAmount
    {
        get => _discountAmount;
        set
        {
            if (SetProperty(ref _discountAmount, value))
            {
                MarkUnsavedIfTracking();
                RecalculateTotals();
            }
        }
    }

    public decimal DiscountAmountValue
    {
        get => _discountAmountValue;
        private set
        {
            if (SetProperty(ref _discountAmountValue, value))
            {
                OnPropertyChanged(nameof(DiscountDisplay));
            }
        }
    }

    public decimal GrandTotal
    {
        get => _grandTotal;
        private set
        {
            if (SetProperty(ref _grandTotal, value))
            {
                OnPropertyChanged(nameof(GrandTotalDisplay));
            }
        }
    }

    public int TotalItemCount
    {
        get => _totalItemCount;
        private set => SetProperty(ref _totalItemCount, value);
    }

    public int TotalQuantity
    {
        get => _totalQuantity;
        private set => SetProperty(ref _totalQuantity, value);
    }

    public string SubtotalDisplay => PurchaseCalculationService.FormatCurrency(Subtotal);

    public string DiscountDisplay => PurchaseCalculationService.FormatCurrency(DiscountAmountValue);

    public string GrandTotalDisplay => PurchaseCalculationService.FormatCurrency(GrandTotal);

    public bool IsLoadingSuppliers
    {
        get => _isLoadingSuppliers;
        private set
        {
            if (SetProperty(ref _isLoadingSuppliers, value))
            {
                UpdateAggregateBusy();
                OnPropertyChanged(nameof(HasNoActiveSuppliers));
            }
        }
    }

    public bool IsSearchingMedicines
    {
        get => _isSearchingMedicines;
        private set
        {
            if (SetProperty(ref _isSearchingMedicines, value))
            {
                UpdateAggregateBusy();
                OnPropertyChanged(nameof(HasNoMedicineResults));
            }
        }
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }

    public string? UnsavedChangesDescription =>
        HasUnsavedChanges ? "an unsaved supplier purchase draft" : null;

    public string SupplierLookupError
    {
        get => _supplierLookupError;
        private set
        {
            if (SetProperty(ref _supplierLookupError, value))
            {
                OnPropertyChanged(nameof(HasSupplierLookupError));
                OnPropertyChanged(nameof(HasNoActiveSuppliers));
            }
        }
    }

    public bool HasSupplierLookupError => !string.IsNullOrWhiteSpace(SupplierLookupError);

    public bool HasNoActiveSuppliers =>
        !IsLoadingSuppliers && !HasSupplierLookupError && AvailableSuppliers.Count == 0 && CanManagePurchases;

    public string SuppliersEmptyMessage => string.IsNullOrWhiteSpace(SupplierSearchText)
        ? "No active suppliers are available. Create or reactivate an active supplier in Supplier Management before recording a purchase."
        : "No active suppliers match your search filter.";

    public string MedicineLookupError
    {
        get => _medicineLookupError;
        private set
        {
            if (SetProperty(ref _medicineLookupError, value))
            {
                OnPropertyChanged(nameof(HasMedicineLookupError));
                OnPropertyChanged(nameof(HasNoMedicineResults));
            }
        }
    }

    public bool HasMedicineLookupError => !string.IsNullOrWhiteSpace(MedicineLookupError);

    public bool HasNoMedicineResults =>
        !IsSearchingMedicines && !HasMedicineLookupError && MedicineSearchResults.Count == 0 && CanManagePurchases;

    public string MedicineSearchEmptyMessage => string.IsNullOrWhiteSpace(MedicineSearchText)
        ? "No active medicines found in the catalog."
        : $"No active medicines match '{MedicineSearchText.Trim()}'.";

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string PricingWarningMessage
    {
        get => _pricingWarningMessage;
        private set
        {
            if (SetProperty(ref _pricingWarningMessage, value))
            {
                OnPropertyChanged(nameof(HasPricingWarning));
            }
        }
    }

    public bool HasPricingWarning => !string.IsNullOrWhiteSpace(PricingWarningMessage);

    public IReadOnlyDictionary<string, string> ValidationErrors => _validationErrors;

    public string SupplierError => GetFieldError(PurchaseValidationService.Fields.Supplier);
    public string PurchaseDateError => GetFieldError(PurchaseValidationService.Fields.PurchaseDate);
    public string SupplierInvoiceNumberError => GetFieldError(PurchaseValidationService.Fields.SupplierInvoiceNumber);
    public string NotesError => GetFieldError(PurchaseValidationService.Fields.Notes);
    public string MedicineError => GetFieldError(PurchaseValidationService.Fields.Medicine);
    public string BatchNumberError => GetFieldError(PurchaseValidationService.Fields.BatchNumber);
    public string ManufactureDateError => GetFieldError(PurchaseValidationService.Fields.ManufactureDate);
    public string ExpiryDateError => GetFieldError(PurchaseValidationService.Fields.ExpiryDate);
    public string QuantityError => GetFieldError(PurchaseValidationService.Fields.Quantity);
    public string UnitPurchasePriceError => GetFieldError(PurchaseValidationService.Fields.UnitPurchasePrice);
    public string UnitSellingPriceError => GetFieldError(PurchaseValidationService.Fields.UnitSellingPrice);
    public string ItemsError => GetFieldError(PurchaseValidationService.Fields.Items);
    public string DiscountError => GetFieldError(PurchaseValidationService.Fields.DiscountAmount);
    public string TotalsError => GetFieldError(PurchaseValidationService.Fields.Totals);

    public ICommand LoadSuppliersCommand => _loadSuppliersCommand;
    public ICommand SearchMedicinesCommand => _searchMedicinesCommand;
    public ICommand AddPurchaseItemCommand => _addPurchaseItemCommand;
    public ICommand EditPurchaseItemCommand => _editPurchaseItemCommand;
    public ICommand UpdatePurchaseItemCommand => _updatePurchaseItemCommand;
    public ICommand RemovePurchaseItemCommand => _removePurchaseItemCommand;
    public ICommand ClearItemCommand => _clearItemCommand;
    public ICommand CancelPurchaseCommand => _cancelPurchaseCommand;
    public ICommand RefreshLookupCommand => _refreshLookupCommand;
    public ICommand RecordAndReceivePurchaseCommand => _recordAndReceivePurchaseCommand;
    public ICommand VerifyPendingPurchaseCommand => _verifyPendingPurchaseCommand;

    public async Task InitializeAsync()
    {
        if (!CanManagePurchases)
        {
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            RaiseCommandStates();
            return;
        }

        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await RefreshLookupsAsync();
    }

    public async Task RefreshLookupsAsync()
    {
        if (!CanManagePurchases)
        {
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            return;
        }

        ErrorMessage = string.Empty;
        await LoadSuppliersAsync();
        await SearchMedicinesAsync();
    }

    public async Task LoadSuppliersAsync()
    {
        if (!CanManagePurchases)
        {
            AvailableSuppliers.Clear();
            SelectedSupplier = null;
            SupplierLookupError = AuthorizationDeniedException.DefaultMessage;
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            RaiseCommandStates();
            return;
        }

        CancellationTokenSource cts = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _supplierLoadCts, cts);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        long seq = Interlocked.Increment(ref _supplierLoadSequence);
        uint? previouslySelectedId = SelectedSupplier?.SupplierId;

        try
        {
            IsLoadingSuppliers = true;
            SupplierLookupError = string.Empty;

            IReadOnlyList<SupplierLookupItem> suppliers = string.IsNullOrWhiteSpace(SupplierSearchText)
                ? await _supplierLookupService.GetActiveSuppliersAsync(cts.Token)
                : await _supplierLookupService.SearchActiveSuppliersAsync(SupplierSearchText.Trim(), cts.Token);

            if (cts.IsCancellationRequested || seq != Volatile.Read(ref _supplierLoadSequence))
            {
                return;
            }

            _suppressUnsavedTracking = true;
            try
            {
                AvailableSuppliers.Clear();
                foreach (SupplierLookupItem supplier in suppliers)
                {
                    AvailableSuppliers.Add(supplier);
                }

                if (previouslySelectedId.HasValue)
                {
                    SelectedSupplier = AvailableSuppliers.FirstOrDefault(s => s.SupplierId == previouslySelectedId.Value);
                }
            }
            finally
            {
                _suppressUnsavedTracking = false;
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer supplier lookup request.
        }
        catch (AuthorizationDeniedException ex)
        {
            if (seq == Volatile.Read(ref _supplierLoadSequence))
            {
                AvailableSuppliers.Clear();
                SupplierLookupError = ex.Message;
                ErrorMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            if (seq == Volatile.Read(ref _supplierLoadSequence))
            {
                SupplierLookupError = ex.Message;
            }
        }
        finally
        {
            if (seq == Volatile.Read(ref _supplierLoadSequence))
            {
                IsLoadingSuppliers = false;
                OnPropertyChanged(nameof(SuppliersEmptyMessage));
                OnPropertyChanged(nameof(HasNoActiveSuppliers));
            }
        }
    }

    public async Task SearchMedicinesAsync()
    {
        if (!CanManagePurchases)
        {
            MedicineSearchResults.Clear();
            SelectedMedicine = null;
            MedicineLookupError = AuthorizationDeniedException.DefaultMessage;
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            RaiseCommandStates();
            return;
        }

        CancellationTokenSource cts = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _medicineSearchCts, cts);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        long seq = Interlocked.Increment(ref _medicineSearchSequence);
        string? query = string.IsNullOrWhiteSpace(MedicineSearchText) ? null : MedicineSearchText.Trim();
        uint? previousMedId = SelectedMedicine?.MedicineId;

        try
        {
            IsSearchingMedicines = true;
            MedicineLookupError = string.Empty;

            IReadOnlyList<MedicineLookupItem> matches = await _medicineLookupService.SearchActiveMedicinesAsync(
                searchTerm: query,
                categoryId: null,
                cancellationToken: cts.Token);

            if (cts.IsCancellationRequested || seq != Volatile.Read(ref _medicineSearchSequence))
            {
                return;
            }

            MedicineSearchResults.Clear();
            foreach (MedicineLookupItem item in matches)
            {
                // Enforce active-only medicine selection defensively even if a downstream fake returns inactive items
                if (item.IsActive)
                {
                    MedicineSearchResults.Add(item);
                }
            }

            if (previousMedId.HasValue)
            {
                MedicineLookupItem? retained = MedicineSearchResults.FirstOrDefault(m => m.MedicineId == previousMedId.Value);
                if (retained is not null)
                {
                    SelectedMedicine = retained;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer search query.
        }
        catch (AuthorizationDeniedException ex)
        {
            if (seq == Volatile.Read(ref _medicineSearchSequence))
            {
                MedicineSearchResults.Clear();
                MedicineLookupError = ex.Message;
                ErrorMessage = ex.Message;
            }
        }
        catch (Exception ex)
        {
            if (seq == Volatile.Read(ref _medicineSearchSequence))
            {
                MedicineLookupError = ex.Message;
            }
        }
        finally
        {
            if (seq == Volatile.Read(ref _medicineSearchSequence))
            {
                IsSearchingMedicines = false;
                OnPropertyChanged(nameof(MedicineSearchEmptyMessage));
                OnPropertyChanged(nameof(HasNoMedicineResults));
            }
        }
    }

    public bool AddPurchaseItem()
    {
        if (!EnsureAuthorized())
        {
            return false;
        }

        PurchaseLineValidationInput input = BuildCurrentLineValidationInput();
        PurchaseValidationResult validation = _validationService.ValidateLine(
            input,
            out PurchaseLineRequest? normalizedLine,
            out _,
            existingLines: PurchaseItems.Select(l => l.ToDuplicateKey()),
            editingLineKey: null,
            currentDate: _todayProvider());

        ApplyLineValidationResult(validation);

        if (!validation.IsValid || normalizedLine is null || SelectedMedicine is null)
        {
            return false;
        }

        string dateFormat = _settingsService.CurrentSettings.DateFormat;
        PurchaseLineViewModel lineVm = new(
            medicine: SelectedMedicine,
            batchNumber: normalizedLine.BatchNumber,
            manufactureDate: normalizedLine.ManufactureDate,
            expiryDate: normalizedLine.ExpiryDate,
            quantity: normalizedLine.Quantity,
            unitPurchasePrice: normalizedLine.UnitPurchasePrice,
            unitSellingPrice: normalizedLine.UnitSellingPrice,
            calculationService: _calculationService,
            dateFormat: dateFormat);

        PurchaseItems.Add(lineVm);
        ClearFieldError(PurchaseValidationService.Fields.Items);
        HasUnsavedChanges = true;

        RecalculateTotals();
        ClearItemEntry();
        NotifyItemCollectionChanged();
        return true;
    }

    public void BeginEditPurchaseItem(PurchaseLineViewModel? target)
    {
        if (target is null || !EnsureAuthorized())
        {
            return;
        }

        _editingLineKey = target.LineKey;
        SelectedPurchaseItem = target;

        // Ensure the line's medicine is present in the dropdown collection so selection binds cleanly
        MedicineLookupItem? existingInList = MedicineSearchResults.FirstOrDefault(m => m.MedicineId == target.MedicineId);
        if (existingInList is null)
        {
            MedicineSearchResults.Insert(0, target.Medicine);
            existingInList = target.Medicine;
        }

        _suppressMedicineAutoSearch = true;
        try
        {
            SelectedMedicine = existingInList;
            BatchNumber = target.BatchNumber;
            ManufactureDate = target.ManufactureDate?.ToDateTime(TimeOnly.MinValue);
            ExpiryDate = target.ExpiryDate.ToDateTime(TimeOnly.MinValue);
            Quantity = target.Quantity.ToString(CultureInfo.InvariantCulture);
            UnitPurchasePrice = target.UnitPurchasePrice.ToString("0.00", CultureInfo.InvariantCulture);
            UnitSellingPrice = target.UnitSellingPrice.ToString("0.00", CultureInfo.InvariantCulture);
        }
        finally
        {
            _suppressMedicineAutoSearch = false;
        }

        ClearLineFieldErrors();
        UpdatePricingWarningPreview();
        OnPropertyChanged(nameof(IsEditingLine));
        OnPropertyChanged(nameof(EditingLineBannerText));
        RaiseCommandStates();
    }

    public bool UpdatePurchaseItem()
    {
        if (!_editingLineKey.HasValue || !EnsureAuthorized())
        {
            return false;
        }

        PurchaseLineViewModel? existingLine = PurchaseItems.FirstOrDefault(l => l.LineKey == _editingLineKey.Value);
        if (existingLine is null)
        {
            ClearItemEntry();
            return false;
        }

        PurchaseLineValidationInput input = BuildCurrentLineValidationInput();
        PurchaseValidationResult validation = _validationService.ValidateLine(
            input,
            out PurchaseLineRequest? normalizedLine,
            out _,
            existingLines: PurchaseItems.Select(l => l.ToDuplicateKey()),
            editingLineKey: _editingLineKey.Value,
            currentDate: _todayProvider());

        ApplyLineValidationResult(validation);

        if (!validation.IsValid || normalizedLine is null || SelectedMedicine is null)
        {
            return false;
        }

        existingLine.UpdateFromValidated(SelectedMedicine, normalizedLine, _calculationService);
        HasUnsavedChanges = true;

        RecalculateTotals();
        ClearItemEntry();
        NotifyItemCollectionChanged();
        return true;
    }

    public bool RemovePurchaseItem(PurchaseLineViewModel? target)
    {
        if (target is null || !EnsureAuthorized())
        {
            return false;
        }

        bool confirmed = _dialogService.Confirm(
            title: "Remove Purchase Item?",
            message: $"Remove {target.MedicineCode} — {target.MedicineName} (Batch {target.BatchNumber}, Qty {target.Quantity}) from this draft purchase?",
            confirmText: "Remove Item",
            cancelText: "Keep Item",
            isDestructive: true);

        if (!confirmed)
        {
            return false;
        }

        if (_editingLineKey.HasValue && _editingLineKey.Value == target.LineKey)
        {
            ClearItemEntry();
        }

        PurchaseItems.Remove(target);
        if (ReferenceEquals(SelectedPurchaseItem, target))
        {
            SelectedPurchaseItem = null;
        }

        HasUnsavedChanges = true;
        RecalculateTotals();
        NotifyItemCollectionChanged();
        return true;
    }

    public void ClearItemEntry()
    {
        _editingLineKey = null;

        _suppressMedicineAutoSearch = true;
        try
        {
            SelectedMedicine = null;
            BatchNumber = string.Empty;
            ManufactureDate = null;
            ExpiryDate = null;
            Quantity = string.Empty;
            UnitPurchasePrice = string.Empty;
            UnitSellingPrice = string.Empty;
        }
        finally
        {
            _suppressMedicineAutoSearch = false;
        }

        PricingWarningMessage = string.Empty;
        ClearLineFieldErrors();
        OnPropertyChanged(nameof(IsEditingLine));
        OnPropertyChanged(nameof(EditingLineBannerText));
        OnPropertyChanged(nameof(LinePreviewTotalDisplay));
        RaiseCommandStates();
    }

    /// <summary>
    /// Validates the entire purchase draft and builds a stable, immutable <see cref="PurchaseCreateRequest"/>
    /// snapshot prepared for Prompt 04's <see cref="IPurchaseService.RecordAndReceivePurchaseAsync"/>.
    /// Does not perform any database writes.
    /// </summary>
    public bool TryBuildValidatedRequest(
        out PurchaseCreateRequest? request,
        out PurchaseValidationResult validationResult)
    {
        request = null;

        if (!CanManagePurchases)
        {
            Dictionary<string, string> authError = new(StringComparer.Ordinal)
            {
                [PurchaseValidationService.Fields.Totals] = AuthorizationDeniedException.DefaultMessage
            };
            validationResult = new PurchaseValidationResult(authError);
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            return false;
        }

        PurchaseLineRequest[] snapshotItems = PurchaseItems.Select(l => l.ToLineRequest()).ToArray();
        PurchaseDraftValidationInput draftInput = new(
            SupplierId: SelectedSupplier?.SupplierId,
            PurchaseDate: PurchaseDate,
            SupplierInvoiceNumber: SupplierInvoiceNumber,
            Notes: Notes,
            DiscountAmountText: DiscountAmount,
            Items: snapshotItems);

        validationResult = _validationService.ValidatePurchase(
            draftInput,
            out request,
            out PurchaseSummaryCalculationResult? summary,
            currentDate: _todayProvider());

        ApplyFullValidationResult(validationResult);

        if (summary is not null)
        {
            Subtotal = summary.SubtotalAmountLkr;
            DiscountAmountValue = summary.NormalizedDiscountAmountLkr;
            GrandTotal = summary.GrandTotalAmountLkr;
            TotalItemCount = summary.TotalLineItems;
            TotalQuantity = summary.TotalQuantity;
        }

        return validationResult.IsValid && request is not null;
    }

    public bool ConfirmDiscardIfDirty()
    {
        if (!HasUnsavedChanges)
        {
            return true;
        }

        return _dialogService.Confirm(
            title: "Discard Unsaved Purchase?",
            message: "Your purchase information has not been saved. Leaving this page will discard your changes.",
            confirmText: "Discard Changes",
            cancelText: "Continue Editing",
            isDestructive: true);
    }

    public async Task<bool> RecordAndReceivePurchaseAsync()
    {
        if (!IsReceivingAvailable || _purchaseService is null || IsSubmitting || HasUncertainCommitOutcome)
        {
            return false;
        }

        if (!CanReceiveStock)
        {
            _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
            ErrorMessage = AuthorizationDeniedException.DefaultMessage;
            return false;
        }

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        if (!TryBuildValidatedRequest(out PurchaseCreateRequest? validatedRequest, out PurchaseValidationResult validation)
            || validatedRequest is null)
        {
            ErrorMessage = string.IsNullOrWhiteSpace(validation.ErrorSummary)
                ? "Please correct the highlighted purchase fields before receiving stock."
                : validation.ErrorSummary;
            return false;
        }

        string dateFormat = _settingsService.CurrentSettings.DateFormat;
        string supplierDisplay = SelectedSupplier?.DisplayName ?? $"Supplier #{validatedRequest.SupplierId}";
        string purchaseDateDisplay = validatedRequest.PurchaseDate!.Value.ToString(dateFormat);
        string invoiceLine = string.IsNullOrWhiteSpace(validatedRequest.SupplierInvoiceNumber)
            ? string.Empty
            : $"Supplier Invoice: {validatedRequest.SupplierInvoiceNumber}\n";

        string confirmMessage =
            $"Supplier: {supplierDisplay}\n" +
            $"Purchase Date: {purchaseDateDisplay}\n" +
            invoiceLine +
            $"Items: {TotalItemCount} line(s) ({TotalQuantity} total units)\n" +
            $"Subtotal: {SubtotalDisplay}\n" +
            $"Discount: {DiscountDisplay}\n" +
            $"Grand Total: {GrandTotalDisplay}\n\n" +
            "Confirming this purchase will record the supplier invoice and receive the medicine batches into inventory.";

        bool confirmed = _dialogService.Confirm(
            title: "Confirm Purchase Receiving",
            message: confirmMessage,
            confirmText: "Confirm & Receive",
            cancelText: "Continue Editing",
            isDestructive: false);

        if (!confirmed)
        {
            return false;
        }

        // Assign a stable submission purchase number for this attempt and retain it across retries
        _pendingSubmissionPurchaseNumber ??= _purchaseNumberGenerator.Generate();
        PurchaseNumberDisplay = _pendingSubmissionPurchaseNumber;

        PurchaseCreateRequest submissionSnapshot = validatedRequest with
        {
            PurchaseNumber = _pendingSubmissionPurchaseNumber
        };

        PurchaseReceiptResult? committedReceipt = null;

        using (IDisposable pendingOp = _pendingOperationTracker.BeginOperation($"Receiving purchase {_pendingSubmissionPurchaseNumber}"))
        {
            LoadingMessage = SubmittingLoadingMessage;
            IsSubmitting = true;

            try
            {
                committedReceipt = await _purchaseService.RecordAndReceivePurchaseAsync(submissionSnapshot);
            }
            catch (PurchaseCommitOutcomeUncertainException ex)
            {
                _pendingSubmissionPurchaseNumber = ex.PurchaseNumber;
                _pendingUncertainRequest = submissionSnapshot;
                PurchaseNumberDisplay = ex.PurchaseNumber;
                HasUncertainCommitOutcome = true;
                ErrorMessage = ex.Message;
                return false;
            }
            catch (PurchaseValidationException ex)
            {
                // Failed before any database write — safe to release pending number and preserve edits
                _pendingSubmissionPurchaseNumber = null;
                PurchaseNumberDisplay = DefaultPurchaseNumberDisplay;
                ApplyFullValidationResult(ex.ValidationResult);
                ErrorMessage = ex.Message;
                return false;
            }
            catch (AuthorizationDeniedException ex)
            {
                _pendingSubmissionPurchaseNumber = null;
                PurchaseNumberDisplay = DefaultPurchaseNumberDisplay;
                _dialogService.ShowAccessDenied(ex.Message);
                ErrorMessage = ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                // Preserve entered form fields and submission purchase number for safe retry
                ErrorMessage = ex.Message;
                return false;
            }
            finally
            {
                IsSubmitting = false;
                LoadingMessage = DefaultLookupLoadingMessage;
            }
        }

        if (committedReceipt is null)
        {
            return false;
        }

        await HandleConfirmedReceiptAsync(committedReceipt);
        return true;
    }

    public async Task<bool> VerifyPendingPurchaseAsync()
    {
        if (!HasUncertainCommitOutcome
            || _purchaseService is null
            || string.IsNullOrWhiteSpace(_pendingSubmissionPurchaseNumber)
            || _pendingUncertainRequest is null
            || IsSubmitting)
        {
            return false;
        }

        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        PurchaseReceiptResult? verifiedReceipt = null;

        using (IDisposable pendingOp = _pendingOperationTracker.BeginOperation($"Verifying purchase {_pendingSubmissionPurchaseNumber}"))
        {
            LoadingMessage = $"Verifying purchase status ({_pendingSubmissionPurchaseNumber})...";
            IsSubmitting = true;

            try
            {
                verifiedReceipt = await _purchaseService.ReconcilePurchaseSubmissionAsync(
                    _pendingSubmissionPurchaseNumber,
                    _pendingUncertainRequest);
            }
            catch (PurchaseCommitOutcomeUncertainException ex)
            {
                ErrorMessage = ex.Message;
                return false;
            }
            catch (AuthorizationDeniedException ex)
            {
                _dialogService.ShowAccessDenied(ex.Message);
                ErrorMessage = ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
                return false;
            }
            finally
            {
                IsSubmitting = false;
                LoadingMessage = DefaultLookupLoadingMessage;
            }
        }

        if (verifiedReceipt is not null)
        {
            await HandleConfirmedReceiptAsync(verifiedReceipt);
            return true;
        }

        // Verified cleanly that no committed purchase exists for this number — safe to unlock form for retry
        string verifiedNumber = _pendingSubmissionPurchaseNumber;
        _pendingUncertainRequest = null;
        HasUncertainCommitOutcome = false;
        InfoMessage = $"Verification confirmed purchase '{verifiedNumber}' was not saved. Review the form and click Record & Receive Purchase to retry safely.";
        return false;
    }

    private async Task HandleConfirmedReceiptAsync(PurchaseReceiptResult receipt)
    {
        LastReceipt = receipt;
        _pendingSubmissionPurchaseNumber = null;
        _pendingUncertainRequest = null;
        HasUncertainCommitOutcome = false;
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;

        PurchaseRecorded?.Invoke(this, receipt);

        string dateFormat = _settingsService.CurrentSettings.DateFormat;
        PurchaseReceiptAction action = _purchaseDialogService.ShowPurchaseReceiptDialog(receipt, dateFormat);

        if (action == PurchaseReceiptAction.ViewPurchaseDetails && _purchaseService is not null)
        {
            try
            {
                PurchaseDetailsDto? details = await _purchaseService.GetPurchaseDetailsAsync(receipt.PurchaseId);
                if (details is not null)
                {
                    _purchaseDialogService.ShowPurchaseDetailsDialog(details, dateFormat);
                }
            }
            catch (AuthorizationDeniedException ex)
            {
                _dialogService.ShowAccessDenied(ex.Message);
                ErrorMessage = ex.Message;
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
            }
        }

        DiscardUnsavedChanges();
        await RefreshLookupsAsync();

        if (action is PurchaseReceiptAction.Close or PurchaseReceiptAction.ViewPurchaseDetails)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool CanExecuteRecordAndReceive() =>
        IsReceivingAvailable
        && CanReceiveStock
        && !IsBusy
        && !IsSubmitting
        && !HasUncertainCommitOutcome
        && HasPurchaseItems
        && !IsEditingLine;

    public bool CancelPurchase()
    {
        if (!ConfirmDiscardIfDirty())
        {
            return false;
        }

        DiscardUnsavedChanges();
        CloseRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void DiscardUnsavedChanges()
    {
        CancelPendingLookups();

        _pendingSubmissionPurchaseNumber = null;
        _pendingUncertainRequest = null;
        HasUncertainCommitOutcome = false;

        _suppressUnsavedTracking = true;
        _suppressMedicineAutoSearch = true;
        try
        {
            SelectedSupplier = null;
            SupplierSearchText = string.Empty;
            PurchaseDate = _todayProvider().ToDateTime(TimeOnly.MinValue);
            SupplierInvoiceNumber = string.Empty;
            PurchaseNumberDisplay = DefaultPurchaseNumberDisplay;
            MedicineSearchText = string.Empty;
            Notes = string.Empty;
            DiscountAmount = "0.00";
            PurchaseItems.Clear();
            SelectedPurchaseItem = null;
            ClearItemEntry();
        }
        finally
        {
            _suppressMedicineAutoSearch = false;
            _suppressUnsavedTracking = false;
        }

        _validationErrors.Clear();
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        PricingWarningMessage = string.Empty;
        HasUnsavedChanges = false;
        RecalculateTotals();
        NotifyAllValidationProperties();
        NotifyItemCollectionChanged();
    }

    private PurchaseLineValidationInput BuildCurrentLineValidationInput() => new(
        MedicineId: SelectedMedicine?.MedicineId,
        BatchNumber: BatchNumber,
        ManufactureDate: ManufactureDate.HasValue ? DateOnly.FromDateTime(ManufactureDate.Value) : null,
        ExpiryDate: ExpiryDate.HasValue ? DateOnly.FromDateTime(ExpiryDate.Value) : null,
        QuantityText: Quantity,
        UnitPurchasePriceText: UnitPurchasePrice,
        UnitSellingPriceText: UnitSellingPrice);

    private void RecalculateTotals()
    {
        PurchaseLineRequest[] lines = PurchaseItems.Select(l => l.ToLineRequest()).ToArray();
        TotalItemCount = lines.Length;

        decimal computedSubtotal = 0m;
        int computedQty = 0;

        ClearFieldError(PurchaseValidationService.Fields.Totals);
        ClearFieldError(PurchaseValidationService.Fields.DiscountAmount);

        if (lines.Length > 0)
        {
            try
            {
                PurchaseSummaryCalculationResult subtotalOnly = _calculationService.CalculateSummary(lines, 0m);
                computedSubtotal = subtotalOnly.SubtotalAmountLkr;
                computedQty = subtotalOnly.TotalQuantity;
            }
            catch (OverflowException ex)
            {
                SetFieldError(PurchaseValidationService.Fields.Totals, ex.Message);
            }
        }

        Subtotal = computedSubtotal;
        TotalQuantity = computedQty;

        // Validate discount without silently mutating the user's DiscountAmount text
        if (string.IsNullOrWhiteSpace(DiscountAmount))
        {
            DiscountAmountValue = 0m;
            GrandTotal = computedSubtotal;
            return;
        }

        if (!PurchaseCalculationService.TryParseDecimalInput(DiscountAmount, out decimal rawDiscount, out bool overflow))
        {
            DiscountAmountValue = 0m;
            GrandTotal = computedSubtotal;
            SetFieldError(
                PurchaseValidationService.Fields.DiscountAmount,
                overflow
                    ? $"Discount exceeds the maximum supported value of {PurchaseCalculationService.FormatCurrency(PurchaseCalculationService.MaxDecimalAmountLkr)}."
                    : "Enter a valid decimal amount for discount.");
            return;
        }

        if (rawDiscount < 0m)
        {
            DiscountAmountValue = 0m;
            GrandTotal = computedSubtotal;
            SetFieldError(
                PurchaseValidationService.Fields.DiscountAmount,
                "Discount amount cannot be negative.");
            return;
        }

        decimal normalizedDiscount;
        try
        {
            normalizedDiscount = _calculationService.NormalizeMoney(rawDiscount);
        }
        catch (OverflowException ex)
        {
            DiscountAmountValue = 0m;
            GrandTotal = computedSubtotal;
            SetFieldError(PurchaseValidationService.Fields.DiscountAmount, ex.Message);
            return;
        }

        DiscountAmountValue = normalizedDiscount;

        if (normalizedDiscount > computedSubtotal)
        {
            GrandTotal = 0m;
            SetFieldError(
                PurchaseValidationService.Fields.DiscountAmount,
                $"Discount ({PurchaseCalculationService.FormatCurrency(normalizedDiscount)}) cannot exceed the subtotal ({PurchaseCalculationService.FormatCurrency(computedSubtotal)}).");
            return;
        }

        GrandTotal = decimal.Round(computedSubtotal - normalizedDiscount, 2, PurchaseCalculationService.RoundingPolicy);
    }

    private void ValidateHeaderField(string fieldName)
    {
        if (fieldName == PurchaseValidationService.Fields.PurchaseDate)
        {
            if (!PurchaseDate.HasValue)
            {
                SetFieldError(fieldName, "Purchase date is required.");
            }
            else
            {
                ClearFieldError(fieldName);
            }
        }
        else if (fieldName == PurchaseValidationService.Fields.SupplierInvoiceNumber)
        {
            string? normalized = PurchaseValidationService.NormalizeOptional(SupplierInvoiceNumber);
            if (normalized is not null && normalized.Length > Purchase.MaxSupplierInvoiceNumberLength)
            {
                SetFieldError(
                    fieldName,
                    $"Supplier invoice number must not exceed {Purchase.MaxSupplierInvoiceNumberLength} characters.");
            }
            else
            {
                ClearFieldError(fieldName);
            }
        }
        else if (fieldName == PurchaseValidationService.Fields.Notes)
        {
            string? normalized = PurchaseValidationService.NormalizeOptional(Notes);
            if (normalized is not null && normalized.Length > Purchase.MaxNotesLength)
            {
                SetFieldError(
                    fieldName,
                    $"Purchase notes must not exceed {Purchase.MaxNotesLength} characters.");
            }
            else
            {
                ClearFieldError(fieldName);
            }
        }
    }

    private void UpdatePricingWarningPreview()
    {
        if (PurchaseCalculationService.TryParseDecimalInput(UnitPurchasePrice, out decimal rawBuy, out _)
            && PurchaseCalculationService.TryParseDecimalInput(UnitSellingPrice, out decimal rawSell, out _)
            && rawBuy >= 0m
            && rawSell >= 0m)
        {
            try
            {
                decimal buy = _calculationService.NormalizeMoney(rawBuy);
                decimal sell = _calculationService.NormalizeMoney(rawSell);
                if (sell < buy)
                {
                    PricingWarningMessage =
                        $"Notice: Unit selling price ({PurchaseCalculationService.FormatCurrency(sell)}) is lower than unit purchase price ({PurchaseCalculationService.FormatCurrency(buy)}).";
                    return;
                }
            }
            catch (OverflowException)
            {
                // Handled by field validation.
            }
        }

        PricingWarningMessage = string.Empty;
    }

    private async Task ExecuteImmediateMedicineSearchAsync()
    {
        CancelMedicineDebounce();
        await SearchMedicinesAsync();
    }

    private void ScheduleDebouncedMedicineSearch()
    {
        CancelMedicineDebounce();

        if (_searchDebounceDelay <= TimeSpan.Zero)
        {
            _ = SearchMedicinesAsync();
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
                await SearchMedicinesAsync();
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

    private void CancelPendingLookups()
    {
        CancelMedicineDebounce();

        CancellationTokenSource? supplierCts = Interlocked.Exchange(ref _supplierLoadCts, null);
        if (supplierCts is not null)
        {
            supplierCts.Cancel();
            supplierCts.Dispose();
        }

        CancellationTokenSource? medCts = Interlocked.Exchange(ref _medicineSearchCts, null);
        if (medCts is not null)
        {
            medCts.Cancel();
            medCts.Dispose();
        }
    }

    private void ApplyLineValidationResult(PurchaseValidationResult result)
    {
        ClearLineFieldErrors();
        foreach (KeyValuePair<string, string> kvp in result.FieldErrors)
        {
            _validationErrors[kvp.Key] = kvp.Value;
        }

        PricingWarningMessage = result.Warnings.Count > 0 ? result.Warnings[0] : string.Empty;
        NotifyAllValidationProperties();
    }

    private void ApplyFullValidationResult(PurchaseValidationResult result)
    {
        _validationErrors = new Dictionary<string, string>(result.FieldErrors, StringComparer.Ordinal);
        NotifyAllValidationProperties();
    }

    private void ClearLineFieldErrors()
    {
        _validationErrors.Remove(PurchaseValidationService.Fields.Medicine);
        _validationErrors.Remove(PurchaseValidationService.Fields.BatchNumber);
        _validationErrors.Remove(PurchaseValidationService.Fields.ManufactureDate);
        _validationErrors.Remove(PurchaseValidationService.Fields.ExpiryDate);
        _validationErrors.Remove(PurchaseValidationService.Fields.Quantity);
        _validationErrors.Remove(PurchaseValidationService.Fields.UnitPurchasePrice);
        _validationErrors.Remove(PurchaseValidationService.Fields.UnitSellingPrice);
        NotifyAllValidationProperties();
    }

    private void SetFieldError(string field, string message)
    {
        _validationErrors[field] = message;
        NotifyAllValidationProperties();
    }

    private void ClearFieldError(string field)
    {
        if (_validationErrors.Remove(field))
        {
            NotifyAllValidationProperties();
        }
    }

    private string GetFieldError(string field) =>
        _validationErrors.TryGetValue(field, out string? error) ? error : string.Empty;

    private void NotifyAllValidationProperties()
    {
        OnPropertyChanged(nameof(ValidationErrors));
        OnPropertyChanged(nameof(SupplierError));
        OnPropertyChanged(nameof(PurchaseDateError));
        OnPropertyChanged(nameof(SupplierInvoiceNumberError));
        OnPropertyChanged(nameof(NotesError));
        OnPropertyChanged(nameof(MedicineError));
        OnPropertyChanged(nameof(BatchNumberError));
        OnPropertyChanged(nameof(ManufactureDateError));
        OnPropertyChanged(nameof(ExpiryDateError));
        OnPropertyChanged(nameof(QuantityError));
        OnPropertyChanged(nameof(UnitPurchasePriceError));
        OnPropertyChanged(nameof(UnitSellingPriceError));
        OnPropertyChanged(nameof(ItemsError));
        OnPropertyChanged(nameof(DiscountError));
        OnPropertyChanged(nameof(TotalsError));
    }

    private void NotifyItemCollectionChanged()
    {
        OnPropertyChanged(nameof(HasPurchaseItems));
        OnPropertyChanged(nameof(IsItemsEmptyVisible));
        RaiseCommandStates();
    }

    private void MarkUnsavedIfTracking()
    {
        if (!_suppressUnsavedTracking)
        {
            HasUnsavedChanges = true;
        }
    }

    private bool EnsureAuthorized()
    {
        if (CanManagePurchases)
        {
            return true;
        }

        _dialogService.ShowAccessDenied(AuthorizationDeniedException.DefaultMessage);
        ErrorMessage = AuthorizationDeniedException.DefaultMessage;
        return false;
    }

    private PurchaseLineViewModel? ResolveTargetLine(object? parameter) =>
        parameter as PurchaseLineViewModel ?? SelectedPurchaseItem;

    private void UpdateAggregateBusy()
    {
        IsBusy = IsLoadingSuppliers || IsSearchingMedicines || IsSubmitting;
        OnPropertyChanged(nameof(IsFormEditable));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        _loadSuppliersCommand.RaiseCanExecuteChanged();
        _searchMedicinesCommand.RaiseCanExecuteChanged();
        _addPurchaseItemCommand.RaiseCanExecuteChanged();
        _editPurchaseItemCommand.RaiseCanExecuteChanged();
        _updatePurchaseItemCommand.RaiseCanExecuteChanged();
        _removePurchaseItemCommand.RaiseCanExecuteChanged();
        _clearItemCommand.RaiseCanExecuteChanged();
        _cancelPurchaseCommand.RaiseCanExecuteChanged();
        _refreshLookupCommand.RaiseCanExecuteChanged();
        _recordAndReceivePurchaseCommand.RaiseCanExecuteChanged();
        _verifyPendingPurchaseCommand.RaiseCanExecuteChanged();
    }
}
