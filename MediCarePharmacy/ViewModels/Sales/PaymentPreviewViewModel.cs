using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

public sealed record PaymentMethodOption(PaymentMethod Method, string DisplayName);

/// <summary>
/// Observable row representing one payment settlement entry (single or split payment).
/// </summary>
public sealed class PaymentEntryRowViewModel : ObservableObject
{
    private readonly Action _onChanged;

    private PaymentMethodOption _selectedMethod;
    private string _amountDueText;
    private string _amountPaidText;
    private string _referenceNumber = string.Empty;
    private decimal _changeAmountLkr;
    private string _rowError = string.Empty;
    private bool _suppressCallbacks;

    public PaymentEntryRowViewModel(
        IReadOnlyList<PaymentMethodOption> methods,
        PaymentMethod initialMethod,
        decimal initialAmountDue,
        Action onChanged)
    {
        Methods = methods;
        _onChanged = onChanged;
        _selectedMethod = methods.First(m => m.Method == initialMethod);
        _amountDueText = initialAmountDue.ToString("0.00", CultureInfo.InvariantCulture);
        _amountPaidText = initialAmountDue.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<PaymentMethodOption> Methods { get; }

    public PaymentMethodOption SelectedMethod
    {
        get => _selectedMethod;
        set
        {
            if (value is not null && SetProperty(ref _selectedMethod, value))
            {
                OnPropertyChanged(nameof(IsCash));
                OnPropertyChanged(nameof(IsNonCash));
                if (!value.Method.AllowsChange())
                {
                    _suppressCallbacks = true;
                    try
                    {
                        _amountPaidText = _amountDueText;
                        OnPropertyChanged(nameof(AmountPaidText));
                    }
                    finally
                    {
                        _suppressCallbacks = false;
                    }
                }

                if (!_suppressCallbacks)
                {
                    _onChanged();
                }
            }
        }
    }

    public bool IsCash => SelectedMethod.Method == PaymentMethod.Cash;
    public bool IsNonCash => !IsCash;

    public string AmountDueText
    {
        get => _amountDueText;
        set
        {
            if (SetProperty(ref _amountDueText, value))
            {
                if (!SelectedMethod.Method.AllowsChange())
                {
                    _amountPaidText = value;
                    OnPropertyChanged(nameof(AmountPaidText));
                }

                if (!_suppressCallbacks)
                {
                    _onChanged();
                }
            }
        }
    }

    public string AmountPaidText
    {
        get => _amountPaidText;
        set
        {
            if (SetProperty(ref _amountPaidText, value) && !_suppressCallbacks)
            {
                _onChanged();
            }
        }
    }

    public string ReferenceNumber
    {
        get => _referenceNumber;
        set
        {
            if (SetProperty(ref _referenceNumber, value) && !_suppressCallbacks)
            {
                _onChanged();
            }
        }
    }

    public decimal ChangeAmountLkr
    {
        get => _changeAmountLkr;
        set
        {
            if (SetProperty(ref _changeAmountLkr, value))
            {
                OnPropertyChanged(nameof(ChangeDisplay));
            }
        }
    }

    public string ChangeDisplay => SalesCalculationService.FormatCurrency(ChangeAmountLkr);

    public string RowError
    {
        get => _rowError;
        set
        {
            if (SetProperty(ref _rowError, value))
            {
                OnPropertyChanged(nameof(HasRowError));
            }
        }
    }

    public bool HasRowError => !string.IsNullOrWhiteSpace(RowError);

    public void SetAmounts(decimal amountDue, decimal amountPaid)
    {
        _suppressCallbacks = true;
        try
        {
            _amountDueText = amountDue.ToString("0.00", CultureInfo.InvariantCulture);
            _amountPaidText = amountPaid.ToString("0.00", CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(AmountDueText));
            OnPropertyChanged(nameof(AmountPaidText));
        }
        finally
        {
            _suppressCallbacks = false;
        }
    }
}

/// <summary>
/// ViewModel for the POS Payment &amp; Checkout modal dialog.
/// Supports single and split payments across Cash, Card, Bank Transfer, and Mobile Payment,
/// exact LKR reconciliation, cash change calculation, card-PAN reference guard, live checkout
/// execution via <see cref="ISaleService"/>, double-submit protection, price-drift refresh handling,
/// and uncertain commit-outcome verification.
/// </summary>
public sealed class PaymentPreviewViewModel : BaseViewModel
{
    private readonly ISalesCalculationService _calculationService;
    private readonly ISaleService? _saleService;
    private readonly uint? _customerId;
    private readonly decimal _invoiceDiscountLkr;
    private readonly IReadOnlyList<SaleCartItemRequest> _cartItems;
    private readonly InvoiceNumberGenerator _invoiceNumberGenerator;

