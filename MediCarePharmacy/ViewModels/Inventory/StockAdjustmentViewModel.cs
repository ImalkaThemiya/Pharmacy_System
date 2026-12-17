using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

public sealed record AdjustmentReasonOption(
    string DisplayName,
    string ReasonPrefix,
    StockMovementType MovementType);

/// <summary>
/// ViewModel backing the authorized Stock Adjustment modal dialog.
/// Enforces positive adjustment quantities, non-negative projected stock, mandatory reason,
/// and genuine authenticated operator identity before executing an atomic <c>MySqlTransaction</c>.
/// </summary>
public sealed class StockAdjustmentViewModel : BaseViewModel
{
    private readonly IInventoryStockService _stockService;
    private readonly IDialogService _dialogService;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;
    private readonly BatchInventoryItem _batch;
    private readonly AsyncRelayCommand _submitCommand;

    private AdjustmentReasonOption _selectedReasonOption;
    private string _quantityText = string.Empty;
    private string _reasonDetails = string.Empty;
    private string _formError = string.Empty;
    private string _quantityError = string.Empty;
    private string _reasonError = string.Empty;
    private string _projectedQuantityDisplay;
    private bool _isProjectedNegative;

    public StockAdjustmentViewModel(
        IInventoryStockService stockService,
        IDialogService dialogService,
        IInventoryAuthorizationProvider authorizationProvider,
        BatchInventoryItem batch)
    {
        _stockService = stockService ?? throw new ArgumentNullException(nameof(stockService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _authorizationProvider = authorizationProvider ?? throw new ArgumentNullException(nameof(authorizationProvider));
        _batch = batch ?? throw new ArgumentNullException(nameof(batch));

        PageTitle = "Stock Adjustment";
        PageSubtitle = "Record an audited inventory adjustment inside an atomic database transaction.";

        ReasonOptions = new ObservableCollection<AdjustmentReasonOption>
        {
            new("Damaged Stock (Decrease)", "Damaged stock", StockMovementType.AdjustmentOut),
            new("Missing / Shrinkage Stock (Decrease)", "Missing stock", StockMovementType.AdjustmentOut),
            new("Stock-Count Correction — Decrease", "Stock-count correction (decrease)", StockMovementType.AdjustmentOut),
            new("Stock-Count Correction — Increase", "Stock-count correction (increase)", StockMovementType.AdjustmentIn),
            new("Expired-Stock Disposal (Write-Off)", "Expired-stock disposal", StockMovementType.ExpiredWriteOff)
        };

        _selectedReasonOption = batch.IsExpired ? ReasonOptions[4] : ReasonOptions[0];
        if (batch.IsExpired && batch.AvailableQuantity > 0)
        {
            _quantityText = batch.AvailableQuantity.ToString(CultureInfo.InvariantCulture);
        }

        _projectedQuantityDisplay = string.Empty;
        UpdateProjection();

        _submitCommand = new AsyncRelayCommand(SubmitAsync, () => !IsBusy && CanSubmit);
    }

    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<AdjustmentReasonOption> ReasonOptions { get; }

    public bool CanSubmit =>
        _authorizationProvider.IsAuthenticated
        && _authorizationProvider.CanManageMedicines
        && _authorizationProvider.CurrentUserId is > 0;

    public string BatchNumber => _batch.BatchNumber;
    public string MedicineDisplay => _batch.MedicineDisplayName;
    public string ExpiryDateDisplay => _batch.ExpiryDateDisplay;
    public string BatchStatusLabel => _batch.StatusLabel;
    public string BatchStatusBadgeState => _batch.StatusBadgeState;
    public int CurrentAvailableQuantity => _batch.AvailableQuantity;

    public string OperatorDisplay => CanSubmit
        ? $"User ID {_authorizationProvider.CurrentUserId} ({_authorizationProvider.CurrentRoleName})"
        : "Not authenticated (adjustment disabled)";

    public AdjustmentReasonOption SelectedReasonOption
    {
        get => _selectedReasonOption;
        set
        {
            if (value is not null && SetProperty(ref _selectedReasonOption, value))
            {
                FormError = string.Empty;
                QuantityError = string.Empty;
                UpdateProjection();
            }
        }
    }

    public string QuantityText
    {
        get => _quantityText;
        set
        {
            if (SetProperty(ref _quantityText, value))
            {
                QuantityError = string.Empty;
                FormError = string.Empty;
                UpdateProjection();
            }
        }
    }

    public string ReasonDetails
    {
        get => _reasonDetails;
        set
        {
            if (SetProperty(ref _reasonDetails, value))
            {
                ReasonError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string ProjectedQuantityDisplay
    {
        get => _projectedQuantityDisplay;
        private set => SetProperty(ref _projectedQuantityDisplay, value);
    }

    public bool IsProjectedNegative
    {
        get => _isProjectedNegative;
        private set => SetProperty(ref _isProjectedNegative, value);
    }

    public string FormError
    {
        get => _formError;
        private set
        {
            if (SetProperty(ref _formError, value))
            {
                OnPropertyChanged(nameof(HasFormError));
            }
        }
    }

    public bool HasFormError => !string.IsNullOrWhiteSpace(FormError);

    public string QuantityError
    {
        get => _quantityError;
        private set => SetProperty(ref _quantityError, value);
    }

    public string ReasonError
    {
        get => _reasonError;
        private set => SetProperty(ref _reasonError, value);
    }

    public ICommand SubmitCommand => _submitCommand;

    private async Task SubmitAsync()
    {
        FormError = string.Empty;

        if (!CanSubmit)
        {
            FormError = _authorizationProvider.AccessDeniedMessage;
            return;
        }

        if (!TryValidate(out int parsedQuantity, out string combinedReason))
        {
            return;
        }

        bool isInbound = SelectedReasonOption.MovementType == StockMovementType.AdjustmentIn;
        int projectedAfter = isInbound
            ? CurrentAvailableQuantity + parsedQuantity
            : CurrentAvailableQuantity - parsedQuantity;

        string actionSummary = isInbound
            ? $"Increase batch '{BatchNumber}' by +{parsedQuantity} unit(s) ({CurrentAvailableQuantity} → {projectedAfter})?"
            : $"Deduct {parsedQuantity} unit(s) from batch '{BatchNumber}' ({CurrentAvailableQuantity} → {projectedAfter})?";

        bool confirmed = _dialogService.Confirm(
            title: "Confirm Stock Adjustment",
            message: $"{actionSummary}\n\nMovement Type: {SelectedReasonOption.MovementType.ToDbValue()}\nReason: {combinedReason}",
            confirmText: "Apply Adjustment",
            cancelText: "Cancel",
            isDestructive: !isInbound);

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        _submitCommand.RaiseCanExecuteChanged();

        try
        {
            StockAdjustmentRequest request = new(
                BatchId: _batch.BatchId,
                MovementType: SelectedReasonOption.MovementType,
                Quantity: parsedQuantity,
                PerformedByUserId: _authorizationProvider.CurrentUserId,
                Reason: combinedReason);

            await _stockService.AdjustStockAsync(request);
            RequestClose?.Invoke(this, true);
        }
        catch (UnauthorizedAccessException ex)
        {
            FormError = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            FormError = ex.Message;
        }
        catch (Exception ex)
        {
            FormError = $"Stock adjustment failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _submitCommand.RaiseCanExecuteChanged();
        }
    }

    private bool TryValidate(out int quantity, out string combinedReason)
    {
        bool isValid = true;
        quantity = 0;

        if (!int.TryParse(QuantityText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out quantity) || quantity <= 0)
        {
            QuantityError = "Enter a positive whole number greater than 0.";
            isValid = false;
        }
        else if (SelectedReasonOption.MovementType != StockMovementType.AdjustmentIn && quantity > CurrentAvailableQuantity)
        {
            QuantityError = $"Cannot deduct {quantity} unit(s); only {CurrentAvailableQuantity} unit(s) currently available.";
            isValid = false;
        }

        if (SelectedReasonOption.MovementType == StockMovementType.ExpiredWriteOff && !_batch.IsExpired)
        {
            FormError = $"Batch '{BatchNumber}' expires on {ExpiryDateDisplay} and is not yet expired. Select a regular adjustment type instead.";
            isValid = false;
        }

        string details = ReasonDetails.Trim();
        if (details.Length == 0)
        {
            ReasonError = "Enter specific audit notes explaining this adjustment.";
            isValid = false;
        }

        combinedReason = details.Length == 0
            ? SelectedReasonOption.ReasonPrefix
            : $"{SelectedReasonOption.ReasonPrefix}: {details}";

        if (combinedReason.Length > InventoryStockService.MaxReasonLength)
        {
            ReasonError = $"Combined reason cannot exceed {InventoryStockService.MaxReasonLength} characters.";
            isValid = false;
        }

        if (!isValid && string.IsNullOrWhiteSpace(FormError))
        {
            FormError = "Please correct the highlighted validation errors before submitting.";
        }

        return isValid;
    }

    private void UpdateProjection()
    {
        if (!int.TryParse(QuantityText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int qty) || qty <= 0)
        {
            IsProjectedNegative = false;
            ProjectedQuantityDisplay = $"Current: {CurrentAvailableQuantity} unit(s)";
            return;
        }

        bool isInbound = SelectedReasonOption.MovementType == StockMovementType.AdjustmentIn;
        int projected = isInbound ? CurrentAvailableQuantity + qty : CurrentAvailableQuantity - qty;
        IsProjectedNegative = projected < 0;
        string sign = isInbound ? "+" : "-";
        ProjectedQuantityDisplay = $"{CurrentAvailableQuantity} {sign} {qty} = {projected} unit(s)";
    }
}
