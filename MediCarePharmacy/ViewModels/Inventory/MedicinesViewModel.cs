using System.Windows.Input;
using MediCarePharmacy.Helpers;

namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Workspace host ViewModel for Member 02 — Medicines navigation destination.
/// Coordinates Medicine Catalog and Category Management sub-views.
/// </summary>
public sealed class MedicinesViewModel : BaseViewModel
{
    private BaseViewModel _activeSubViewModel;
    private string _activeSectionKey = "Catalog";

    public MedicinesViewModel()
    {
        PageTitle = "Medicines";
        PageSubtitle = "Master medicine catalog, categories, dosage forms, and reorder levels";

        CatalogViewModel = new MedicineCatalogViewModel();
        CategoriesViewModel = new CategoryManagementViewModel();
        _activeSubViewModel = CatalogViewModel;

        SelectSectionCommand = new RelayCommand(SelectSection);
    }

    public MedicineCatalogViewModel CatalogViewModel { get; }

    public CategoryManagementViewModel CategoriesViewModel { get; }

    public ICommand SelectSectionCommand { get; }

    public BaseViewModel ActiveSubViewModel
    {
        get => _activeSubViewModel;
        private set => SetProperty(ref _activeSubViewModel, value);
    }

    public string ActiveSectionKey
    {
        get => _activeSectionKey;
        private set => SetProperty(ref _activeSectionKey, value);
    }

    private void SelectSection(object? parameter)
    {
        if (parameter is not string key)
        {
            return;
        }

        ActiveSectionKey = key;
        ActiveSubViewModel = key switch
        {
            "Categories" => CategoriesViewModel,
            _ => CatalogViewModel
        };
    }
}
