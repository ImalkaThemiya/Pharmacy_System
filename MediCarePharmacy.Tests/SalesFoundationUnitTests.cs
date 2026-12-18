using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Sales;
using MediCarePharmacy.Services.Sales.Contracts;
using MySqlConnector;

namespace MediCarePharmacy.Tests;

/// <summary>
/// In-memory unit tests for Member 04 (Sales, Billing &amp; Financial Management) Prompt 01 foundation:
/// enum SQL mapping, customer normalization/validation, LKR financial calculations, multi-price FEFO
/// discount allocation reconciliation, split/cash/non-cash payment settlement, COGS &amp; gross profit,
/// DECIMAL(12,2) bounds, fail-closed cashier discount &amp; Rx verification policies, and MySQL error translation.
/// </summary>
internal static class SalesFoundationUnitTests
{
    public static Task RunAllAsync(Action<string, bool, string> record)
    {
        SalesCalculationService calc = new();

        RunCase("SALES-01: SaleStatus, PaymentMethod & PaymentStatus explicit SQL ENUM round-trips", () =>
        {
            TestAssert.Equal("COMPLETED", SaleStatus.Completed.ToDbValue(), "Completed -> COMPLETED");
            TestAssert.Equal("VOIDED", SaleStatus.Voided.ToDbValue(), "Voided -> VOIDED");
            TestAssert.Equal(SaleStatus.Completed, SalesEnumMapper.ParseSaleStatus("completed"), "Case-insensitive parse Completed");
            TestAssert.Equal(SaleStatus.Voided, SalesEnumMapper.ParseSaleStatus(" VOIDED "), "Trimmed parse Voided");
            TestAssert.True(!SalesEnumMapper.TryParseSaleStatus("PENDING", out _), "Unsupported status rejected");

            TestAssert.Equal("CASH", PaymentMethod.Cash.ToDbValue(), "Cash -> CASH");
            TestAssert.Equal("CARD", PaymentMethod.Card.ToDbValue(), "Card -> CARD");
            TestAssert.Equal("BANK_TRANSFER", PaymentMethod.BankTransfer.ToDbValue(), "BankTransfer -> BANK_TRANSFER");
            TestAssert.Equal("MOBILE_PAYMENT", PaymentMethod.MobilePayment.ToDbValue(), "MobilePayment -> MOBILE_PAYMENT");
            TestAssert.True(PaymentMethod.Cash.AllowsChange(), "Cash allows change.");
            TestAssert.True(!PaymentMethod.Card.AllowsChange() && !PaymentMethod.BankTransfer.AllowsChange() && !PaymentMethod.MobilePayment.AllowsChange(),
                "Non-cash methods disallow change.");
            TestAssert.Equal(PaymentMethod.MobilePayment, SalesEnumMapper.ParsePaymentMethod("mobile_payment"), "Parse MobilePayment");
            TestAssert.True(!SalesEnumMapper.TryParsePaymentMethod("CREDIT", out _), "Unsupported payment method rejected");

            TestAssert.Equal("PAID", PaymentStatus.Paid.ToDbValue(), "Paid -> PAID");
            TestAssert.Equal("REFUNDED", PaymentStatus.Refunded.ToDbValue(), "Refunded -> REFUNDED");
            TestAssert.Equal(PaymentStatus.Refunded, SalesEnumMapper.ParsePaymentStatus("REFUNDED"), "Parse Refunded");
            TestAssert.True(!SalesEnumMapper.TryParsePaymentStatus("PARTIAL", out _), "Unsupported payment status rejected");
        }, record);

        RunCase("SALES-02: Simple & multi-item calculations, item & invoice discounts, and max valid discounts", () =>
        {
            // Simple item calculation: 4 * 125.50 = 502.00; discount 2.00 -> 500.00
            TestAssert.Equal(502.00m, calc.CalculateGrossItemAmount(4, 125.50m), "Gross item amount");
            TestAssert.Equal(500.00m, calc.CalculateItemLineTotal(4, 125.50m, 2.00m), "Item line total with discount");

            // Max valid item discount == gross -> line total 0.00
            TestAssert.Equal(0.00m, calc.CalculateItemLineTotal(2, 50.00m, 100.00m), "Max item discount yields 0.00");

            // Multiple items + item discount + invoice discount
            DateOnly exp = DateOnly.FromDateTime(DateTime.Today.AddMonths(6));
            SaleLineCalculationResult line1 = calc.CalculateLineFromFefoSlices(
                [new FefoBatchAllocation(10, 1, "B-10", exp, 3, 50, 80.00m, 120.00m)],
                itemDiscountAmount: 10.00m); // 360 - 10 = 350.00, COGS 240.00
            SaleLineCalculationResult line2 = calc.CalculateLineFromFefoSlices(
                [new FefoBatchAllocation(11, 2, "B-11", exp, 2, 20, 200.00m, 300.00m)],
                itemDiscountAmount: 0.00m);  // 600 - 0 = 600.00, COGS 400.00

            SaleTotalsCalculationResult totals = calc.CalculateInvoiceTotals([line1, line2], invoiceDiscountAmount: 50.00m);
            TestAssert.Equal(2, totals.MedicineLineCount, "2 medicine lines");
            TestAssert.Equal(2, totals.BatchSliceCount, "2 batch slices");
            TestAssert.Equal(5, totals.TotalUnits, "5 total units");
            TestAssert.Equal(960.00m, totals.GrossSalesBeforeDiscountsLkr, "Gross sales 960.00");
            TestAssert.Equal(10.00m, totals.TotalItemDiscountsLkr, "Item discounts 10.00");
            TestAssert.Equal(950.00m, totals.SubtotalAmountLkr, "Subtotal 950.00");
            TestAssert.Equal(50.00m, totals.InvoiceDiscountAmountLkr, "Invoice discount 50.00");
            TestAssert.Equal(60.00m, totals.TotalDiscountsLkr, "Combined discounts 60.00");
            TestAssert.Equal(900.00m, totals.GrandTotalAmountLkr, "Grand total 900.00");
            TestAssert.Equal(640.00m, totals.HistoricalCogsLkr, "Historical COGS 640.00");
            TestAssert.Equal(260.00m, totals.GrossProfitLkr, "Gross profit 900 - 640 = 260.00");

            // Max valid invoice discount == subtotal -> grand total 0.00, negative gross profit (-640.00)
            SaleTotalsCalculationResult zeroTotals = calc.CalculateInvoiceTotals([line1, line2], invoiceDiscountAmount: 950.00m);
            TestAssert.Equal(0.00m, zeroTotals.GrandTotalAmountLkr, "Max invoice discount yields 0.00 grand total");
            TestAssert.Equal(-640.00m, zeroTotals.GrossProfitLkr, "Full discount produces negative gross profit (-COGS)");
        }, record);

        RunCase("SALES-03: Multi-price FEFO allocations & exact cent-level discount allocation reconciliation", () =>
        {
            DateOnly exp1 = DateOnly.FromDateTime(DateTime.Today.AddDays(30));
            DateOnly exp2 = DateOnly.FromDateTime(DateTime.Today.AddDays(90));
            DateOnly exp3 = DateOnly.FromDateTime(DateTime.Today.AddDays(180));

            // 1. Two FEFO slices with different selling & purchase prices (mirrors seed MED-0001: 7.00 & 7.50)
            FefoBatchAllocation[] twoSlices =
            [
                new(101, 1, "PCM-A1", exp1, 5, 5, 4.50m, 7.00m),  // Gross 35.00, COGS 22.50
                new(102, 1, "PCM-B2", exp2, 5, 50, 5.00m, 7.50m)  // Gross 37.50, COGS 25.00
            ];
            SaleLineCalculationResult splitLine = calc.CalculateLineFromFefoSlices(twoSlices, itemDiscountAmount: 2.50m);
            TestAssert.Equal(10, splitLine.TotalQuantity, "Total qty 10");
            TestAssert.Equal(72.50m, splitLine.GrossAmountLkr, "Gross 35.00 + 37.50 = 72.50");
            TestAssert.Equal(2.50m, splitLine.ItemDiscountAmountLkr, "Allocated discounts sum exactly to 2.50");
            TestAssert.Equal(70.00m, splitLine.NetLineTotalLkr, "Net line total 70.00");
            TestAssert.Equal(47.50m, splitLine.HistoricalCogsLkr, "COGS 22.50 + 25.00 = 47.50");
            TestAssert.Equal(2.50m, splitLine.BatchSlices.Sum(s => s.AllocatedDiscountLkr), "Slice discounts sum exact");
            TestAssert.Equal(70.00m, splitLine.BatchSlices.Sum(s => s.LineTotalLkr), "Slice line totals sum exact");
            foreach (FefoPricedSliceResult s in splitLine.BatchSlices)
            {
                TestAssert.Equal(s.GrossAmountLkr - s.AllocatedDiscountLkr, s.LineTotalLkr, "Each slice matches SQL CHECK constraint");
            }

            // 2. Repeating decimal split: LKR 10.00 discount across 3 equal slices (3.3333... each -> 3.34 + 3.33 + 3.33 = 10.00)
            FefoBatchAllocation[] threeEqual =
            [
                new(201, 5, "B1", exp1, 1, 10, 10.00m, 20.00m),
                new(202, 5, "B2", exp2, 1, 10, 10.00m, 20.00m),
                new(203, 5, "B3", exp3, 1, 10, 10.00m, 20.00m)
            ];
            IReadOnlyList<decimal> alloc3 = calc.AllocateItemDiscountAcrossSlices(threeEqual, 10.00m);
            TestAssert.Equal(3, alloc3.Count, "3 allocations");
            TestAssert.Equal(10.00m, alloc3.Sum(), "Exact reconciliation to 10.00 with zero rounding drift");
            TestAssert.Equal(3.34m, alloc3[0], "Earliest FEFO slice absorbs tie-break cent");
            TestAssert.Equal(3.33m, alloc3[1], "Second slice 3.33");
            TestAssert.Equal(3.33m, alloc3[2], "Third slice 3.33");

            // 3. Full discount across unequal slices (100% discount)
            IReadOnlyList<decimal> fullAlloc = calc.AllocateItemDiscountAcrossSlices(twoSlices, 72.50m);
            TestAssert.Equal(35.00m, fullAlloc[0], "Slice 1 capped at its gross 35.00");
            TestAssert.Equal(37.50m, fullAlloc[1], "Slice 2 capped at its gross 37.50");
        }, record);

        RunCase("SALES-04: Decimal rounding (AwayFromZero), negative/zero qty, excessive discounts & DECIMAL(12,2) overflow", () =>
        {
            // MidpointRounding.AwayFromZero checks
            TestAssert.Equal(10.01m, calc.NormalizeMoney(10.005m), "10.005 rounds AwayFromZero to 10.01");
            TestAssert.Equal(10.02m, calc.NormalizeMoney(10.015m), "10.015 rounds AwayFromZero to 10.02");
            TestAssert.Equal(10.00m, calc.NormalizeMoney(10.004m), "10.004 rounds to 10.00");

            // Negative & zero quantity rejection
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculateGrossItemAmount(0, 10.00m), "Zero quantity rejected");
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculateGrossItemAmount(-3, 10.00m), "Negative quantity rejected");
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculateGrossItemAmount(1, -0.01m), "Negative selling price rejected");

