using MediCarePharmacy.Models.Purchasing;

namespace MediCarePharmacy.Services.Purchasing;

/// <summary>
/// Reusable, WPF-independent validation service for supplier purchase headers,
/// purchase line items, duplicate draft batch checks, and LKR total/discount bounds.
/// Designed to be shared by <c>PurchaseEntryViewModel</c> (Prompt 03) and authoritative
/// persistence validation in <c>PurchaseService</c> (Prompt 04).
/// </summary>
public sealed class PurchaseValidationService
{
    public const string DuplicateLineErrorMessage =
        "This medicine and batch combination has already been added to the purchase.";

    public static class Fields
    {
        public const string Supplier = "Supplier";
        public const string PurchaseDate = "PurchaseDate";
        public const string SupplierInvoiceNumber = "SupplierInvoiceNumber";
        public const string Notes = "Notes";
        public const string Medicine = "Medicine";
        public const string BatchNumber = "BatchNumber";
        public const string ManufactureDate = "ManufactureDate";
        public const string ExpiryDate = "ExpiryDate";
        public const string Quantity = "Quantity";
        public const string UnitPurchasePrice = "UnitPurchasePrice";
        public const string UnitSellingPrice = "UnitSellingPrice";
        public const string Items = "Items";
        public const string DiscountAmount = "DiscountAmount";
        public const string Totals = "Totals";
    }

    private readonly PurchaseCalculationService _calculationService;

    public PurchaseValidationService(PurchaseCalculationService? calculationService = null)
    {
        _calculationService = calculationService ?? new PurchaseCalculationService();
    }

    /// <summary>
    /// Validates a single purchase line draft and returns normalized values when valid.
    /// </summary>
    public PurchaseValidationResult ValidateLine(
        PurchaseLineValidationInput input,
        out PurchaseLineRequest? normalizedLine,
        out PurchaseLineCalculationResult? calculationResult,
        IEnumerable<PurchaseLineDuplicateKey>? existingLines = null,
        Guid? editingLineKey = null,
        DateOnly? currentDate = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);
        List<string> warnings = new();
        normalizedLine = null;
        calculationResult = null;

        DateOnly today = currentDate ?? DateOnly.FromDateTime(DateTime.Today);

        // 1. Medicine
        if (!input.MedicineId.HasValue || input.MedicineId.Value == 0)
        {
            errors[Fields.Medicine] = "Select an active medicine from the lookup list.";
        }

