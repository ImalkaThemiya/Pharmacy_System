using System.Windows;
using MediCarePharmacy.ViewModels.Inventory;

namespace MediCarePharmacy.Views.Inventory.Dialogs;

/// <summary>
/// Modal dialog for adding, editing, and viewing medicine catalog records.
/// </summary>
public partial class MedicineFormDialog : Window
{
    public MedicineFormDialog(MedicineFormViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        viewModel.RequestClose += OnRequestClose;
    }

    private void OnRequestClose(object? sender, bool saved)
    {
        DialogResult = saved;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
