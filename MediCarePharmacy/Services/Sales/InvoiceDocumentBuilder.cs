using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using MediCarePharmacy.Models;
using MediCarePharmacy.Models.Sales;

namespace MediCarePharmacy.Services.Sales;

/// <summary>
/// Builds a print-ready WPF <see cref="FlowDocument"/> customer invoice strictly from persisted
/// <see cref="SaleInvoiceDto"/> data (never mutable cart state).
/// Intentionally omits historical acquisition costs (<c>unit_purchase_price</c>) and gross profit
/// so confidential pharmacy margins are never exposed on customer receipts.
/// </summary>
public static class InvoiceDocumentBuilder
{
    private static readonly SolidColorBrush PrimaryTealBrush = new((Color)ColorConverter.ConvertFromString("#0F766E"));
    private static readonly SolidColorBrush DarkNavyBrush = new((Color)ColorConverter.ConvertFromString("#0F172A"));
    private static readonly SolidColorBrush SecondaryTextBrush = new((Color)ColorConverter.ConvertFromString("#475569"));
    private static readonly SolidColorBrush BorderBrush = new((Color)ColorConverter.ConvertFromString("#CBD5E1"));
    private static readonly SolidColorBrush SubtleHeaderBrush = new((Color)ColorConverter.ConvertFromString("#F1F5F9"));
    private static readonly SolidColorBrush ErrorRedBrush = new((Color)ColorConverter.ConvertFromString("#DC2626"));
    private static readonly SolidColorBrush ErrorSubtleBrush = new((Color)ColorConverter.ConvertFromString("#FEF2F2"));

    public static FlowDocument BuildFlowDocument(SaleInvoiceDto invoice, string? dateFormat = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(invoice.Sale);

        string effectiveDateFormat = SupportedDateFormats.IsSupported(dateFormat)
            ? dateFormat!
            : SupportedDateFormats.IsoDate;

        SaleDetailsDto sale = invoice.Sale;

        FlowDocument doc = new()
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            Foreground = DarkNavyBrush,
            PagePadding = new Thickness(36),
            ColumnWidth = double.PositiveInfinity
        };

        // 1. Pharmacy Header
        Paragraph brandHeader = new()
        {
            Margin = new Thickness(0, 0, 0, 4),
            TextAlignment = TextAlignment.Center
        };
        brandHeader.Inlines.Add(new Run(invoice.PharmacyName)
        {
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryTealBrush
        });
        doc.Blocks.Add(brandHeader);

        List<string> contactParts = new();
        if (!string.IsNullOrWhiteSpace(invoice.PharmacyAddress)) contactParts.Add(invoice.PharmacyAddress);
        if (!string.IsNullOrWhiteSpace(invoice.PharmacyPhone)) contactParts.Add($"Tel: {invoice.PharmacyPhone}");
        if (!string.IsNullOrWhiteSpace(invoice.PharmacyEmail)) contactParts.Add(invoice.PharmacyEmail);

        if (contactParts.Count > 0)
        {
            doc.Blocks.Add(new Paragraph(new Run(string.Join(" · ", contactParts)))
            {
                FontSize = 10.5,
                Foreground = SecondaryTextBrush,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }

        doc.Blocks.Add(new Paragraph(new Run(sale.Status == SaleStatus.Voided ? "CUSTOMER SALES INVOICE (VOIDED)" : "CUSTOMER SALES INVOICE"))
        {
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = sale.Status == SaleStatus.Voided ? ErrorRedBrush : DarkNavyBrush,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10),
            BorderBrush = sale.Status == SaleStatus.Voided ? ErrorRedBrush : BorderBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 0, 0, 6)
        });

        if (sale.Status == SaleStatus.Voided)
        {
            doc.Blocks.Add(new Paragraph(new Run("VOIDED — THIS INVOICE HAS BEEN CANCELLED / REFUNDED FOR AUDIT PURPOSES ONLY"))
            {
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = ErrorRedBrush,
                Background = ErrorSubtleBrush,
                BorderBrush = ErrorRedBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            });
        }

        // 2. Invoice Metadata Table
        string customerLabel = string.IsNullOrWhiteSpace(sale.CustomerName)
            ? "Walk-In Customer"
            : (string.IsNullOrWhiteSpace(sale.CustomerPhone) ? sale.CustomerName : $"{sale.CustomerName} ({sale.CustomerPhone})");
        string cashierLabel = string.IsNullOrWhiteSpace(sale.CashierFullName) ? sale.CashierUsername : sale.CashierFullName;
        string saleDateDisplay = sale.SaleDate.ToString($"{effectiveDateFormat} HH:mm", CultureInfo.InvariantCulture);

