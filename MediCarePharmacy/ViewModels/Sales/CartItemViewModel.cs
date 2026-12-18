using System.Collections.ObjectModel;
using System.Globalization;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

/// <summary>
/// Read-only display item for a sellable active medicine shown in the POS left catalog panel.
/// </summary>
public sealed record PosCatalogMedicineItem(
    MedicineLookupItem Medicine,
    int LiveSellableQuantity,
    string PriceSummaryDisplay,
    decimal? EarliestBatchPrice)
{
    public uint MedicineId => Medicine.MedicineId;
    public string MedicineCode => Medicine.MedicineCode;
    public string DisplayTitle => $"{Medicine.BrandName} ({Medicine.GenericName})";
    public string DosageSummary => $"{Medicine.DosageStrength} · {Medicine.DosageForm} · {Medicine.UnitOfMeasure}";
    public string CategoryName => Medicine.CategoryName;
    public string? Barcode => Medicine.Barcode;
    public bool RequiresPrescription => Medicine.RequiresPrescription;
    public bool IsLowStock => LiveSellableQuantity <= Medicine.ReorderLevel;
    public string StockBadgeState => IsLowStock ? "Warning" : "Success";
    public string StockDisplay => $"{LiveSellableQuantity} {Medicine.UnitOfMeasure}";
}

/// <summary>
/// Read-only FEFO batch allocation slice preview row shown inside a POS cart item.
/// </summary>
public sealed record CartBatchSliceDisplay(
    uint BatchId,
    string BatchNumber,
    string ExpiryDateDisplay,
    int Quantity,
    decimal UnitSellingPriceLkr,
    string UnitPriceDisplay,
    decimal AllocatedDiscountLkr,
    decimal LineTotalLkr,
    string SummaryLine);

/// <summary>
/// Reusable observable ViewModel representing a merged medicine line in the POS shopping cart.
/// Reflects live non-mutating FEFO batch slices (potentially across multiple batches with distinct
/// selling prices), exact LKR discounts, and line totals computed via <see cref="ISalesCalculationService"/>.
/// </summary>
public sealed class CartItemViewModel : ObservableObject
{
    private readonly string _dateFormat;
    private readonly Action<CartItemViewModel>? _onDiscountInputChanged;

    private int _quantity;
    private int _maxSellableQuantity;
    private string _itemDiscountText = "0.00";
    private string _discountError = string.Empty;
    private bool _suppressDiscountNotification;
    private SaleLineCalculationResult _calculationResult;

    public CartItemViewModel(
        MedicineLookupItem medicine,
        SaleLineCalculationResult initialCalculation,
        int maxSellableQuantity,
        bool canEditDiscount,
        string? dateFormat = null,
        Action<CartItemViewModel>? onDiscountInputChanged = null)
    {
        Medicine = medicine ?? throw new ArgumentNullException(nameof(medicine));
        _calculationResult = initialCalculation ?? throw new ArgumentNullException(nameof(initialCalculation));
        _maxSellableQuantity = maxSellableQuantity;
        CanEditDiscount = canEditDiscount;
        _dateFormat = SupportedDateFormats.IsSupported(dateFormat) ? dateFormat! : SupportedDateFormats.IsoDate;
        _onDiscountInputChanged = onDiscountInputChanged;

        _quantity = initialCalculation.TotalQuantity;
        _itemDiscountText = initialCalculation.ItemDiscountAmountLkr.ToString("0.00", CultureInfo.InvariantCulture);

        BatchSlices = new ObservableCollection<CartBatchSliceDisplay>();
        RebuildSliceDisplay();
    }

    public MedicineLookupItem Medicine { get; }

    public uint MedicineId => Medicine.MedicineId;
    public string MedicineCode => Medicine.MedicineCode;
    public string DisplayTitle => $"{Medicine.BrandName} ({Medicine.GenericName})";
    public string DosageSummary => $"{Medicine.DosageStrength} · {Medicine.DosageForm}";
    public bool RequiresPrescription => Medicine.RequiresPrescription;
    public bool CanEditDiscount { get; }

    public ObservableCollection<CartBatchSliceDisplay> BatchSlices { get; }

    public SaleLineCalculationResult CalculationResult => _calculationResult;

    public int Quantity
    {
        get => _quantity;
        private set
        {
            if (SetProperty(ref _quantity, value))
            {
                OnPropertyChanged(nameof(CanIncrement));
                OnPropertyChanged(nameof(CanDecrement));
            }
        }
    }

