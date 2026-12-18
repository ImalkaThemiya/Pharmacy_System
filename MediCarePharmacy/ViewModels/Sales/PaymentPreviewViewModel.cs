using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

public sealed record PaymentMethodOption(PaymentMethod Method, string DisplayName);

/// <summary>
/// ViewModel for the Prompt 03 POS Payment Preview modal dialog.
/// Displays final LKR payable totals, payment method selection, live cash tendered / change
/// preview calculations via <see cref="ISalesCalculationService"/>, and explicitly keeps final
/// checkout disabled until transactional sales persistence is implemented in Prompt 04.
/// </summary>
public sealed class PaymentPreviewViewModel : BaseViewModel
{
    private readonly ISalesCalculationService _calculationService;
    private readonly RelayCommand _completeSaleCommand;
    private readonly RelayCommand _closeCommand;

    private PaymentMethodOption _selectedPaymentMethod;
    private string _amountReceivedText;
    private string _referenceNumber = string.Empty;
    private decimal _changeAmountLkr;
    private string _paymentValidationError = string.Empty;
    private string _referenceValidationError = string.Empty;

    public PaymentPreviewViewModel(
        SaleTotalsCalculationResult totals,
        string customerDisplayName,
        ISalesCalculationService? calculationService = null)
    {
        Totals = totals ?? throw new ArgumentNullException(nameof(totals));
        _calculationService = calculationService ?? new SalesCalculationService();
        CustomerDisplayName = string.IsNullOrWhiteSpace(customerDisplayName) ? "Walk-In Customer" : customerDisplayName;

        PageTitle = "Payment Preview";
        PageSubtitle = "Preview settlement method and cash change calculation (LKR).";

        PaymentMethods =
        [
            new PaymentMethodOption(PaymentMethod.Cash, PaymentMethod.Cash.ToDisplayLabel()),
            new PaymentMethodOption(PaymentMethod.Card, PaymentMethod.Card.ToDisplayLabel()),
            new PaymentMethodOption(PaymentMethod.BankTransfer, PaymentMethod.BankTransfer.ToDisplayLabel()),
            new PaymentMethodOption(PaymentMethod.MobilePayment, PaymentMethod.MobilePayment.ToDisplayLabel())
        ];
        _selectedPaymentMethod = PaymentMethods[0];
        _amountReceivedText = totals.GrandTotalAmountLkr.ToString("0.00", CultureInfo.InvariantCulture);

        // Prompt 03 explicitly disables real payment recording / checkout until Prompt 04 implements ISaleService.
        _completeSaleCommand = new RelayCommand(_ => { }, _ => false);
        _closeCommand = new RelayCommand(_ => RequestClose?.Invoke(this, EventArgs.Empty));

        RecalculatePreview();
    }

    public event EventHandler? RequestClose;

    public SaleTotalsCalculationResult Totals { get; }

    public string CustomerDisplayName { get; }

    public IReadOnlyList<PaymentMethodOption> PaymentMethods { get; }

    public string LineSummaryDisplay => $"{Totals.MedicineLineCount} item(s) · {Totals.TotalUnits} unit(s) ({Totals.BatchSliceCount} FEFO batch slice(s))";
    public string SubtotalDisplay => SalesCalculationService.FormatCurrency(Totals.SubtotalAmountLkr);
    public string TotalDiscountsDisplay => SalesCalculationService.FormatCurrency(Totals.TotalDiscountsLkr);
    public string FinalAmountPayableDisplay => SalesCalculationService.FormatCurrency(Totals.GrandTotalAmountLkr);

    public bool IsCashSelected => SelectedPaymentMethod.Method == PaymentMethod.Cash;
    public bool IsNonCashSelected => !IsCashSelected;