    private readonly RelayCommand _addSplitPaymentCommand;
    private readonly RelayCommand _removeSplitPaymentCommand;
    private readonly AsyncRelayCommand _completeSaleCommand;
    private readonly AsyncRelayCommand _verifySaleStatusCommand;
    private readonly RelayCommand _closeCommand;

    private string? _pendingInvoiceNumber;
    private string _notes = string.Empty;
    private decimal _totalAllocatedDueLkr;
    private decimal _totalAmountPaidLkr;
    private decimal _changeAmountLkr;
    private string _paymentValidationError = string.Empty;
    private string _referenceValidationError = string.Empty;
    private string _checkoutErrorMessage = string.Empty;
    private bool _hasUncertainCommitOutcome;

    public PaymentPreviewViewModel(
        SaleTotalsCalculationResult totals,
        string customerDisplayName,
        ISalesCalculationService? calculationService = null,
        ISaleService? saleService = null,
        uint? customerId = null,
        decimal invoiceDiscountLkr = 0m,
        IReadOnlyList<SaleCartItemRequest>? cartItems = null,
        InvoiceNumberGenerator? invoiceNumberGenerator = null)
    {
        Totals = totals ?? throw new ArgumentNullException(nameof(totals));
        _calculationService = calculationService ?? new SalesCalculationService();
        _saleService = saleService;
        _customerId = customerId;
        _invoiceDiscountLkr = invoiceDiscountLkr;
        _cartItems = cartItems ?? Array.Empty<SaleCartItemRequest>();
        _invoiceNumberGenerator = invoiceNumberGenerator ?? new InvoiceNumberGenerator();
        CustomerDisplayName = string.IsNullOrWhiteSpace(customerDisplayName) ? "Walk-In Customer" : customerDisplayName;

        IsFinalCheckoutAvailable = _saleService is not null && _cartItems.Count > 0;
        PageTitle = IsFinalCheckoutAvailable ? "Payment & Checkout" : "Payment Preview";
        PageSubtitle = IsFinalCheckoutAvailable
            ? "Record confirmed single or split payments (LKR). No external payment gateway is connected."
            : "Preview settlement method and cash change calculation (LKR).";

        PaymentMethods =
        [
            new PaymentMethodOption(PaymentMethod.Cash, PaymentMethod.Cash.ToDisplayLabel()),
            new PaymentMethodOption(PaymentMethod.Card, PaymentMethod.Card.ToDisplayLabel()),
            new PaymentMethodOption(PaymentMethod.BankTransfer, PaymentMethod.BankTransfer.ToDisplayLabel()),
            new PaymentMethodOption(PaymentMethod.MobilePayment, PaymentMethod.MobilePayment.ToDisplayLabel())
        ];

        PaymentRows = new ObservableCollection<PaymentEntryRowViewModel>();
        PaymentRows.Add(new PaymentEntryRowViewModel(PaymentMethods, PaymentMethod.Cash, totals.GrandTotalAmountLkr, RecalculateAll));

        _addSplitPaymentCommand = new RelayCommand(
            _ => AddSplitPaymentRow(),
            _ => !IsBusy && !HasUncertainCommitOutcome && PaymentRows.Count < 4);
        _removeSplitPaymentCommand = new RelayCommand(
            param => RemoveSplitPaymentRow(param as PaymentEntryRowViewModel),
            param => !IsBusy && !HasUncertainCommitOutcome && PaymentRows.Count > 1 && param is PaymentEntryRowViewModel);
        _completeSaleCommand = new AsyncRelayCommand(
            CompleteSaleAsync,
            () => IsFinalCheckoutAvailable && !IsBusy && !HasUncertainCommitOutcome && IsPaymentPreviewValid);
        _verifySaleStatusCommand = new AsyncRelayCommand(
            VerifyPendingSaleAsync,
            () => HasUncertainCommitOutcome && !IsBusy && _saleService is not null);
        _closeCommand = new RelayCommand(
            _ => RequestClose?.Invoke(this, EventArgs.Empty),
            _ => !IsBusy);

        RecalculateAll();
    }

    public event EventHandler? RequestClose;

    public SaleTotalsCalculationResult Totals { get; }
    public string CustomerDisplayName { get; }
    public IReadOnlyList<PaymentMethodOption> PaymentMethods { get; }
    public ObservableCollection<PaymentEntryRowViewModel> PaymentRows { get; }

