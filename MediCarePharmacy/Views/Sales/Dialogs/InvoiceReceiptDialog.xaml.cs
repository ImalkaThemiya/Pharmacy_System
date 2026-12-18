using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales.Dialogs;

public partial class InvoiceReceiptDialog : Window
{
    private readonly InvoiceReceiptViewModel _viewModel;

    public InvoiceReceiptDialog(InvoiceReceiptViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        _viewModel.RequestClose += OnRequestClose;
    }

    private void PrintButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.PrintErrorMessage = string.Empty;
        _viewModel.PrintStatusMessage = string.Empty;

        try
        {
            PrintDialog printDialog = new();
            if (printDialog.ShowDialog() != true)
            {
                return;
            }

            // Build a dedicated FlowDocument copy configured for the selected printer's page dimensions.
            FlowDocument printable = _viewModel.CreatePrintableCopy();
            printable.PageWidth = printDialog.PrintableAreaWidth;
            printable.PageHeight = printDialog.PrintableAreaHeight;
            printable.ColumnWidth = printDialog.PrintableAreaWidth;

            IDocumentPaginatorSource paginatorSource = printable;
            printDialog.PrintDocument(paginatorSource.DocumentPaginator, $"MediCarePharmacy Invoice {_viewModel.InvoiceNumber}");
            _viewModel.PrintStatusMessage = $"Invoice {_viewModel.InvoiceNumber} sent to printer successfully.";
        }
        catch (Exception ex)
        {
            // Printing failure must never duplicate or roll back an already committed sale.
            _viewModel.PrintErrorMessage =
                $"Invoice printing failed ({ex.Message}). Your sale {_viewModel.InvoiceNumber} is already safely committed and can be reprinted from Sales History.";
        }
    }

    private void OnRequestClose(object? sender, EventArgs e)
    {
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        base.OnClosed(e);
    }
}
