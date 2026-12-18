using System.Windows;
using MediCarePharmacy.ViewModels.Sales;

namespace MediCarePharmacy.Views.Sales.Dialogs;

public partial class VoidSaleDialog : Window
{
    private readonly VoidSaleViewModel _viewModel;

    public VoidSaleDialog(VoidSaleViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.RequestClose += OnRequestClose;
        Closed += OnDialogClosed;
    }

    private void OnRequestClose(object? sender, bool result)
    {
        try
        {
            DialogResult = result;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            DialogResult = false;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        Closed -= OnDialogClosed;
    }
}