    public SaleReceiptResult? CommittedReceipt { get; private set; }
    public bool RequiresCartRefresh { get; private set; }
    public bool IsFinalCheckoutAvailable { get; }
    public bool ShowCheckoutUnavailableNotice => !IsFinalCheckoutAvailable;

    public string PrimaryActionButtonText => IsFinalCheckoutAvailable
        ? "Confirm Payment & Complete Sale"
        : "Complete Sale (Available in Prompt 04)";

    public string StatusBadgeText => IsFinalCheckoutAvailable ? "Live Checkout" : "Preview Only";
    public string StatusBadgeState => IsFinalCheckoutAvailable ? "Success" : "Warning";

    public string CheckoutUnavailableNotice =>
        "Payment preview only: final sale checkout, stock deduction, and payment recording are disabled until transactional checkout (Prompt 04) is implemented. No database or inventory changes will be made.";

    public string LineSummaryDisplay => $"{Totals.MedicineLineCount} item(s) · {Totals.TotalUnits} unit(s) ({Totals.BatchSliceCount} FEFO batch slice(s))";
    public string SubtotalDisplay => SalesCalculationService.FormatCurrency(Totals.SubtotalAmountLkr);
    public string TotalDiscountsDisplay => SalesCalculationService.FormatCurrency(Totals.TotalDiscountsLkr);
    public string FinalAmountPayableDisplay => SalesCalculationService.FormatCurrency(Totals.GrandTotalAmountLkr);