    public int MaxSellableQuantity
    {
        get => _maxSellableQuantity;
        private set
        {
            if (SetProperty(ref _maxSellableQuantity, value))
            {
                OnPropertyChanged(nameof(CanIncrement));
                OnPropertyChanged(nameof(StockLimitHint));
            }
        }
    }

    public bool CanIncrement => Quantity < MaxSellableQuantity;
    public bool CanDecrement => Quantity > 1;
    public string StockLimitHint => $"Max sellable: {MaxSellableQuantity}";

    public string ItemDiscountText
    {
        get => _itemDiscountText;
        set
        {
            if (SetProperty(ref _itemDiscountText, value) && !_suppressDiscountNotification)
            {
                _onDiscountInputChanged?.Invoke(this);
            }
        }
    }

    public string DiscountError
    {
        get => _discountError;
        set
        {
            if (SetProperty(ref _discountError, value))
            {
                OnPropertyChanged(nameof(HasDiscountError));
            }
        }
    }

    public bool HasDiscountError => !string.IsNullOrWhiteSpace(DiscountError);

    public decimal GrossAmountLkr => _calculationResult.GrossAmountLkr;
    public decimal ItemDiscountAmountLkr => _calculationResult.ItemDiscountAmountLkr;
    public decimal NetLineTotalLkr => _calculationResult.NetLineTotalLkr;

    public string GrossAmountDisplay => SalesCalculationService.FormatCurrency(GrossAmountLkr);
    public string LineTotalDisplay => SalesCalculationService.FormatCurrency(NetLineTotalLkr);

    public string UnitPriceDisplay
    {
        get
        {
            if (_calculationResult.BatchSlices.Count == 0)
            {
                return "—";
            }

            decimal min = _calculationResult.BatchSlices.Min(s => s.UnitSellingPriceLkr);
            decimal max = _calculationResult.BatchSlices.Max(s => s.UnitSellingPriceLkr);
            return min == max
                ? SalesCalculationService.FormatCurrency(min)
                : $"{SalesCalculationService.FormatCurrency(min)} – {max:N2} (FEFO split)";
        }
    }

    public bool HasMultipleBatches => _calculationResult.BatchSlices.Count > 1;

    public string BatchAllocationSummary =>
        string.Join(" | ", BatchSlices.Select(s => s.SummaryLine));

    public void UpdateCalculation(SaleLineCalculationResult calculation, int liveSellableStock, bool syncDiscountText = false)
    {
        _calculationResult = calculation ?? throw new ArgumentNullException(nameof(calculation));
        Quantity = calculation.TotalQuantity;
        MaxSellableQuantity = liveSellableStock;

        if (syncDiscountText)
        {
            _suppressDiscountNotification = true;
            try
            {
                ItemDiscountText = calculation.ItemDiscountAmountLkr.ToString("0.00", CultureInfo.InvariantCulture);
            }
            finally
            {
                _suppressDiscountNotification = false;
            }
        }

        RebuildSliceDisplay();
        OnPropertyChanged(nameof(CalculationResult));
        OnPropertyChanged(nameof(GrossAmountLkr));
        OnPropertyChanged(nameof(ItemDiscountAmountLkr));
        OnPropertyChanged(nameof(NetLineTotalLkr));
        OnPropertyChanged(nameof(GrossAmountDisplay));
        OnPropertyChanged(nameof(LineTotalDisplay));
        OnPropertyChanged(nameof(UnitPriceDisplay));
        OnPropertyChanged(nameof(HasMultipleBatches));
        OnPropertyChanged(nameof(BatchAllocationSummary));
    }

    public SaleCartItemRequest ToCartRequest() =>
        new(MedicineId, Quantity, ItemDiscountAmountLkr);

    private void RebuildSliceDisplay()
    {
        BatchSlices.Clear();
        foreach (FefoPricedSliceResult slice in _calculationResult.BatchSlices)
        {
            string expText = slice.ExpiryDate.ToString(_dateFormat, CultureInfo.InvariantCulture);
            string priceText = SalesCalculationService.FormatCurrency(slice.UnitSellingPriceLkr);
            string summary = $"{slice.BatchNumber} (Exp {expText}): {slice.Quantity} × {priceText}";

            BatchSlices.Add(new CartBatchSliceDisplay(
                BatchId: slice.BatchId,
                BatchNumber: slice.BatchNumber,
                ExpiryDateDisplay: expText,
                Quantity: slice.Quantity,
                UnitSellingPriceLkr: slice.UnitSellingPriceLkr,
                UnitPriceDisplay: priceText,
                AllocatedDiscountLkr: slice.AllocatedDiscountLkr,
                LineTotalLkr: slice.LineTotalLkr,
                SummaryLine: summary));
        }
    }
}
