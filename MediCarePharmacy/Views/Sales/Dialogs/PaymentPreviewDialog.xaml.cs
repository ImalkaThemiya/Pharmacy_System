using System.Windows;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales.Dialogs;

public partial class PaymentPreviewDialog : Window
{
    private readonly PaymentPreviewViewModel _viewModel;

    public PaymentPreviewDialog(PaymentPreviewViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        _viewModel.RequestClose += OnRequestClose;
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
