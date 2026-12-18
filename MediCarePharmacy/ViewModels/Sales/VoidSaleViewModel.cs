using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;

namespace MediCarePharmacy.ViewModels.Sales;

/// <summary>
/// ViewModel for the Administrator-only Full-Sale Void modal dialog
/// (<see cref="MediCarePharmacy.Views.Sales.Dialogs.VoidSaleDialog"/>).
/// Enforces mandatory void reason, explicit manual/POS refund confirmation,
/// policy-gated stock return controls, and double-submit prevention.
/// </summary>
public sealed class VoidSaleViewModel : BaseViewModel
{
    private readonly ISaleService _saleService;
    private readonly ISaleVoidReturnPolicy _voidReturnPolicy;
    private readonly AsyncRelayCommand _confirmVoidCommand;

    private string _reason = string.Empty;
    private bool _refundConfirmed;
    private bool _restoreVerifiedStockToInventory;
    private string _errorMessage = string.Empty;
    private bool _voidCompleted;

    public VoidSaleViewModel(
        SaleDetailsDto sale,
        ISaleService saleService,
        ISaleVoidReturnPolicy? voidReturnPolicy = null,
        string? dateFormat = null)
    {
        Sale = sale ?? throw new ArgumentNullException(nameof(sale));
        _saleService = saleService ?? throw new ArgumentNullException(nameof(saleService));
        _voidReturnPolicy = voidReturnPolicy ?? new DefaultSupervisedSaleVoidReturnPolicy();

        string fmt = string.IsNullOrWhiteSpace(dateFormat) ? "yyyy-MM-dd" : dateFormat;

        PageTitle = $"Void Completed Sale — {sale.InvoiceNumber}";
        PageSubtitle = "Administrator-only full-sale void. Original sales and payment records are preserved for audit.";

        InvoiceNumber = sale.InvoiceNumber;
        SaleDateDisplay = FormatDateTime(sale.SaleDate, fmt);
        CustomerDisplayName = string.IsNullOrWhiteSpace(sale.CustomerName) ? "Walk-In Customer" : sale.CustomerName;
        CashierDisplayName = string.IsNullOrWhiteSpace(sale.CashierFullName)
            ? sale.CashierUsername
            : $"{sale.CashierFullName} ({sale.CashierUsername})";
        GrandTotalDisplay = SalesCalculationService.FormatCurrency(sale.TotalAmountLkr);
        ItemsSummaryDisplay = $"{sale.Items.Count} batch line(s) · {sale.Items.Sum(i => i.Quantity)} unit(s)";
        PaymentsSummaryDisplay = sale.Payments.Count == 0
            ? "No payment records"
            : string.Join(", ", sale.Payments.Select(p => $"{p.PaymentMethod.ToDisplayLabel()} ({SalesCalculationService.FormatCurrency(p.AmountDueLkr)})"));

        CanRestoreStockToInventory = _voidReturnPolicy.IsStockReturnPolicyApproved;
        StockReturnPolicyNotice = CanRestoreStockToInventory
            ? "Physical stock return is enabled under the active return policy. Only unexpired, physically inspected unopened batches will be restored via RETURN_IN."
            : DefaultSupervisedSaleVoidReturnPolicy.StockReturnBlockedMessage;

        _confirmVoidCommand = new AsyncRelayCommand(ExecuteConfirmVoidAsync, () => CanConfirmVoid);
    }

    public event EventHandler<bool>? RequestClose;

    public SaleDetailsDto Sale { get; }
    public string InvoiceNumber { get; }
    public string SaleDateDisplay { get; }
    public string CustomerDisplayName { get; }
    public string CashierDisplayName { get; }
    public string GrandTotalDisplay { get; }
    public string ItemsSummaryDisplay { get; }
    public string PaymentsSummaryDisplay { get; }

    public bool CanRestoreStockToInventory { get; }
    public bool IsStockReturnPolicyBlocked => !CanRestoreStockToInventory;
    public string StockReturnPolicyNotice { get; }

    public string RefundDisclosureText =>
        "Recording this void marks associated payments as REFUNDED in MediCarePharmacy for accounting and audit. " +
        "This application does NOT automatically transfer or reverse funds through an external card/bank/mobile payment provider — " +
        "confirm below only after completing the actual refund to the customer.";

    public string Reason
    {
        get => _reason;
        set
        {
            if (SetProperty(ref _reason, value ?? string.Empty))
            {
                ErrorMessage = string.Empty;
                OnPropertyChanged(nameof(ReasonValidationMessage));
                OnPropertyChanged(nameof(HasReasonValidationMessage));
                OnPropertyChanged(nameof(ReasonCharacterCountDisplay));
                RaiseCanConfirmChanged();
            }
        }
    }

    public string ReasonCharacterCountDisplay => $"{(Reason?.Trim().Length ?? 0)} / 255 characters";

    public string ReasonValidationMessage
    {
        get
        {
            string trimmed = Reason?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                return "A mandatory void reason is required.";
            }

            if (trimmed.Length > 255)
            {
                return "Void reason cannot exceed 255 characters.";
            }

            return string.Empty;
        }
    }

    public bool HasReasonValidationMessage => !string.IsNullOrWhiteSpace(ReasonValidationMessage);

    public bool RefundConfirmed
    {
        get => _refundConfirmed;
        set
        {
            if (SetProperty(ref _refundConfirmed, value))
            {
                ErrorMessage = string.Empty;
                RaiseCanConfirmChanged();
            }
        }
    }

    public bool RestoreVerifiedStockToInventory
    {
        get => _restoreVerifiedStockToInventory;
        set
        {
            bool effective = CanRestoreStockToInventory && value;
            if (SetProperty(ref _restoreVerifiedStockToInventory, effective))
            {
                ErrorMessage = string.Empty;
            }
        }
    }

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

    public bool VoidCompleted
    {
        get => _voidCompleted;
        private set => SetProperty(ref _voidCompleted, value);
    }

    public bool CanConfirmVoid =>
        !IsBusy
        && !VoidCompleted
        && Sale.Status == SaleStatus.Completed
        && !HasReasonValidationMessage
        && RefundConfirmed;

    public ICommand ConfirmVoidCommand => _confirmVoidCommand;

    public async Task<bool> ExecuteConfirmVoidAsync()
    {
        if (!CanConfirmVoid)
        {
            return false;
        }

        try
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            RaiseCanConfirmChanged();

            SaleVoidRequest request = new(
                SaleId: Sale.SaleId,
                Reason: Reason.Trim(),
                RestoreVerifiedStockToInventory: CanRestoreStockToInventory && RestoreVerifiedStockToInventory,
                RefundConfirmed: RefundConfirmed);

            await _saleService.VoidSaleAsync(request);

            VoidCompleted = true;
            RequestClose?.Invoke(this, true);
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
            RaiseCanConfirmChanged();
        }
    }

    private void RaiseCanConfirmChanged()
    {
        OnPropertyChanged(nameof(CanConfirmVoid));
        _confirmVoidCommand.RaiseCanExecuteChanged();
    }

    private static string FormatDateTime(DateTime dt, string dateFormat)
    {
        try
        {
            return dt.ToString($"{dateFormat} HH:mm", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
