using System.Windows.Input;
using MediCarePharmacy.Data;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Repositories.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Workspace host ViewModel for Member 02 — Medicines navigation destination.
/// Coordinates Medicine Catalog and Category Management sub-views and keeps category dropdowns synchronized.
/// </summary>
public sealed class MedicinesViewModel : BaseViewModel
{
    private BaseViewModel _activeSubViewModel;
    private string _activeSectionKey = "Catalog";

    public MedicinesViewModel()
        : this(CreateDefaultSubViewModels(new DefaultDenyInventoryAuthorizationProvider()))
    {
    }

    public MedicinesViewModel(IInventoryAuthorizationProvider authorizationProvider)
        : this(CreateDefaultSubViewModels(authorizationProvider ?? throw new ArgumentNullException(nameof(authorizationProvider))))
    {
    }

    public MedicinesViewModel(
        MedicineCatalogViewModel catalogViewModel,
        CategoryManagementViewModel categoriesViewModel)
    {
        PageTitle = "Medicines";
        PageSubtitle = "Master medicine catalog, categories, dosage forms, and reorder levels";

        CatalogViewModel = catalogViewModel ?? throw new ArgumentNullException(nameof(catalogViewModel));
        CategoriesViewModel = categoriesViewModel ?? throw new ArgumentNullException(nameof(categoriesViewModel));
        CategoriesViewModel.CategoriesChanged += OnCategoriesChanged;

        _activeSubViewModel = CatalogViewModel;
        SelectSectionCommand = new RelayCommand(SelectSection);
    }

    private MedicinesViewModel((MedicineCatalogViewModel Catalog, CategoryManagementViewModel Categories) pair)
        : this(pair.Catalog, pair.Categories)
    {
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

    private async void OnCategoriesChanged(object? sender, EventArgs e)
    {
        try
        {
            await CatalogViewModel.RefreshCategoriesAsync();
        }
        catch
        {
            // CatalogViewModel records any database errors on its ErrorMessage banner.
        }
    }

    private static (MedicineCatalogViewModel Catalog, CategoryManagementViewModel Categories) CreateDefaultSubViewModels(
        IInventoryAuthorizationProvider authorizationProvider)
    {
        DatabaseConnection databaseConnection = new();
        IMedicineCategoryRepository categoryRepository = new MedicineCategoryRepository(databaseConnection);
        IMedicineRepository medicineRepository = new MedicineRepository(databaseConnection);
        IMedicineCategoryService categoryService = new MedicineCategoryService(categoryRepository, authorizationProvider);
        IMedicineService medicineService = new MedicineService(medicineRepository, categoryRepository, authorizationProvider);
        IMedicineDialogService medicineDialogService = new MedicineDialogService();
        ICategoryDialogService categoryDialogService = new CategoryDialogService();
        IDialogService dialogService = new DialogService();

        MedicineCatalogViewModel catalogViewModel = new(
            medicineService,
            categoryService,
            medicineDialogService,
            dialogService,
            authorizationProvider);

        CategoryManagementViewModel categoriesViewModel = new(
            categoryService,
            categoryDialogService,
            dialogService,
            authorizationProvider);

        return (catalogViewModel, categoriesViewModel);
    }
}
