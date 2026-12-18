using System.Net.Mail;
using System.Text.RegularExpressions;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales.Contracts;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Pure, UI-independent validation helpers for Member 04 (Customers, Sales/POS, Discounts,
/// Payment Settlements, and Sale Voids). Reused by both ViewModels (field feedback) and
/// Services (authoritative pre-transaction validation).
/// </summary>
public static class SalesValidationHelper
{
    private static readonly Regex AllowedPhonePattern = new(@"^[0-9+\-\s()]{7,25}$", RegexOptions.Compiled);
    private static readonly Regex SuspectedCardNumberPattern = new(@"^(?:\d[\s\-]?){13,19}$", RegexOptions.Compiled);

    public static class CustomerFields
    {
        public const string FullName = nameof(Customer.FullName);
        public const string Phone = nameof(Customer.Phone);
        public const string Email = nameof(Customer.Email);
        public const string Address = nameof(Customer.Address);
    }

    public static class SaleFields
    {
        public const string Items = "Items";
        public const string Quantity = "Quantity";
        public const string UnitPurchasePrice = "UnitPurchasePrice";
        public const string UnitSellingPrice = "UnitSellingPrice";
        public const string ItemDiscount = "ItemDiscount";
        public const string InvoiceDiscount = "InvoiceDiscount";
        public const string Totals = "Totals";
        public const string Payments = "Payments";
        public const string PaymentMethod = "PaymentMethod";
        public const string AmountDue = "AmountDue";
        public const string AmountPaid = "AmountPaid";
        public const string ReferenceNumber = "ReferenceNumber";
        public const string Notes = "Notes";
        public const string VoidReason = "VoidReason";
    }

    // ------------------------------------------------------------------------
    // Customer Validation
    // ------------------------------------------------------------------------

    public static SalesValidationResult ValidateCustomer(
        string? fullName,
        string? phone,
        string? email,
        string? address,
        out CustomerCreateRequest? normalizedRequest)
    {
        normalizedRequest = null;
        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        string trimmedName = fullName?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
        {
            errors[CustomerFields.FullName] = "Customer full name is required.";
        }
        else if (trimmedName.Length > Customer.MaxFullNameLength)
        {
            errors[CustomerFields.FullName] = $"Customer full name cannot exceed {Customer.MaxFullNameLength} characters.";
        }

        string? normalizedPhone = Customer.NormalizeOptionalText(phone);
        if (normalizedPhone is not null)
        {
            if (normalizedPhone.Length > Customer.MaxPhoneLength)
            {
                errors[CustomerFields.Phone] = $"Phone number cannot exceed {Customer.MaxPhoneLength} characters.";
            }
            else if (!AllowedPhonePattern.IsMatch(normalizedPhone))
            {
                errors[CustomerFields.Phone] = "Phone number must contain 7 to 25 valid telephone characters (digits, +, -, spaces, parentheses).";
            }
        }

        string? normalizedEmail = Customer.NormalizeOptionalText(email);
        if (normalizedEmail is not null)
        {
            if (normalizedEmail.Length > Customer.MaxEmailLength)
            {
                errors[CustomerFields.Email] = $"Email address cannot exceed {Customer.MaxEmailLength} characters.";
            }
            else if (!IsValidEmail(normalizedEmail))
            {
                errors[CustomerFields.Email] = "Enter a valid email address (e.g., name@example.com).";
            }
        }

        string? normalizedAddress = Customer.NormalizeOptionalText(address);
        if (normalizedAddress is not null && normalizedAddress.Length > Customer.MaxAddressLength)
        {
            errors[CustomerFields.Address] = $"Address cannot exceed {Customer.MaxAddressLength} characters.";
        }

        if (errors.Count == 0)
        {
            normalizedRequest = new CustomerCreateRequest(
                FullName: trimmedName,
                Phone: normalizedPhone,
                Email: normalizedEmail,
                Address: normalizedAddress);
        }

        return new SalesValidationResult(errors);
    }

    public static SalesValidationResult ValidateCustomerUpdate(
        uint customerId,
        string? fullName,
        string? phone,
        string? email,
        string? address,
        out CustomerUpdateRequest? normalizedRequest)
    {
        normalizedRequest = null;
        SalesValidationResult baseResult = ValidateCustomer(fullName, phone, email, address, out CustomerCreateRequest? createReq);

        Dictionary<string, string> errors = new(baseResult.FieldErrors, StringComparer.Ordinal);
        if (customerId == 0)
        {
            errors[nameof(Customer.CustomerId)] = "A valid customer ID is required.";
        }

        if (errors.Count == 0 && createReq is not null)
        {
            normalizedRequest = new CustomerUpdateRequest(
                CustomerId: customerId,
                FullName: createReq.FullName,
                Phone: createReq.Phone,
                Email: createReq.Email,
                Address: createReq.Address);
        }

        return new SalesValidationResult(errors);
    }

    // ------------------------------------------------------------------------
    // Sale Item, Pricing, Discount & Payment Validation
    // ------------------------------------------------------------------------

    public static SalesValidationResult ValidateCartItemInput(
        uint medicineId,
        int quantity,
        decimal unitPurchasePrice,
        decimal unitSellingPrice,
        decimal itemDiscountAmount,
        SystemRole operatorRole,
        ICashierDiscountPolicy? discountPolicy = null,
        ISalesCalculationService? calculationService = null)
    {
        ICashierDiscountPolicy policy = discountPolicy ?? new DefaultRestrictedCashierDiscountPolicy();
        ISalesCalculationService calc = calculationService ?? new SalesCalculationService();
        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        if (medicineId == 0)
        {
            errors[SaleFields.Items] = "Select a valid active medicine.";
        }

        if (quantity <= 0)
        {
            errors[SaleFields.Quantity] = "Quantity must be a positive whole number greater than zero.";
        }

        if (unitPurchasePrice < 0m)
        {
            errors[SaleFields.UnitPurchasePrice] = "Unit purchase price cannot be negative.";
        }
        else if (decimal.Round(unitPurchasePrice, 2, SalesCalculationService.RoundingPolicy) > Sale.MaxDecimalAmountLkr)
        {
            errors[SaleFields.UnitPurchasePrice] = $"Unit purchase price exceeds the maximum supported value of {SalesCalculationService.FormatCurrency(Sale.MaxDecimalAmountLkr)}.";
        }

        if (unitSellingPrice < 0m)
        {
            errors[SaleFields.UnitSellingPrice] = "Unit selling price cannot be negative.";
        }
        else if (decimal.Round(unitSellingPrice, 2, SalesCalculationService.RoundingPolicy) > Sale.MaxDecimalAmountLkr)
        {
            errors[SaleFields.UnitSellingPrice] = $"Unit selling price exceeds the maximum supported value of {SalesCalculationService.FormatCurrency(Sale.MaxDecimalAmountLkr)}.";
        }

        if (itemDiscountAmount < 0m)
        {
            errors[SaleFields.ItemDiscount] = "Item discount cannot be negative.";
        }

        if (errors.Count == 0)
        {
            try
            {
                decimal gross = calc.CalculateGrossItemAmount(quantity, unitSellingPrice);
                decimal normalizedDiscount = calc.NormalizeMoney(itemDiscountAmount);

                if (normalizedDiscount > gross)
                {
                    errors[SaleFields.ItemDiscount] =
                        $"Item discount ({SalesCalculationService.FormatCurrency(normalizedDiscount)}) cannot exceed line gross ({SalesCalculationService.FormatCurrency(gross)}).";
                }
                else
                {
                    DiscountAuthorizationResult policyDecision = policy.EvaluateDiscount(operatorRole, normalizedDiscount, gross);
                    if (!policyDecision.IsAllowed)
                    {
                        errors[SaleFields.ItemDiscount] = policyDecision.ErrorMessage ?? "Discount is not permitted for your role.";
                    }
                }
            }
            catch (OverflowException ex)
            {
                errors[SaleFields.Totals] = ex.Message;
            }
            catch (ArgumentOutOfRangeException ex)
            {
                errors[SaleFields.Totals] = ex.Message;
            }
        }

        return new SalesValidationResult(errors);
    }

    public static SalesValidationResult ValidateInvoiceDiscount(
        decimal subtotalAmountLkr,
        decimal invoiceDiscountAmountLkr,
        SystemRole operatorRole,
        ICashierDiscountPolicy? discountPolicy = null)
    {
        ICashierDiscountPolicy policy = discountPolicy ?? new DefaultRestrictedCashierDiscountPolicy();
        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        if (subtotalAmountLkr < 0m || subtotalAmountLkr > Sale.MaxDecimalAmountLkr)
        {
            errors[SaleFields.Totals] = "Invoice subtotal is outside valid LKR DECIMAL(12,2) bounds.";
            return new SalesValidationResult(errors);
        }

        if (invoiceDiscountAmountLkr < 0m)
        {
            errors[SaleFields.InvoiceDiscount] = "Invoice discount cannot be negative.";
            return new SalesValidationResult(errors);
        }

        decimal roundedDiscount = decimal.Round(invoiceDiscountAmountLkr, 2, SalesCalculationService.RoundingPolicy);
        if (roundedDiscount > Sale.MaxDecimalAmountLkr)
        {
            errors[SaleFields.InvoiceDiscount] = $"Invoice discount exceeds {SalesCalculationService.FormatCurrency(Sale.MaxDecimalAmountLkr)}.";
            return new SalesValidationResult(errors);
        }

        if (roundedDiscount > subtotalAmountLkr)
        {
            errors[SaleFields.InvoiceDiscount] =
                $"Invoice discount ({SalesCalculationService.FormatCurrency(roundedDiscount)}) cannot exceed invoice subtotal ({SalesCalculationService.FormatCurrency(subtotalAmountLkr)}).";
            return new SalesValidationResult(errors);
        }

        DiscountAuthorizationResult decision = policy.EvaluateDiscount(operatorRole, roundedDiscount, subtotalAmountLkr);
        if (!decision.IsAllowed)
        {
            errors[SaleFields.InvoiceDiscount] = decision.ErrorMessage ?? "Invoice discount is not permitted for your role.";
        }

        return new SalesValidationResult(errors);
    }

    public static SalesValidationResult ValidatePaymentSettlement(
        decimal invoiceTotalDueLkr,
        IReadOnlyList<PaymentSettlementRequest>? payments,
        out PaymentSettlementCalculationResult? settlementResult,
        ISalesCalculationService? calculationService = null)
    {
        settlementResult = null;
        ISalesCalculationService calc = calculationService ?? new SalesCalculationService();
        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        if (invoiceTotalDueLkr < 0m || invoiceTotalDueLkr > Sale.MaxDecimalAmountLkr)
        {
            errors[SaleFields.Totals] = "Invoice total is outside valid LKR DECIMAL(12,2) bounds.";
            return new SalesValidationResult(errors);
        }

        if (payments is null || payments.Count == 0)
        {
            errors[SaleFields.Payments] = "At least one payment entry is required.";
            return new SalesValidationResult(errors);
        }

        for (int i = 0; i < payments.Count; i++)
        {
            PaymentSettlementRequest? entry = payments[i];
            if (entry is null)
            {
                errors[SaleFields.Payments] = $"Payment entry #{i + 1} is invalid.";
                continue;
            }

            if (!Enum.IsDefined(entry.PaymentMethod))
            {
                errors[SaleFields.PaymentMethod] = $"Payment entry #{i + 1} specifies an unsupported payment method.";
            }

            if (entry.AmountDue < 0m || (payments.Count > 1 && entry.AmountDue <= 0m))
            {
                errors[SaleFields.AmountDue] = payments.Count > 1
                    ? $"Split payment entry #{i + 1} must allocate an amount due greater than LKR 0.00."
                    : "Amount due cannot be negative.";
            }

            if (entry.AmountPaid < 0m)
            {
                errors[SaleFields.AmountPaid] = "Amount paid cannot be negative.";
            }
            else if (entry.AmountPaid < entry.AmountDue)
            {
                errors[SaleFields.AmountPaid] =
                    $"Amount paid ({SalesCalculationService.FormatCurrency(entry.AmountPaid)}) is insufficient for amount due ({SalesCalculationService.FormatCurrency(entry.AmountDue)}).";
            }
            else if (Enum.IsDefined(entry.PaymentMethod) && !entry.PaymentMethod.AllowsChange() && entry.AmountPaid != entry.AmountDue)
            {
                errors[SaleFields.AmountPaid] =
                    $"{entry.PaymentMethod.ToDisplayLabel()} payments must match amount due exactly (zero change allowed).";
            }

            string? trimmedRef = Customer.NormalizeOptionalText(entry.ReferenceNumber);
            if (trimmedRef is not null)
            {
                if (trimmedRef.Length > Payment.MaxReferenceNumberLength)
                {
                    errors[SaleFields.ReferenceNumber] = $"Payment reference number cannot exceed {Payment.MaxReferenceNumberLength} characters.";
                }
                else if (LooksLikeRawCardNumber(trimmedRef))
                {
                    errors[SaleFields.ReferenceNumber] =
                        "Do not enter full payment card numbers in the reference field. Enter only a non-sensitive terminal approval or receipt reference.";
                }
            }
        }

        if (errors.Count > 0)
        {
            return new SalesValidationResult(errors);
        }

        try
        {
            settlementResult = calc.CalculatePaymentSettlement(invoiceTotalDueLkr, payments);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException or OverflowException or ArgumentException)
        {
            errors[SaleFields.Payments] = ex.Message;
        }

        return new SalesValidationResult(errors);
    }

    public static SalesValidationResult ValidateSaleNotes(string? notes)
    {
        if (!string.IsNullOrWhiteSpace(notes) && notes.Trim().Length > Sale.MaxNotesLength)
        {
            return new SalesValidationResult(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [SaleFields.Notes] = $"Sale notes cannot exceed {Sale.MaxNotesLength} characters."
            });
        }

        return SalesValidationResult.Valid;
    }

    public static SalesValidationResult ValidateVoidRequest(SaleVoidRequest? request)
    {
        Dictionary<string, string> errors = new(StringComparer.Ordinal);
        if (request is null)
        {
            errors[SaleFields.VoidReason] = "A valid void request is required.";
            return new SalesValidationResult(errors);
        }

        if (request.SaleId == 0)
        {
            errors[nameof(Sale.SaleId)] = "A valid Sale ID is required.";
        }

        string trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0)
        {
            errors[SaleFields.VoidReason] = "A void reason is required for audit compliance.";
        }
        else if (trimmedReason.Length > 255)
        {
            errors[SaleFields.VoidReason] = "Void reason cannot exceed 255 characters.";
        }

        return new SalesValidationResult(errors);
    }

    /// <summary>
    /// Detects raw 13–19 digit payment card PAN patterns so sensitive cardholder data is
    /// never inadvertently stored in <c>payments.reference_number</c>.
    /// </summary>
    public static bool LooksLikeRawCardNumber(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return SuspectedCardNumberPattern.IsMatch(value.Trim());
    }

    private static bool IsValidEmail(string email)
    {
        if (email.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            MailAddress parsed = new(email);
            int atIndex = parsed.Address.IndexOf('@');
            return string.Equals(parsed.Address, email, StringComparison.Ordinal)
                && atIndex > 0
                && parsed.Address.IndexOf('.', atIndex + 1) > atIndex + 1
                && !parsed.Address.EndsWith('.');
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
