using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Inventory;

namespace MediCarePharmacy.ViewModels.Inventory;

public enum BatchDialogMode
{
    View,
    Edit
}

/// <summary>
/// ViewModel backing the Batch Details &amp; Permissible Edit modal dialog.
/// Protects received/available quantities, purchase price, and transaction-linked metadata.
/// </summary>
public sealed class BatchDetailsViewModel : BaseViewModel
{
    private readonly IMedicineBatchService _batchService;
    private readonly BatchDetailItem _detail;
    private readonly BatchDialogMode _mode;
    private readonly AsyncRelayCommand _saveCommand;

    private string _sellingPriceText;
    private bool _isActive;
    private DateTime? _manufactureDate;
    private DateTime? _expiryDate;

    private string _formError = string.Empty;
    private string _sellingPriceError = string.Empty;
    private string _datesError = string.Empty;

    public BatchDetailsViewModel(
        IMedicineBatchService batchService,
        BatchDetailItem detail,
        BatchDialogMode mode)
    {
        _batchService = batchService ?? throw new ArgumentNullException(nameof(batchService));
        _detail = detail ?? throw new ArgumentNullException(nameof(detail));
        _mode = mode;

        _sellingPriceText = detail.Batch.SellingPrice.ToString("F2", CultureInfo.InvariantCulture);
        _isActive = detail.Batch.IsActive;
        _manufactureDate = detail.Batch.ManufactureDate?.ToDateTime(TimeOnly.MinValue);
        _expiryDate = detail.Batch.ExpiryDate.ToDateTime(TimeOnly.MinValue);

        PageTitle = _mode == BatchDialogMode.Edit ? "Edit Batch Details" : "Batch Details";
        PageSubtitle = _mode == BatchDialogMode.Edit
            ? "Update current selling price (LKR), active status, or permissible unlinked dates. Quantities and acquisition cost are protected."
            : "Read-only batch traceability, pricing, expiry status, and stock availability.";

        _saveCommand = new AsyncRelayCommand(SaveAsync, () => IsEditable && !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public bool IsEditable => _mode == BatchDialogMode.Edit;

    public bool IsReadOnly => _mode == BatchDialogMode.View;

    public bool CanEditDates => IsEditable && _detail.CanEditDates;

    public bool ShowDateProtectionNotice => IsEditable && !_detail.CanEditDates;

    public string CancelButtonText => IsEditable ? "Cancel" : "Close";

    // Protected read-only batch metadata
    public string BatchNumber => _detail.Batch.BatchNumber;
    public string MedicineDisplay => _detail.Batch.MedicineDisplayName;
    public string SupplierDisplay => _detail.Batch.SupplierName;
    public string PurchaseReferenceDisplay => string.IsNullOrWhiteSpace(_detail.Batch.PurchaseNumber)
        ? "Opening / Unlinked Stock"
        : _detail.PurchaseDate.HasValue
            ? $"{_detail.Batch.PurchaseNumber} ({_detail.PurchaseDate.Value:yyyy-MM-dd})"
            : _detail.Batch.PurchaseNumber;
    public int ReceivedQuantity => _detail.Batch.ReceivedQuantity;
    public int AvailableQuantity => _detail.Batch.AvailableQuantity;
    public string PurchasePriceDisplay => $"LKR {_detail.Batch.PurchasePrice:N2}";
    public string StatusLabel => _detail.Batch.StatusLabel;
    public string StatusBadgeState => _detail.Batch.StatusBadgeState;
    public string DaysUntilExpiryDisplay => _detail.Batch.DaysUntilExpiry <= 0
        ? $"Expired {Math.Abs(_detail.Batch.DaysUntilExpiry)} day(s) ago"
        : $"{_detail.Batch.DaysUntilExpiry} day(s) remaining";
    public string AuditSummary =>
        $"Stock Movements: {_detail.StockMovementCount}  ·  Sales Referenced: {(_detail.HasSaleReferences ? "Yes" : "No")}  ·  Updated: {_detail.UpdatedAt:yyyy-MM-dd HH:mm}";

    public string SellingPriceText
    {
        get => _sellingPriceText;
        set
        {
            if (SetProperty(ref _sellingPriceText, value))
            {
                SellingPriceError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value))
            {
                FormError = string.Empty;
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
                DatesError = string.Empty;
                FormError = string.Empty;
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
                DatesError = string.Empty;
                FormError = string.Empty;
            }
        }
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

    public string SellingPriceError
    {
        get => _sellingPriceError;
        private set => SetProperty(ref _sellingPriceError, value);
    }

    public string DatesError
    {
        get => _datesError;
        private set => SetProperty(ref _datesError, value);
    }

    public ICommand SaveCommand => _saveCommand;

    private async Task SaveAsync()
    {
        if (!IsEditable)
        {
            return;
        }

        if (!TryValidate(out decimal parsedSellingPrice, out DateOnly? parsedManufactureDate, out DateOnly parsedExpiryDate))
        {
            return;
        }

        IsBusy = true;
        _saveCommand.RaiseCanExecuteChanged();
        FormError = string.Empty;

        try
        {
            bool datesChanged = CanEditDates &&
                (parsedManufactureDate != _detail.Batch.ManufactureDate || parsedExpiryDate != _detail.Batch.ExpiryDate);

            BatchEditRequest request = new(
                BatchId: _detail.Batch.BatchId,
                SellingPriceLkr: parsedSellingPrice,
                IsActive: IsActive,
                ManufactureDate: parsedManufactureDate,
                ExpiryDate: parsedExpiryDate,
                UpdateDates: datesChanged);

            await _batchService.UpdateBatchAsync(request);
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
            FormError = $"Unable to update batch: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _saveCommand.RaiseCanExecuteChanged();
        }
    }

    private bool TryValidate(out decimal sellingPrice, out DateOnly? mfgDate, out DateOnly expDate)
    {
        bool isValid = true;
        sellingPrice = 0m;
        mfgDate = _detail.Batch.ManufactureDate;
        expDate = _detail.Batch.ExpiryDate;

        if (!decimal.TryParse(SellingPriceText.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out sellingPrice)
            || sellingPrice < 0m
            || sellingPrice > MedicineBatchService.MaxSellingPriceLkr)
        {
            SellingPriceError = "Enter a valid non-negative LKR selling price (e.g., 25.00).";
            isValid = false;
        }

        if (CanEditDates)
        {
            if (!ExpiryDate.HasValue)
            {
                DatesError = "Expiry Date is required.";
                isValid = false;
            }
            else
            {
                expDate = DateOnly.FromDateTime(ExpiryDate.Value);
                mfgDate = ManufactureDate.HasValue ? DateOnly.FromDateTime(ManufactureDate.Value) : null;

                if (mfgDate.HasValue && expDate <= mfgDate.Value)
                {
                    DatesError = "Expiry Date must be strictly later than Manufacture Date.";
                    isValid = false;
                }
            }
        }

        if (!isValid)
        {
            FormError = "Please fix the highlighted validation errors before saving.";
        }

        return isValid;
    }
}