    // Compatibility single-payment properties (bound to primary row #0 for single-payment UX & tests)
    public PaymentMethodOption SelectedPaymentMethod
    {
        get => PaymentRows[0].SelectedMethod;
        set
        {
            PaymentRows[0].SelectedMethod = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCashSelected));
            OnPropertyChanged(nameof(IsNonCashSelected));
            OnPropertyChanged(nameof(AmountReceivedText));
        }
    }

    public bool IsCashSelected => PaymentRows[0].IsCash;
    public bool IsNonCashSelected => PaymentRows[0].IsNonCash;

    public string AmountReceivedText
    {
        get => PaymentRows[0].AmountPaidText;
        set
        {
            PaymentRows[0].AmountPaidText = value;
            OnPropertyChanged();
        }
    }

    public string ReferenceNumber
    {
        get => PaymentRows[0].ReferenceNumber;
        set
        {
            PaymentRows[0].ReferenceNumber = value;
            OnPropertyChanged();
        }
    }

    public string Notes
    {
        get => _notes;
        set
        {
            if (SetProperty(ref _notes, value))
            {
                RecalculateAll();
            }
        }
    }

    public bool IsSplitPaymentMode => PaymentRows.Count > 1;
    public decimal RemainingToAllocateLkr => Totals.GrandTotalAmountLkr - _totalAllocatedDueLkr;
    public string RemainingToAllocateDisplay => SalesCalculationService.FormatCurrency(RemainingToAllocateLkr);
    public string TotalAllocatedDueDisplay => SalesCalculationService.FormatCurrency(_totalAllocatedDueLkr);
    public string TotalAmountPaidDisplay => SalesCalculationService.FormatCurrency(_totalAmountPaidLkr);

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
                RaiseCommandStates();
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
                RaiseCommandStates();
            }
        }
    }

    public bool HasReferenceValidationError => !string.IsNullOrWhiteSpace(ReferenceValidationError);

    public string CheckoutErrorMessage
    {
        get => _checkoutErrorMessage;
        private set
        {
            if (SetProperty(ref _checkoutErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasCheckoutErrorMessage));
            }
        }
    }

    public bool HasCheckoutErrorMessage => !string.IsNullOrWhiteSpace(CheckoutErrorMessage);

    public bool HasUncertainCommitOutcome
    {
        get => _hasUncertainCommitOutcome;
        private set
        {
            if (SetProperty(ref _hasUncertainCommitOutcome, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public bool IsPaymentPreviewValid =>
        !HasPaymentValidationError
        && !HasReferenceValidationError
        && !PaymentRows.Any(r => r.HasRowError);

    public ICommand AddSplitPaymentCommand => _addSplitPaymentCommand;
    public ICommand RemoveSplitPaymentCommand => _removeSplitPaymentCommand;
    public ICommand CompleteSaleCommand => _completeSaleCommand;
    public ICommand VerifySaleStatusCommand => _verifySaleStatusCommand;
    public ICommand CloseCommand => _closeCommand;

    public void AddSplitPaymentRow()
    {
        if (PaymentRows.Count >= 4)
        {
            return;
        }

        decimal remaining = Math.Max(0m, RemainingToAllocateLkr);
        PaymentMethod defaultMethod = PaymentRows.Any(r => r.SelectedMethod.Method == PaymentMethod.Card)
            ? PaymentMethod.Cash
            : PaymentMethod.Card;

        PaymentRows.Add(new PaymentEntryRowViewModel(PaymentMethods, defaultMethod, remaining, RecalculateAll));
        OnPropertyChanged(nameof(IsSplitPaymentMode));
        RecalculateAll();
    }

    public void RemoveSplitPaymentRow(PaymentEntryRowViewModel? row)
    {
        if (row is null || PaymentRows.Count <= 1)
        {
            return;
        }

        PaymentRows.Remove(row);
        if (PaymentRows.Count == 1)
        {
            PaymentRows[0].SetAmounts(Totals.GrandTotalAmountLkr, Totals.GrandTotalAmountLkr);
        }

        OnPropertyChanged(nameof(IsSplitPaymentMode));
        RecalculateAll();
    }

    public async Task<bool> CompleteSaleAsync()
    {
        if (!IsFinalCheckoutAvailable || _saleService is null || IsBusy || HasUncertainCommitOutcome)
        {
            return false;
        }

        RecalculateAll();
        if (!IsPaymentPreviewValid || !TryBuildPaymentRequests(out List<PaymentSettlementRequest> payments))
        {
            return false;
        }

        _pendingInvoiceNumber ??= _invoiceNumberGenerator.Generate();
        CheckoutErrorMessage = string.Empty;

        SaleCreateRequest request = new(
            CustomerId: _customerId,
            InvoiceDiscountAmount: _invoiceDiscountLkr,
            Notes: Customer.NormalizeOptionalText(Notes),
            Items: _cartItems,
            Payments: payments,
            InvoiceNumber: _pendingInvoiceNumber,
            ExpectedTotalAmountLkr: Totals.GrandTotalAmountLkr);

        try
        {
            SetBusy(true);
            CommittedReceipt = await _saleService.ProcessSaleAsync(request);
            RequestClose?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (SaleCommitOutcomeUncertainException ex)
        {
            _pendingInvoiceNumber = ex.InvoiceNumber;
            HasUncertainCommitOutcome = true;
            CheckoutErrorMessage = ex.Message;
            return false;
        }
        catch (SalePriceOrAllocationChangedException ex)
        {
            // Stock or batch selling price changed concurrently — release pending invoice & instruct POS to refresh cart
            _pendingInvoiceNumber = null;
            RequiresCartRefresh = true;
            CheckoutErrorMessage = ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            // Failed cleanly before commit — safe to release pending invoice number & preserve dialog inputs
            _pendingInvoiceNumber = null;
            CheckoutErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task<bool> VerifyPendingSaleAsync()
    {
        if (_saleService is null || string.IsNullOrWhiteSpace(_pendingInvoiceNumber) || IsBusy)
        {
            return false;
        }

        try
        {
            SetBusy(true);
            SaleReceiptResult? verified = await _saleService.VerifySubmittedSaleAsync(_pendingInvoiceNumber);
            if (verified is not null)
            {
                CommittedReceipt = verified;
                HasUncertainCommitOutcome = false;
                CheckoutErrorMessage = string.Empty;
                RequestClose?.Invoke(this, EventArgs.Empty);
                return true;
            }

            // Confirmed NOT persisted -> unlock dialog so operator can retry cleanly
            HasUncertainCommitOutcome = false;
            CheckoutErrorMessage = $"Verified that invoice '{_pendingInvoiceNumber}' was NOT saved. You may safely retry checkout.";
            return false;
        }
        catch (Exception ex)
        {
            CheckoutErrorMessage = $"Verification could not complete ({ex.Message}). Please retry verification once MySQL connectivity is restored.";
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void RecalculateAll()
    {
        decimal allocatedDue = 0m;
        decimal totalPaid = 0m;
        decimal totalChange = 0m;
        string refError = string.Empty;
        string payError = string.Empty;

        for (int i = 0; i < PaymentRows.Count; i++)
        {
            PaymentEntryRowViewModel row = PaymentRows[i];
            row.RowError = string.Empty;

            if (!SalesCalculationService.TryParseDecimalInput(row.AmountDueText, out decimal due, out bool dueOverflow))
            {
                row.ChangeAmountLkr = 0m;
                row.RowError = dueOverflow ? "Amount due exceeds DECIMAL(12,2)." : "Enter a valid amount due.";
                payError = row.RowError;
                continue;
            }

            if (!SalesCalculationService.TryParseDecimalInput(row.AmountPaidText, out decimal paid, out bool paidOverflow))
            {
                row.ChangeAmountLkr = 0m;
                row.RowError = paidOverflow ? "Amount received exceeds DECIMAL(12,2)." : "Enter a valid payment amount.";
                payError = row.RowError;
                continue;
            }

            if (PaymentRows.Count > 1 && due <= 0m)
            {
                row.ChangeAmountLkr = 0m;
                row.RowError = "Each split payment must allocate an amount due greater than LKR 0.00.";
                payError = row.RowError;
                continue;
            }

            try
            {
                decimal change = _calculationService.CalculatePaymentChange(row.SelectedMethod.Method, due, paid);
                row.ChangeAmountLkr = change;
                allocatedDue += decimal.Round(due, 2, SalesCalculationService.RoundingPolicy);
                totalPaid += decimal.Round(paid, 2, SalesCalculationService.RoundingPolicy);
                totalChange += change;
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or OverflowException)
            {
                row.ChangeAmountLkr = 0m;
                row.RowError = ex.Message;
                payError = ex.Message;
            }

            string? trimmedRef = Customer.NormalizeOptionalText(row.ReferenceNumber);
            if (trimmedRef is not null)
            {
                if (trimmedRef.Length > Payment.MaxReferenceNumberLength)
                {
                    refError = $"Reference number cannot exceed {Payment.MaxReferenceNumberLength} characters.";
                }
                else if (SalesValidationHelper.LooksLikeRawCardNumber(trimmedRef))
                {
                    refError = "Do not enter full payment card numbers. Enter only a non-sensitive approval or receipt reference.";
                }
            }
        }

        if (string.IsNullOrEmpty(payError) && allocatedDue != Totals.GrandTotalAmountLkr)
        {
            payError = $"Allocated payment amounts ({SalesCalculationService.FormatCurrency(allocatedDue)}) must equal the final payable amount ({FinalAmountPayableDisplay}).";
        }

        SalesValidationResult notesValidation = SalesValidationHelper.ValidateSaleNotes(Notes);
        if (string.IsNullOrEmpty(payError) && !notesValidation.IsValid)
        {
            payError = notesValidation.ErrorSummary;
        }

        _totalAllocatedDueLkr = allocatedDue;
        _totalAmountPaidLkr = totalPaid;
        ChangeAmountLkr = totalChange;
        PaymentValidationError = payError;
        ReferenceValidationError = refError;

        OnPropertyChanged(nameof(RemainingToAllocateLkr));
        OnPropertyChanged(nameof(RemainingToAllocateDisplay));
        OnPropertyChanged(nameof(TotalAllocatedDueDisplay));
        OnPropertyChanged(nameof(TotalAmountPaidDisplay));
        OnPropertyChanged(nameof(IsPaymentPreviewValid));
        RaiseCommandStates();
    }

    private bool TryBuildPaymentRequests(out List<PaymentSettlementRequest> requests)
    {
        requests = new List<PaymentSettlementRequest>(PaymentRows.Count);
        foreach (PaymentEntryRowViewModel row in PaymentRows)
        {
            if (!SalesCalculationService.TryParseDecimalInput(row.AmountDueText, out decimal due, out _)
                || !SalesCalculationService.TryParseDecimalInput(row.AmountPaidText, out decimal paid, out _))
            {
                return false;
            }

            requests.Add(new PaymentSettlementRequest(
                PaymentMethod: row.SelectedMethod.Method,
                AmountDue: decimal.Round(due, 2, SalesCalculationService.RoundingPolicy),
                AmountPaid: decimal.Round(paid, 2, SalesCalculationService.RoundingPolicy),
                ReferenceNumber: Customer.NormalizeOptionalText(row.ReferenceNumber)));
        }

        return true;
    }

    private void SetBusy(bool busy)
    {
        IsBusy = busy;
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        _addSplitPaymentCommand.RaiseCanExecuteChanged();
        _removeSplitPaymentCommand.RaiseCanExecuteChanged();
        _completeSaleCommand.RaiseCanExecuteChanged();
        _verifySaleStatusCommand.RaiseCanExecuteChanged();
        _closeCommand.RaiseCanExecuteChanged();
    }
}