        // 2. Batch Number
        string batchNumber = input.BatchNumber?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(batchNumber))
        {
            errors[Fields.BatchNumber] = "Batch number is required.";
        }
        else if (batchNumber.Length > PurchaseItem.MaxBatchNumberLength)
        {
            errors[Fields.BatchNumber] =
                $"Batch number must not exceed {PurchaseItem.MaxBatchNumberLength} characters.";
        }

        // 3. Expiry Date & Manufacture Date
        if (!input.ExpiryDate.HasValue)
        {
            errors[Fields.ExpiryDate] = "Expiry date is required.";
        }
        else
        {
            if (input.ExpiryDate.Value <= today)
            {
                errors[Fields.ExpiryDate] =
                    "Expiry date must be later than today. Expired medicine batches cannot be received.";
            }

            if (input.ManufactureDate.HasValue && input.ExpiryDate.Value <= input.ManufactureDate.Value)
            {
                errors[Fields.ManufactureDate] =
                    "Manufacture date must be earlier than the expiry date.";
                if (!errors.ContainsKey(Fields.ExpiryDate))
                {
                    errors[Fields.ExpiryDate] =
                        "Expiry date must be later than the manufacture date.";
                }
            }
        }

        // 4. Quantity
        int parsedQuantity = 0;
        if (string.IsNullOrWhiteSpace(input.QuantityText))
        {
            errors[Fields.Quantity] = "Quantity is required.";
        }
        else if (!PurchaseCalculationService.TryParsePositiveInt(
            input.QuantityText,
            out parsedQuantity,
            out bool qtyOverflow,
            out bool qtyFractional))
        {
            if (qtyFractional)
            {
                errors[Fields.Quantity] = "Quantity must be a whole number (fractional values are not allowed).";
            }
            else if (qtyOverflow)
            {
                errors[Fields.Quantity] =
                    $"Quantity exceeds the maximum supported whole number ({int.MaxValue:N0}).";
            }
            else
            {
                errors[Fields.Quantity] = "Enter a valid positive whole number for quantity.";
            }
        }
        else if (parsedQuantity <= 0)
        {
            errors[Fields.Quantity] = "Quantity must be greater than zero.";
        }

        // 5. Unit Purchase Price
        decimal normalizedPurchasePrice = 0m;
        bool purchasePriceValid = false;
        if (string.IsNullOrWhiteSpace(input.UnitPurchasePriceText))
        {
            errors[Fields.UnitPurchasePrice] = "Unit purchase price is required.";
        }
        else if (!PurchaseCalculationService.TryParseDecimalInput(
            input.UnitPurchasePriceText,
            out decimal rawPurchasePrice,
            out bool purchaseOverflow))
        {
            errors[Fields.UnitPurchasePrice] = purchaseOverflow
                ? $"Unit purchase price exceeds the maximum supported value of {PurchaseCalculationService.FormatCurrency(PurchaseCalculationService.MaxDecimalAmountLkr)}."
                : "Enter a valid decimal amount for unit purchase price.";
        }
        else if (rawPurchasePrice < 0m)
        {
            errors[Fields.UnitPurchasePrice] = "Unit purchase price cannot be negative.";
        }
        else
        {
            try
            {
                normalizedPurchasePrice = _calculationService.NormalizeMoney(rawPurchasePrice);
                purchasePriceValid = true;
            }
            catch (OverflowException ex)
            {
                errors[Fields.UnitPurchasePrice] = ex.Message;
            }
        }

        // 6. Unit Selling Price
        decimal normalizedSellingPrice = 0m;
        bool sellingPriceValid = false;
        if (string.IsNullOrWhiteSpace(input.UnitSellingPriceText))
        {
            errors[Fields.UnitSellingPrice] = "Unit selling price is required.";
        }
        else if (!PurchaseCalculationService.TryParseDecimalInput(
            input.UnitSellingPriceText,
            out decimal rawSellingPrice,
            out bool sellingOverflow))
        {
            errors[Fields.UnitSellingPrice] = sellingOverflow
                ? $"Unit selling price exceeds the maximum supported value of {PurchaseCalculationService.FormatCurrency(PurchaseCalculationService.MaxDecimalAmountLkr)}."
                : "Enter a valid decimal amount for unit selling price.";
        }
        else if (rawSellingPrice < 0m)
        {
            errors[Fields.UnitSellingPrice] = "Unit selling price cannot be negative.";
        }
        else
        {
            try
            {
                normalizedSellingPrice = _calculationService.NormalizeMoney(rawSellingPrice);
                sellingPriceValid = true;
            }
            catch (OverflowException ex)
            {
                errors[Fields.UnitSellingPrice] = ex.Message;
            }
        }

        // Non-blocking margin warning when selling price is lower than purchase price
        if (purchasePriceValid && sellingPriceValid && normalizedSellingPrice < normalizedPurchasePrice)
        {
            warnings.Add(
                $"Unit selling price ({PurchaseCalculationService.FormatCurrency(normalizedSellingPrice)}) is lower than unit purchase price ({PurchaseCalculationService.FormatCurrency(normalizedPurchasePrice)}).");
        }

        // 7. Line total overflow check
        if (parsedQuantity > 0 && purchasePriceValid && sellingPriceValid)
        {
            try
            {
                calculationResult = _calculationService.CalculateLine(
                    parsedQuantity,
                    normalizedPurchasePrice,
                    normalizedSellingPrice);
            }
            catch (OverflowException ex)
            {
                errors[Fields.UnitPurchasePrice] = ex.Message;
            }
        }

        // 8. Duplicate (MedicineId, BatchNumber) check using case-insensitive collation matching utf8mb4_unicode_ci
        if (input.MedicineId.HasValue
            && input.MedicineId.Value > 0
            && !string.IsNullOrWhiteSpace(batchNumber)
            && existingLines is not null)
        {
            bool isDuplicate = existingLines.Any(existing =>
                (!editingLineKey.HasValue || existing.LineKey != editingLineKey.Value)
                && existing.MedicineId == input.MedicineId.Value
                && string.Equals(existing.BatchNumber.Trim(), batchNumber, StringComparison.OrdinalIgnoreCase));

            if (isDuplicate)
            {
                errors[Fields.BatchNumber] = DuplicateLineErrorMessage;
            }
        }

        if (errors.Count == 0 && calculationResult is not null && input.MedicineId.HasValue && input.ExpiryDate.HasValue)
        {
            normalizedLine = new PurchaseLineRequest(
                MedicineId: input.MedicineId.Value,
                BatchNumber: batchNumber,
                ManufactureDate: input.ManufactureDate,
                ExpiryDate: input.ExpiryDate.Value,
                Quantity: parsedQuantity,
                UnitPurchasePrice: calculationResult.NormalizedUnitPurchasePriceLkr,
                UnitSellingPrice: calculationResult.NormalizedUnitSellingPriceLkr);
        }

        return new PurchaseValidationResult(errors, warnings);
    }

    /// <summary>
    /// Validates the full purchase header, discount, line collection, duplicate lines, and monetary bounds.
    /// </summary>
    public PurchaseValidationResult ValidatePurchase(
        PurchaseDraftValidationInput input,
        out PurchaseCreateRequest? normalizedRequest,
        out PurchaseSummaryCalculationResult? summaryResult,
        DateOnly? currentDate = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);
        List<string> warnings = new();
        normalizedRequest = null;
        summaryResult = null;

        DateOnly today = currentDate ?? DateOnly.FromDateTime(DateTime.Today);

        // 1. Supplier
        if (!input.SupplierId.HasValue || input.SupplierId.Value == 0)
        {
            errors[Fields.Supplier] = "An active supplier must be selected.";
        }

        // 2. Purchase Date
        if (!input.PurchaseDate.HasValue)
        {
            errors[Fields.PurchaseDate] = "Purchase date is required.";
        }

        // 3. Supplier Invoice Number (optional, max 60, trimmed -> null when empty)
        string? normalizedInvoice = NormalizeOptional(input.SupplierInvoiceNumber);
        if (normalizedInvoice is not null && normalizedInvoice.Length > Purchase.MaxSupplierInvoiceNumberLength)
        {
            errors[Fields.SupplierInvoiceNumber] =
                $"Supplier invoice number must not exceed {Purchase.MaxSupplierInvoiceNumberLength} characters.";
        }

        // 4. Notes (optional, max 500, never silently truncated)
        string? normalizedNotes = NormalizeOptional(input.Notes);
        if (normalizedNotes is not null && normalizedNotes.Length > Purchase.MaxNotesLength)
        {
            errors[Fields.Notes] =
                $"Purchase notes must not exceed {Purchase.MaxNotesLength} characters.";
        }

        // 5. Purchase Items
        List<PurchaseLineRequest> normalizedItems = new();
        HashSet<(uint MedicineId, string BatchKey)> seenLineKeys = new();

        if (input.Items is null || input.Items.Count == 0)
        {
            errors[Fields.Items] = "Add at least one medicine item to the purchase.";
        }
        else
        {
            for (int i = 0; i < input.Items.Count; i++)
            {
                PurchaseLineRequest item = input.Items[i];
                PurchaseValidationResult lineCheck = ValidateLine(
                    new PurchaseLineValidationInput(
                        MedicineId: item.MedicineId,
                        BatchNumber: item.BatchNumber,
                        ManufactureDate: item.ManufactureDate,
                        ExpiryDate: item.ExpiryDate,
                        QuantityText: item.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        UnitPurchasePriceText: item.UnitPurchasePrice.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        UnitSellingPriceText: item.UnitSellingPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    out PurchaseLineRequest? validatedLine,
                    out _,
                    existingLines: null,
                    editingLineKey: null,
                    currentDate: today);

                if (!lineCheck.IsValid || validatedLine is null)
                {
                    if (!errors.ContainsKey(Fields.Items))
                    {
                        errors[Fields.Items] = $"Item #{i + 1}: {lineCheck.ErrorSummary}";
                    }

                    continue;
                }

                string batchKey = validatedLine.BatchNumber.ToUpperInvariant();
                if (!seenLineKeys.Add((validatedLine.MedicineId, batchKey)))
                {
                    errors[Fields.Items] = DuplicateLineErrorMessage;
                    continue;
                }

                normalizedItems.Add(validatedLine);
            }
        }

        // 6. Discount parsing & range validation
        decimal normalizedDiscount = 0m;
        bool discountParsedOk = false;
        if (string.IsNullOrWhiteSpace(input.DiscountAmountText))
        {
            normalizedDiscount = 0m;
            discountParsedOk = true;
        }
        else if (!PurchaseCalculationService.TryParseDecimalInput(
            input.DiscountAmountText,
            out decimal rawDiscount,
            out bool discountOverflow))
        {
            errors[Fields.DiscountAmount] = discountOverflow
                ? $"Discount exceeds the maximum supported value of {PurchaseCalculationService.FormatCurrency(PurchaseCalculationService.MaxDecimalAmountLkr)}."
                : "Enter a valid decimal amount for discount.";
        }
        else if (rawDiscount < 0m)
        {
            errors[Fields.DiscountAmount] = "Discount amount cannot be negative.";
        }
        else
        {
            try
            {
                normalizedDiscount = _calculationService.NormalizeMoney(rawDiscount);
                discountParsedOk = true;
            }
            catch (OverflowException ex)
            {
                errors[Fields.DiscountAmount] = ex.Message;
            }
        }

        // 7. Totals & discount <= subtotal validation
        if (normalizedItems.Count > 0)
        {
            try
            {
                PurchaseSummaryCalculationResult subtotalOnly = _calculationService.CalculateSummary(
                    normalizedItems,
                    discountAmount: 0m);

                if (discountParsedOk)
                {
                    if (normalizedDiscount > subtotalOnly.SubtotalAmountLkr)
                    {
                        errors[Fields.DiscountAmount] =
                            $"Discount ({PurchaseCalculationService.FormatCurrency(normalizedDiscount)}) cannot exceed the subtotal ({PurchaseCalculationService.FormatCurrency(subtotalOnly.SubtotalAmountLkr)}).";
                    }
                    else
                    {
                        summaryResult = _calculationService.CalculateSummary(normalizedItems, normalizedDiscount);
                    }
                }
            }
            catch (OverflowException ex)
            {
                errors[Fields.Totals] = ex.Message;
            }
        }
        else if (discountParsedOk && normalizedDiscount > 0m)
        {
            errors[Fields.DiscountAmount] =
                $"Discount ({PurchaseCalculationService.FormatCurrency(normalizedDiscount)}) cannot exceed the subtotal ({PurchaseCalculationService.FormatCurrency(0m)}).";
        }

        if (errors.Count == 0
            && input.SupplierId.HasValue
            && input.PurchaseDate.HasValue
            && summaryResult is not null)
        {
            normalizedRequest = new PurchaseCreateRequest(
                SupplierId: input.SupplierId.Value,
                SupplierInvoiceNumber: normalizedInvoice,
                PurchaseDate: input.PurchaseDate.Value.Date,
                DiscountAmount: summaryResult.NormalizedDiscountAmountLkr,
                Notes: normalizedNotes,
                Items: normalizedItems.ToArray(),
                PurchaseNumber: null);
        }

        return new PurchaseValidationResult(errors, warnings);
    }

    public static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