        Table metaTable = new() { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 14) };
        metaTable.Columns.Add(new TableColumn { Width = new GridLength(130) });
        metaTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        metaTable.Columns.Add(new TableColumn { Width = new GridLength(110) });
        metaTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });

        TableRowGroup metaGroup = new();
        metaGroup.Rows.Add(CreateMetaRow("Invoice Number:", sale.InvoiceNumber, "Date & Time:", saleDateDisplay));
        metaGroup.Rows.Add(CreateMetaRow("Customer:", customerLabel, "Cashier:", cashierLabel));
        metaGroup.Rows.Add(CreateMetaRow("Status:", sale.Status.ToDisplayLabel(), "Currency:", invoice.CurrencyCode));
        metaTable.RowGroups.Add(metaGroup);
        doc.Blocks.Add(metaTable);

        // 3. Itemized Medicines Table (strictly customer-facing: NO unit_purchase_price or gross profit)
        Table itemsTable = new()
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 0, 0, 14),
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(0, 1, 0, 1)
        };
        itemsTable.Columns.Add(new TableColumn { Width = new GridLength(2.6, GridUnitType.Star) });
        itemsTable.Columns.Add(new TableColumn { Width = new GridLength(60) });
        itemsTable.Columns.Add(new TableColumn { Width = new GridLength(95) });
        itemsTable.Columns.Add(new TableColumn { Width = new GridLength(85) });
        itemsTable.Columns.Add(new TableColumn { Width = new GridLength(105) });

        TableRowGroup itemsHeaderGroup = new();
        TableRow headerRow = new() { Background = SubtleHeaderBrush };
        headerRow.Cells.Add(CreateCell("Medicine & Batch", FontWeights.SemiBold, TextAlignment.Left));
        headerRow.Cells.Add(CreateCell("Qty", FontWeights.SemiBold, TextAlignment.Right));
        headerRow.Cells.Add(CreateCell("Unit Price", FontWeights.SemiBold, TextAlignment.Right));
        headerRow.Cells.Add(CreateCell("Discount", FontWeights.SemiBold, TextAlignment.Right));
        headerRow.Cells.Add(CreateCell("Line Total", FontWeights.SemiBold, TextAlignment.Right));
        itemsHeaderGroup.Rows.Add(headerRow);
        itemsTable.RowGroups.Add(itemsHeaderGroup);

        TableRowGroup itemsBodyGroup = new();
        decimal totalItemDiscounts = 0m;
        foreach (SaleLineDetailsDto line in sale.Items)
        {
            totalItemDiscounts += line.DiscountAmountLkr;
            string medLabel = $"{line.BrandName} ({line.GenericName} {line.DosageStrength}) — Batch {line.BatchNumber}";

            TableRow row = new();
            row.Cells.Add(CreateCell(medLabel, FontWeights.Normal, TextAlignment.Left));
            row.Cells.Add(CreateCell(line.Quantity.ToString(CultureInfo.InvariantCulture), FontWeights.Normal, TextAlignment.Right));
            row.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(line.UnitSellingPriceLkr, invoice.CurrencyCode), FontWeights.Normal, TextAlignment.Right));
            row.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(line.DiscountAmountLkr, invoice.CurrencyCode), FontWeights.Normal, TextAlignment.Right));
            row.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(line.LineTotalLkr, invoice.CurrencyCode), FontWeights.SemiBold, TextAlignment.Right));
            itemsBodyGroup.Rows.Add(row);
        }

        itemsTable.RowGroups.Add(itemsBodyGroup);
        doc.Blocks.Add(itemsTable);

        // 4. Financial Totals Summary
        Table totalsTable = new() { CellSpacing = 0, Margin = new Thickness(180, 0, 0, 14) };
        totalsTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        totalsTable.Columns.Add(new TableColumn { Width = new GridLength(130) });

        TableRowGroup totalsGroup = new();
        totalsGroup.Rows.Add(CreateTotalRow("Subtotal (After Item Discounts):", SalesCalculationService.FormatCurrency(sale.SubtotalAmountLkr, invoice.CurrencyCode), false));
        if (totalItemDiscounts > 0m)
        {
            totalsGroup.Rows.Add(CreateTotalRow("Item Discounts Applied:", SalesCalculationService.FormatCurrency(totalItemDiscounts, invoice.CurrencyCode), false));
        }
        totalsGroup.Rows.Add(CreateTotalRow("Invoice Discount:", SalesCalculationService.FormatCurrency(sale.DiscountAmountLkr, invoice.CurrencyCode), false));
        totalsGroup.Rows.Add(CreateTotalRow("Final Payable Amount:", SalesCalculationService.FormatCurrency(sale.TotalAmountLkr, invoice.CurrencyCode), true));
        totalsTable.RowGroups.Add(totalsGroup);
        doc.Blocks.Add(totalsTable);

        // 5. Payment Settlement Breakdown
        doc.Blocks.Add(new Paragraph(new Run("Payment Details"))
        {
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 6)
        });

        Table payTable = new() { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 14) };
        payTable.Columns.Add(new TableColumn { Width = new GridLength(1.5, GridUnitType.Star) });
        payTable.Columns.Add(new TableColumn { Width = new GridLength(105) });
        payTable.Columns.Add(new TableColumn { Width = new GridLength(105) });
        payTable.Columns.Add(new TableColumn { Width = new GridLength(105) });

        TableRowGroup payGroup = new();
        TableRow payHeader = new() { Background = SubtleHeaderBrush };
        payHeader.Cells.Add(CreateCell("Method / Reference", FontWeights.SemiBold, TextAlignment.Left));
        payHeader.Cells.Add(CreateCell("Amount Due", FontWeights.SemiBold, TextAlignment.Right));
        payHeader.Cells.Add(CreateCell("Received", FontWeights.SemiBold, TextAlignment.Right));
        payHeader.Cells.Add(CreateCell("Change", FontWeights.SemiBold, TextAlignment.Right));
        payGroup.Rows.Add(payHeader);

        decimal totalReceived = 0m;
        decimal totalChange = 0m;
        foreach (SalePaymentDetailsDto pay in sale.Payments)
        {
            totalReceived += pay.AmountPaidLkr;
            totalChange += pay.ChangeAmountLkr;

            string methodLabel = string.IsNullOrWhiteSpace(pay.ReferenceNumber)
                ? $"{pay.PaymentMethod.ToDisplayLabel()} ({pay.PaymentStatus.ToDisplayLabel()})"
                : $"{pay.PaymentMethod.ToDisplayLabel()} ({pay.PaymentStatus.ToDisplayLabel()} · Ref: {pay.ReferenceNumber})";

            TableRow pRow = new();
            pRow.Cells.Add(CreateCell(methodLabel, FontWeights.Normal, TextAlignment.Left));
            pRow.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(pay.AmountDueLkr, invoice.CurrencyCode), FontWeights.Normal, TextAlignment.Right));
            pRow.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(pay.AmountPaidLkr, invoice.CurrencyCode), FontWeights.Normal, TextAlignment.Right));
            pRow.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(pay.ChangeAmountLkr, invoice.CurrencyCode), FontWeights.Normal, TextAlignment.Right));
            payGroup.Rows.Add(pRow);
        }

        TableRow paySummaryRow = new() { Background = SubtleHeaderBrush };
        paySummaryRow.Cells.Add(CreateCell("Total Payment Settlement", FontWeights.SemiBold, TextAlignment.Left));
        paySummaryRow.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(sale.TotalAmountLkr, invoice.CurrencyCode), FontWeights.SemiBold, TextAlignment.Right));
        paySummaryRow.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(totalReceived, invoice.CurrencyCode), FontWeights.SemiBold, TextAlignment.Right));
        paySummaryRow.Cells.Add(CreateCell(SalesCalculationService.FormatCurrency(totalChange, invoice.CurrencyCode), FontWeights.SemiBold, TextAlignment.Right));
        payGroup.Rows.Add(paySummaryRow);

        payTable.RowGroups.Add(payGroup);
        doc.Blocks.Add(payTable);

        // Footer
        doc.Blocks.Add(new Paragraph(new Run("Thank you for choosing " + invoice.PharmacyName + ". Please verify medicines before leaving the counter."))
        {
            FontSize = 10,
            Foreground = SecondaryTextBrush,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0)
        });

        return doc;
    }

    private static TableRow CreateMetaRow(string l1, string v1, string l2, string v2)
    {
        TableRow row = new();
        row.Cells.Add(CreateCell(l1, FontWeights.SemiBold, TextAlignment.Left, SecondaryTextBrush));
        row.Cells.Add(CreateCell(v1, FontWeights.Normal, TextAlignment.Left));
        row.Cells.Add(CreateCell(l2, FontWeights.SemiBold, TextAlignment.Left, SecondaryTextBrush));
        row.Cells.Add(CreateCell(v2, FontWeights.Normal, TextAlignment.Left));
        return row;
    }

    private static TableRow CreateTotalRow(string label, string value, bool highlight)
    {
        TableRow row = new();
        row.Cells.Add(CreateCell(label, highlight ? FontWeights.Bold : FontWeights.Normal, TextAlignment.Right, highlight ? DarkNavyBrush : SecondaryTextBrush));
        row.Cells.Add(CreateCell(value, highlight ? FontWeights.Bold : FontWeights.SemiBold, TextAlignment.Right, highlight ? PrimaryTealBrush : DarkNavyBrush));
        return row;
    }

    private static TableCell CreateCell(string text, FontWeight weight, TextAlignment alignment, Brush? foreground = null)
    {
        return new TableCell(new Paragraph(new Run(text))
        {
            FontWeight = weight,
            TextAlignment = alignment,
            Foreground = foreground ?? DarkNavyBrush,
            Margin = new Thickness(0)
        })
        {
            Padding = new Thickness(6, 4, 6, 4)
        };
    }
}