            // Excessive item & invoice discounts rejected
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculateItemLineTotal(2, 50.00m, 100.01m), "Excessive item discount rejected");
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculateItemLineTotal(2, 50.00m, -1.00m), "Negative item discount rejected");

            DateOnly exp = DateOnly.FromDateTime(DateTime.Today.AddMonths(3));
            SaleLineCalculationResult line = calc.CalculateLineFromFefoSlices(
                [new FefoBatchAllocation(1, 1, "B1", exp, 1, 10, 50m, 100m)], 0m);
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculateInvoiceTotals([line], 100.01m), "Excessive invoice discount rejected");

            // DECIMAL(12,2) bounds
            TestAssert.Equal(Sale.MaxDecimalAmountLkr, calc.NormalizeMoney(9_999_999_999.99m), "Max DECIMAL(12,2) allowed");
            ExpectThrows<OverflowException>(() => calc.NormalizeMoney(10_000_000_000.00m), "Value above DECIMAL(12,2) rejected");
            ExpectThrows<OverflowException>(() => calc.CalculateGrossItemAmount(100_000, 200_000.00m), "Product above DECIMAL(12,2) rejected");
        }, record);

        RunCase("SALES-05: Cash change, non-cash overpayment rejection & split payment reconciliation", () =>
        {
            // Cash change calculation
            TestAssert.Equal(250.00m, calc.CalculatePaymentChange(PaymentMethod.Cash, 1750.00m, 2000.00m), "Cash change 250.00");
            TestAssert.Equal(0.00m, calc.CalculatePaymentChange(PaymentMethod.Card, 1750.00m, 1750.00m), "Exact card payment valid");

            // Non-cash overpayment rejection & underpayment rejection
            ExpectThrows<InvalidOperationException>(() => calc.CalculatePaymentChange(PaymentMethod.Card, 1000.00m, 1050.00m), "Card overpayment rejected");
            ExpectThrows<InvalidOperationException>(() => calc.CalculatePaymentChange(PaymentMethod.BankTransfer, 1000.00m, 1000.01m), "BankTransfer overpayment rejected");
            ExpectThrows<InvalidOperationException>(() => calc.CalculatePaymentChange(PaymentMethod.MobilePayment, 1000.00m, 1010.00m), "MobilePayment overpayment rejected");
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculatePaymentChange(PaymentMethod.Cash, 1000.00m, 999.99m), "Underpayment rejected");

            // Split payment reconciliation: Invoice 2,500.00 = Card 1,500.00 (exact) + Cash 1,000.00 (paid 1,500.00, change 500.00)
            PaymentSettlementCalculationResult split = calc.CalculatePaymentSettlement(
                2500.00m,
                [
                    new PaymentSettlementRequest(PaymentMethod.Card, 1500.00m, 1500.00m, "POS-AUTH-9821"),
                    new PaymentSettlementRequest(PaymentMethod.Cash, 1000.00m, 1500.00m, null)
                ]);
            TestAssert.Equal(2500.00m, split.TotalAmountDueLkr, "Split due == 2500.00");
            TestAssert.Equal(3000.00m, split.TotalAmountPaidLkr, "Split paid == 3000.00");
            TestAssert.Equal(500.00m, split.TotalChangeAmountLkr, "Split change == 500.00");
            TestAssert.Equal(2, split.Allocations.Count, "2 payment allocations");

            // Mismatched split sum rejected
            ExpectThrows<InvalidOperationException>(() => calc.CalculatePaymentSettlement(
                2500.00m,
                [
                    new PaymentSettlementRequest(PaymentMethod.Card, 1500.00m, 1500.00m),
                    new PaymentSettlementRequest(PaymentMethod.Cash, 999.99m, 1000.00m)
                ]), "Unreconciled split payment rejected");
        }, record);

        RunCase("SALES-06: Historical COGS & Gross Profit calculation (including multi-batch & loss-margin cases)", () =>
        {
            decimal cogs = calc.CalculateHistoricalCogs([(10, 4.50m), (5, 5.00m), (2, 980.00m)]);
            TestAssert.Equal(2030.00m, cogs, "Historical COGS == 45 + 25 + 1960 = 2030.00");
            TestAssert.Equal(770.00m, calc.CalculateGrossProfit(2800.00m, cogs), "Positive gross profit 770.00");
            TestAssert.Equal(-130.00m, calc.CalculateGrossProfit(1900.00m, cogs), "Negative gross profit preserved when heavily discounted");
            ExpectThrows<ArgumentOutOfRangeException>(() => calc.CalculateHistoricalCogs([(0, 10.00m)]), "Zero qty COGS rejected");
        }, record);

        RunCase("SALES-07: Customer validation, phone NULL normalization & card-PAN payment reference guard", () =>
        {
            // Blank phone normalized to NULL (respects uq_customers_phone)
            SalesValidationResult ok = SalesValidationHelper.ValidateCustomer("  Nimal Silva  ", "   ", "nimal@example.com", "  Colombo 07 ", out CustomerCreateRequest? req);
            TestAssert.True(ok.IsValid && req is not null, "Valid customer passes");
            TestAssert.Equal("Nimal Silva", req!.FullName, "FullName trimmed");
            TestAssert.True(req.Phone is null, "Blank phone normalized to null");
            TestAssert.Equal("nimal@example.com", req.Email, "Email trimmed");

            // Missing name & bad email rejected
            SalesValidationResult bad = SalesValidationHelper.ValidateCustomer("  ", "abc", "not-an-email", new string('A', 256), out _);
            TestAssert.True(!bad.IsValid, "Invalid customer rejected");
            TestAssert.True(bad.GetError(SalesValidationHelper.CustomerFields.FullName) is not null, "FullName error set");
            TestAssert.True(bad.GetError(SalesValidationHelper.CustomerFields.Phone) is not null, "Phone error set");
            TestAssert.True(bad.GetError(SalesValidationHelper.CustomerFields.Email) is not null, "Email error set");
            TestAssert.True(bad.GetError(SalesValidationHelper.CustomerFields.Address) is not null, "Address length error set");

            // Card number (PAN) blocked in payments.reference_number
            SalesValidationResult panBlocked = SalesValidationHelper.ValidatePaymentSettlement(
                1000.00m,
                [new PaymentSettlementRequest(PaymentMethod.Card, 1000.00m, 1000.00m, "4111-1111-1111-1111")],
                out _);
            TestAssert.True(!panBlocked.IsValid && panBlocked.GetError(SalesValidationHelper.SaleFields.ReferenceNumber) is not null,
                "Suspected 16-digit card number blocked in payment reference_number");

            // Non-sensitive approval reference allowed
            SalesValidationResult refOk = SalesValidationHelper.ValidatePaymentSettlement(
                1000.00m,
                [new PaymentSettlementRequest(PaymentMethod.Card, 1000.00m, 1000.00m, "AUTH-99412")],
                out PaymentSettlementCalculationResult? settled);
            TestAssert.True(refOk.IsValid && settled is not null, "Approval code accepted in reference_number");
        }, record);

        RunCase("SALES-08: Fail-closed Cashier discount policy, Rx verification policy & MySQL exception translation", () =>
        {
            // DefaultRestrictedCashierDiscountPolicy denies discretionary Cashier discounts until a cap is approved
            DefaultRestrictedCashierDiscountPolicy discountPolicy = new();
            TestAssert.True(!discountPolicy.IsCashierDiscountCapConfigured, "Cap not configured by default");

            SalesValidationResult cashierZero = SalesValidationHelper.ValidateInvoiceDiscount(500m, 0m, SystemRole.Cashier, discountPolicy);
            TestAssert.True(cashierZero.IsValid, "Cashier LKR 0.00 discount allowed");

            SalesValidationResult cashierDisc = SalesValidationHelper.ValidateInvoiceDiscount(500m, 10m, SystemRole.Cashier, discountPolicy);
            TestAssert.True(!cashierDisc.IsValid, "Cashier non-zero discretionary discount denied until cap approved");

            SalesValidationResult adminDisc = SalesValidationHelper.ValidateInvoiceDiscount(500m, 50m, SystemRole.Administrator, discountPolicy);
            TestAssert.True(adminDisc.IsValid, "Administrator valid discount allowed");

            // DefaultDenyPrescriptionVerificationPolicy blocks Rx checkout until workflow approved
            DefaultDenyPrescriptionVerificationPolicy rxPolicy = new();
            PrescriptionVerificationResult otcResult = rxPolicy.VerifyAsync(new PrescriptionVerificationContext(SystemRole.Cashier, 5, Array.Empty<uint>(), null)).GetAwaiter().GetResult();
            TestAssert.True(otcResult.IsApproved, "Non-Rx (OTC) cart approved");

            PrescriptionVerificationResult rxBlocked = rxPolicy.VerifyAsync(new PrescriptionVerificationContext(SystemRole.Cashier, 5, [2u], "CHECKED")).GetAwaiter().GetResult();
            TestAssert.True(!rxBlocked.IsApproved && !string.IsNullOrWhiteSpace(rxBlocked.DenialMessage),
                "Rx cart blocked even with unverified reference until team approves Rx workflow");

            // SalesExceptionHelper translates constraint names safely without leaking raw SQL
            Exception dupPhone = SalesExceptionHelper.TranslateMySqlError(MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry '077' for key 'customers.uq_customers_phone'", "customer");
            TestAssert.True(dupPhone.Message.Contains("phone number already exists", StringComparison.OrdinalIgnoreCase), "uq_customers_phone translated");

            Exception dupInvoice = SalesExceptionHelper.TranslateMySqlError(MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry 'INV' for key 'sales.uq_sales_invoice_number'", "sale");
            TestAssert.True(dupInvoice.Message.Contains("invoice number already exists", StringComparison.OrdinalIgnoreCase), "uq_sales_invoice_number translated");

            Exception dupBatch = SalesExceptionHelper.TranslateMySqlError(MySqlErrorCode.DuplicateKeyEntry, 1062, "Duplicate entry for key 'sale_items.uq_sale_items_sale_batch'", "sale item");
            TestAssert.True(dupBatch.Message.Contains("Duplicate batch line", StringComparison.OrdinalIgnoreCase), "uq_sale_items_sale_batch translated");
        }, record);

        return Task.CompletedTask;
    }

    private static void ExpectThrows<TException>(Action action, string context) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name} for: {context}");
    }

    private static void RunCase(string name, Action test, Action<string, bool, string> record)
    {
        try
        {
            test();
            record(name, true, "Passed");
        }
        catch (Exception ex)
        {
            record(name, false, ex.Message);
        }
    }
}
