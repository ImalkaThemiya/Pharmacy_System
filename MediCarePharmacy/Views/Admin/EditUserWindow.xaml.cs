using System.Windows;
using MediCarePharmacy.ViewModels.Admin;

namespace MediCarePharmacy.Views.Admin;

/// <summary>
/// Modal dialog for editing permitted details of an existing staff user.
/// </summary>
public partial class EditUserWindow : Window
{
    private readonly EditUserViewModel _viewModel;

    public EditUserWindow(EditUserViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _viewModel.RequestClose += OnRequestClose;

        DataContext = _viewModel;
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        base.OnClosed(e);
    }

    private void OnRequestClose(object? sender, bool dialogResult)
    {
        DialogResult = dialogResult;
        Close();
    }
}
