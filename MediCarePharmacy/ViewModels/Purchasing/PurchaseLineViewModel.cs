using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Purchasing;

namespace MediCarePharmacy.ViewModels.Purchasing;

/// <summary>
/// Observable draft purchase line item bound to the Purchase Items DataGrid.
/// Keeps <see cref="LineTotal"/> strictly synchronized with <see cref="Quantity"/>
/// and normalized <see cref="UnitPurchasePrice"/> via <see cref="PurchaseCalculationService"/>.
/// </summary>
public sealed class PurchaseLineViewModel : ObservableObject
{
    private readonly string _dateFormat;
    private MedicineLookupItem _medicine;
    private string _batchNumber;
    private DateOnly? _manufactureDate;
    private DateOnly _expiryDate;
    private int _quantity;
    private decimal _unitPurchasePrice;
    private decimal _unitSellingPrice;
    private decimal _lineTotal;

    public PurchaseLineViewModel(
        MedicineLookupItem medicine,
        string batchNumber,
        DateOnly? manufactureDate,
        DateOnly expiryDate,
        int quantity,
        decimal unitPurchasePrice,
        decimal unitSellingPrice,
        PurchaseCalculationService calculationService,
        string? dateFormat = null)
    {
        ArgumentNullException.ThrowIfNull(medicine);
        ArgumentNullException.ThrowIfNull(calculationService);

        LineKey = Guid.NewGuid();
        _dateFormat = SupportedDateFormats.IsSupported(dateFormat)
            ? dateFormat!.Trim()
            : SupportedDateFormats.IsoDate;

        _medicine = medicine;
        _batchNumber = batchNumber.Trim();
        _manufactureDate = manufactureDate;
        _expiryDate = expiryDate;
        _quantity = quantity;

        PurchaseLineCalculationResult calc = calculationService.CalculateLine(
            quantity,
            unitPurchasePrice,
            unitSellingPrice);

        _unitPurchasePrice = calc.NormalizedUnitPurchasePriceLkr;
        _unitSellingPrice = calc.NormalizedUnitSellingPriceLkr;
        _lineTotal = calc.LineTotalLkr;
    }

    public Guid LineKey { get; }

    public MedicineLookupItem Medicine => _medicine;

    public uint MedicineId => _medicine.MedicineId;

    public string MedicineCode => _medicine.MedicineCode;

    public string MedicineName =>
        string.IsNullOrWhiteSpace(_medicine.DosageStrength)
            ? $"{_medicine.BrandName} ({_medicine.GenericName})"
            : $"{_medicine.BrandName} ({_medicine.GenericName} {_medicine.DosageStrength})";

    public string GenericName => _medicine.GenericName;

    public string BrandName => _medicine.BrandName;

    public string DosageStrength => _medicine.DosageStrength;

    public string UnitOfMeasure => _medicine.UnitOfMeasure;

    public string BatchNumber => _batchNumber;

    public DateOnly? ManufactureDate => _manufactureDate;

    public DateOnly ExpiryDate => _expiryDate;

    public int Quantity => _quantity;

    public decimal UnitPurchasePrice => _unitPurchasePrice;

    public decimal UnitSellingPrice => _unitSellingPrice;

    public decimal LineTotal => _lineTotal;

    public string ManufactureDateDisplay => _manufactureDate.HasValue
        ? _manufactureDate.Value.ToString(_dateFormat)
        : "—";

    public string ExpiryDateDisplay => _expiryDate.ToString(_dateFormat);

    public string UnitPurchasePriceDisplay => PurchaseCalculationService.FormatCurrency(_unitPurchasePrice);

    public string UnitSellingPriceDisplay => PurchaseCalculationService.FormatCurrency(_unitSellingPrice);

    public string LineTotalDisplay => PurchaseCalculationService.FormatCurrency(_lineTotal);

    public bool IsSellingBelowPurchasePrice => _unitSellingPrice < _unitPurchasePrice;

    public void UpdateFromValidated(
        MedicineLookupItem medicine,
        PurchaseLineRequest validatedLine,
        PurchaseCalculationService calculationService)
    {
        ArgumentNullException.ThrowIfNull(medicine);
        ArgumentNullException.ThrowIfNull(validatedLine);
        ArgumentNullException.ThrowIfNull(calculationService);

        PurchaseLineCalculationResult calc = calculationService.CalculateLine(
            validatedLine.Quantity,
            validatedLine.UnitPurchasePrice,
            validatedLine.UnitSellingPrice);

        _medicine = medicine;
        _batchNumber = validatedLine.BatchNumber.Trim();
        _manufactureDate = validatedLine.ManufactureDate;
        _expiryDate = validatedLine.ExpiryDate;
        _quantity = validatedLine.Quantity;
        _unitPurchasePrice = calc.NormalizedUnitPurchasePriceLkr;
        _unitSellingPrice = calc.NormalizedUnitSellingPriceLkr;
        _lineTotal = calc.LineTotalLkr;

        OnPropertyChanged(nameof(Medicine));
        OnPropertyChanged(nameof(MedicineId));
        OnPropertyChanged(nameof(MedicineCode));
        OnPropertyChanged(nameof(MedicineName));
        OnPropertyChanged(nameof(GenericName));
        OnPropertyChanged(nameof(BrandName));
        OnPropertyChanged(nameof(DosageStrength));
        OnPropertyChanged(nameof(UnitOfMeasure));
        OnPropertyChanged(nameof(BatchNumber));
        OnPropertyChanged(nameof(ManufactureDate));
        OnPropertyChanged(nameof(ExpiryDate));
        OnPropertyChanged(nameof(Quantity));
        OnPropertyChanged(nameof(UnitPurchasePrice));
        OnPropertyChanged(nameof(UnitSellingPrice));
        OnPropertyChanged(nameof(LineTotal));
        OnPropertyChanged(nameof(ManufactureDateDisplay));
        OnPropertyChanged(nameof(ExpiryDateDisplay));
        OnPropertyChanged(nameof(UnitPurchasePriceDisplay));
        OnPropertyChanged(nameof(UnitSellingPriceDisplay));
        OnPropertyChanged(nameof(LineTotalDisplay));
        OnPropertyChanged(nameof(IsSellingBelowPurchasePrice));
    }

    public PurchaseLineRequest ToLineRequest() => new(
        MedicineId: MedicineId,
        BatchNumber: BatchNumber,
        ManufactureDate: ManufactureDate,
        ExpiryDate: ExpiryDate,
        Quantity: Quantity,
        UnitPurchasePrice: UnitPurchasePrice,
        UnitSellingPrice: UnitSellingPrice);

    public PurchaseLineDuplicateKey ToDuplicateKey() => new(
        LineKey: LineKey,
        MedicineId: MedicineId,
        BatchNumber: BatchNumber);
}