    public PaymentMethodOption SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set
        {
            if (value is not null && SetProperty(ref _selectedPaymentMethod, value))
            {
                OnPropertyChanged(nameof(IsCashSelected));
                OnPropertyChanged(nameof(IsNonCashSelected));

                // Non-cash methods require exact settlement (zero change) per chk_payments_non_cash_change.
                if (!value.Method.AllowsChange())
                {
                    _amountReceivedText = Totals.GrandTotalAmountLkr.ToString("0.00", CultureInfo.InvariantCulture);
                    OnPropertyChanged(nameof(AmountReceivedText));
                }

                RecalculatePreview();
            }
        }
    }

    public string AmountReceivedText
    {
        get => _amountReceivedText;
        set
        {
            if (SetProperty(ref _amountReceivedText, value))
            {
                RecalculatePreview();
            }
        }
    }

    public string ReferenceNumber
    {
        get => _referenceNumber;
        set
        {
            if (SetProperty(ref _referenceNumber, value))
            {
                ValidateReference();
            }
        }
    }

    public decimal ChangeAmountLkr
    {
        get => _changeAmountLkr;
        private set
        {
            if (SetProperty(ref _changeAmountLkr, value))
            {
                OnPropertyChanged(nameof(ChangeAmountDisplay));
            }
        }
    }

    public string ChangeAmountDisplay => SalesCalculationService.FormatCurrency(ChangeAmountLkr);

    public string PaymentValidationError
    {
        get => _paymentValidationError;
        private set
        {
            if (SetProperty(ref _paymentValidationError, value))
            {
                OnPropertyChanged(nameof(HasPaymentValidationError));
                OnPropertyChanged(nameof(IsPaymentPreviewValid));
            }
        }
    }

    public bool HasPaymentValidationError => !string.IsNullOrWhiteSpace(PaymentValidationError);

    public string ReferenceValidationError
    {
        get => _referenceValidationError;
        private set
        {
            if (SetProperty(ref _referenceValidationError, value))
            {
                OnPropertyChanged(nameof(HasReferenceValidationError));
                OnPropertyChanged(nameof(IsPaymentPreviewValid));
            }
        }
    }

    public bool HasReferenceValidationError => !string.IsNullOrWhiteSpace(ReferenceValidationError);

    public bool IsPaymentPreviewValid => !HasPaymentValidationError && !HasReferenceValidationError;

    public bool IsFinalCheckoutAvailable => false;

    public string CheckoutUnavailableNotice =>
        "Payment preview only: final sale checkout, stock deduction, and payment recording are disabled until transactional checkout (Prompt 04) is implemented. No database or inventory changes will be made.";

    public ICommand CompleteSaleCommand => _completeSaleCommand;

    public ICommand CloseCommand => _closeCommand;

    private void RecalculatePreview()
    {
        if (!SalesCalculationService.TryParseDecimalInput(AmountReceivedText, out decimal parsedPaid, out bool isOverflow))
        {
            ChangeAmountLkr = 0m;
            PaymentValidationError = isOverflow
                ? $"Amount exceeds maximum supported value of {SalesCalculationService.FormatCurrency(Sale.MaxDecimalAmountLkr)}."
                : "Enter a valid numeric payment amount in LKR.";
            return;
        }

        try
        {
            decimal change = _calculationService.CalculatePaymentChange(
                SelectedPaymentMethod.Method,
                Totals.GrandTotalAmountLkr,
                parsedPaid);

            ChangeAmountLkr = change;
            PaymentValidationError = string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or OverflowException)
        {
            ChangeAmountLkr = 0m;
            PaymentValidationError = ex.Message;
        }
    }

    private void ValidateReference()
    {
        string? trimmed = Customer.NormalizeOptionalText(ReferenceNumber);
        if (trimmed is null)
        {
            ReferenceValidationError = string.Empty;
            return;
        }

        if (trimmed.Length > Payment.MaxReferenceNumberLength)
        {
            ReferenceValidationError = $"Reference number cannot exceed {Payment.MaxReferenceNumberLength} characters.";
            return;
        }

        if (SalesValidationHelper.LooksLikeRawCardNumber(trimmed))
        {
            ReferenceValidationError =
                "Do not enter full payment card numbers. Enter only a non-sensitive approval or receipt reference.";
            return;
        }

        ReferenceValidationError = string.Empty;
    }
}
