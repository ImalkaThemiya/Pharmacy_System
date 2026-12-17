using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

public sealed record CategoryFilterOption(uint? CategoryId, string DisplayName);

public sealed record ActiveStatusFilterOption(bool? IsActive, string DisplayName);

/// <summary>
/// Full MVVM ViewModel for Medicine Management (search, filter, sort, view, add, edit, and soft deactivate).
/// Enforces fail-closed RBAC through <see cref="IInventoryAuthorizationProvider"/>.
/// </summary>
public sealed class MedicineCatalogViewModel : BaseViewModel
{
    private readonly IMedicineService _medicineService;
    private readonly IMedicineCategoryService _categoryService;
    private readonly IMedicineDialogService _medicineDialogService;
    private readonly IDialogService _dialogService;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _addMedicineCommand;
    private readonly RelayCommand _viewMedicineCommand;
    private readonly RelayCommand _editMedicineCommand;
    private readonly RelayCommand _toggleActiveStatusCommand;

    private bool _isInitialized;
    private bool _suppressAutoFilter;
    private string _searchText = string.Empty;
    private CategoryFilterOption _selectedCategoryFilter;
    private ActiveStatusFilterOption _selectedStatusFilter;
    private MedicineLookupItem? _selectedMedicine;
    private string _loadingMessage = "Loading medicines...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;
    private string _recordsSummary = "0 medicines";

    public MedicineCatalogViewModel(
        IMedicineService medicineService,
        IMedicineCategoryService categoryService,
        IMedicineDialogService medicineDialogService,
        IDialogService dialogService,
        IInventoryAuthorizationProvider authorizationProvider)
    {
        _medicineService = medicineService ?? throw new ArgumentNullException(nameof(medicineService));
        _categoryService = categoryService ?? throw new ArgumentNullException(nameof(categoryService));
        _medicineDialogService = medicineDialogService ?? throw new ArgumentNullException(nameof(medicineDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _authorizationProvider = authorizationProvider ?? throw new ArgumentNullException(nameof(authorizationProvider));

        PageTitle = "Medicine Catalog";
        PageSubtitle = "Manage master medicine records, categories, dosage details, reorder levels, and active status.";

        Medicines = new ObservableCollection<MedicineLookupItem>();
        CategoryFilters = new ObservableCollection<CategoryFilterOption>
        {
            new(null, "All Categories")
        };
        StatusFilters = new ObservableCollection<ActiveStatusFilterOption>
        {
            new(true, "Active Only"),
            new(false, "Inactive Only"),
            new(null, "All Statuses")
        };

        _selectedCategoryFilter = CategoryFilters[0];
        _selectedStatusFilter = StatusFilters[0];

        _refreshCommand = new AsyncRelayCommand(RefreshAllAsync, () => !IsBusy);
        _searchCommand = new AsyncRelayCommand(LoadMedicinesAsync, () => !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => !IsBusy);
        _addMedicineCommand = new AsyncRelayCommand(AddMedicineAsync, () => !IsBusy && CanManageMedicines);
        _viewMedicineCommand = new RelayCommand(
            param => _ = ViewMedicineAsync(param as MedicineLookupItem),
            param => !IsBusy && param is MedicineLookupItem);
        _editMedicineCommand = new RelayCommand(
            param => _ = EditMedicineAsync(param as MedicineLookupItem),
            param => !IsBusy && CanManageMedicines && param is MedicineLookupItem);
        _toggleActiveStatusCommand = new RelayCommand(
            param => _ = ToggleActiveStatusAsync(param as MedicineLookupItem),
            param => !IsBusy && CanManageMedicines && param is MedicineLookupItem);
    }

    public ObservableCollection<MedicineLookupItem> Medicines { get; }

    public ObservableCollection<CategoryFilterOption> CategoryFilters { get; }

    public ObservableCollection<ActiveStatusFilterOption> StatusFilters { get; }

    public bool CanManageMedicines => _authorizationProvider.CanManageMedicines;

    public bool IsReadOnlyMode => !CanManageMedicines;

    public string AuthorizationNotice => _authorizationProvider.AccessDeniedMessage;

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public CategoryFilterOption SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedCategoryFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadMedicinesAsync();
            }
        }
    }

    public ActiveStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadMedicinesAsync();
            }
        }
    }

    public MedicineLookupItem? SelectedMedicine
    {
        get => _selectedMedicine;
        set => SetProperty(ref _selectedMedicine, value);
    }

    public string LoadingMessage
    {
        get => _loadingMessage;
        private set => SetProperty(ref _loadingMessage, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string SuccessMessage
    {
        get => _successMessage;
        private set
        {
            if (SetProperty(ref _successMessage, value))
            {
                OnPropertyChanged(nameof(HasSuccess));
            }
        }
    }

    public bool HasSuccess => !string.IsNullOrWhiteSpace(SuccessMessage);

    public bool IsEmpty => !IsBusy && Medicines.Count == 0;

    public bool HasItems => Medicines.Count > 0;

    public string EmptyStateTitle => HasActiveFilters
        ? "No Matching Medicines"
        : "No Medicines Available";

    public string EmptyStateDescription => HasActiveFilters
        ? "No medicines matched your current search or filter criteria. Clear filters to view available records."
        : "No medicines were found for the selected status. Use 'Add Medicine' once authorized to register items.";

    public string EmptyStateActionText => HasActiveFilters ? "Clear Filters" : string.Empty;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedCategoryFilter.CategoryId.HasValue ||
        SelectedStatusFilter.IsActive != true;

    public string RecordsSummary
    {
        get => _recordsSummary;
        private set => SetProperty(ref _recordsSummary, value);
    }

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand AddMedicineCommand => _addMedicineCommand;
    public ICommand ViewMedicineCommand => _viewMedicineCommand;
    public ICommand EditMedicineCommand => _editMedicineCommand;
    public ICommand ToggleActiveStatusCommand => _toggleActiveStatusCommand;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await RefreshAllAsync();
    }

    /// <summary>
    /// Refreshes the category filter dropdown and medicine rows after changes in Category Management.
    /// </summary>
    public async Task RefreshCategoriesAsync()
    {
        if (!_isInitialized)
        {
            return;
        }

        try
        {
            await LoadCategoriesCoreAsync();
            await LoadMedicinesCoreAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    public async Task RefreshAllAsync()
    {
        ClearMessages();
        SetBusy(true, "Loading medicine catalog...");

        try
        {
            await LoadCategoriesCoreAsync();
            await LoadMedicinesCoreAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task LoadMedicinesAsync()
    {
        ClearMessages();
        SetBusy(true, "Searching medicines...");

        try
        {
            await LoadMedicinesCoreAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ClearFiltersAsync()
    {
        _suppressAutoFilter = true;
        try
        {
            SearchText = string.Empty;
            SelectedCategoryFilter = CategoryFilters[0];
            SelectedStatusFilter = StatusFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }

        await LoadMedicinesAsync();
    }

    private async Task AddMedicineAsync()
    {
        ClearMessages();

        if (!CanManageMedicines)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        try
        {
            SetBusy(true, "Loading active categories...");
            IReadOnlyList<MedicineCategory> activeCategories = await _categoryService.GetAllAsync(includeInactive: false);
            SetBusy(false);

            if (activeCategories.Count == 0)
            {
                ErrorMessage = "No active medicine categories exist. Create an active category before adding medicines.";
                return;
            }

            bool saved = _medicineDialogService.ShowMedicineDialog(
                _medicineService,
                activeCategories,
                MedicineFormMode.Add);

            if (saved)
            {
                await LoadMedicinesAsync();
                SuccessMessage = "Medicine added successfully.";
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ErrorMessage = ex.Message;
        }
    }

    private async Task ViewMedicineAsync(MedicineLookupItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearMessages();

        try
        {
            SetBusy(true, "Loading medicine details...");
            Medicine? fullMedicine = await _medicineService.GetByIdAsync(item.MedicineId);
            IReadOnlyList<MedicineCategory> allCategories = await _categoryService.GetAllAsync(includeInactive: true);
            SetBusy(false);

            if (fullMedicine is null)
            {
                ErrorMessage = $"Medicine '{item.MedicineCode}' could not be found. Refreshing list.";
                await LoadMedicinesAsync();
                return;
            }

            _medicineDialogService.ShowMedicineDialog(
                _medicineService,
                allCategories,
                MedicineFormMode.View,
                fullMedicine,
                item.SellableQuantity);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ErrorMessage = ex.Message;
        }
    }

    private async Task EditMedicineAsync(MedicineLookupItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearMessages();

        if (!CanManageMedicines)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        try
        {
            SetBusy(true, "Loading medicine for editing...");
            Medicine? fullMedicine = await _medicineService.GetByIdAsync(item.MedicineId);
            IReadOnlyList<MedicineCategory> categories = await _categoryService.GetAllAsync(includeInactive: false);
            List<MedicineCategory> selectableCategories = categories.ToList();

            if (fullMedicine is not null && selectableCategories.All(c => c.CategoryId != fullMedicine.CategoryId))
            {
                IReadOnlyList<MedicineCategory> allCategories = await _categoryService.GetAllAsync(includeInactive: true);
                MedicineCategory? currentCategory = allCategories.FirstOrDefault(c => c.CategoryId == fullMedicine.CategoryId);
                if (currentCategory is not null)
                {
                    selectableCategories.Add(currentCategory);
                }
            }

            SetBusy(false);

            if (fullMedicine is null)
            {
                ErrorMessage = $"Medicine '{item.MedicineCode}' could not be found. Refreshing list.";
                await LoadMedicinesAsync();
                return;
            }

            bool saved = _medicineDialogService.ShowMedicineDialog(
                _medicineService,
                selectableCategories,
                MedicineFormMode.Edit,
                fullMedicine,
                item.SellableQuantity);

            if (saved)
            {
                await LoadMedicinesAsync();
                SuccessMessage = $"Medicine '{item.MedicineCode}' updated successfully.";
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ErrorMessage = ex.Message;
        }
    }

    private async Task ToggleActiveStatusAsync(MedicineLookupItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearMessages();

        if (!CanManageMedicines)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        bool targetActive = !item.IsActive;
        string actionTitle = targetActive ? "Reactivate Medicine" : "Deactivate Medicine";
        string actionVerb = targetActive ? "Reactivate" : "Deactivate";
        string message = targetActive
            ? $"Reactivate '{item.BrandName} ({item.MedicineCode})' so it becomes available again for purchases and sales?"
            : $"Deactivate '{item.BrandName} ({item.MedicineCode})'? Existing historical invoices, purchases, and batch records will be preserved, and the medicine will no longer appear for new transactions.";

        bool confirmed = _dialogService.Confirm(
            title: actionTitle,
            message: message,
            confirmText: actionVerb,
            cancelText: "Cancel",
            isDestructive: !targetActive);

        if (!confirmed)
        {
            return;
        }

        SetBusy(true, targetActive ? "Reactivating medicine..." : "Deactivating medicine...");

        try
        {
            await _medicineService.SetActiveStatusAsync(item.MedicineId, targetActive);
            await LoadMedicinesCoreAsync();
            SuccessMessage = targetActive
                ? $"Medicine '{item.MedicineCode}' reactivated."
                : $"Medicine '{item.MedicineCode}' deactivated.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task LoadCategoriesCoreAsync()
    {
        uint? previousCategoryId = SelectedCategoryFilter.CategoryId;
        IReadOnlyList<MedicineCategory> categories = await _categoryService.GetAllAsync(includeInactive: false);

        _suppressAutoFilter = true;
        try
        {
            CategoryFilters.Clear();
            CategoryFilters.Add(new CategoryFilterOption(null, "All Categories"));
            foreach (MedicineCategory category in categories)
            {
                CategoryFilters.Add(new CategoryFilterOption(category.CategoryId, category.CategoryName));
            }

            SelectedCategoryFilter = CategoryFilters.FirstOrDefault(c => c.CategoryId == previousCategoryId)
                ?? CategoryFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }
    }

    private async Task LoadMedicinesCoreAsync()
    {
        IReadOnlyList<MedicineLookupItem> results = await _medicineService.SearchAsync(
            searchTerm: SearchText,
            categoryId: SelectedCategoryFilter.CategoryId,
            isActiveFilter: SelectedStatusFilter.IsActive);

        Medicines.Clear();
        foreach (MedicineLookupItem item in results)
        {
            Medicines.Add(item);
        }

        RecordsSummary = results.Count == 1
            ? "1 medicine"
            : $"{results.Count} medicines";

        NotifyListStateChanged();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            LoadingMessage = message;
        }

        IsBusy = busy;
        NotifyListStateChanged();
        RaiseAllCommandsCanExecuteChanged();
    }

    private void ClearMessages()
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
    }

    private void NotifyListStateChanged()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        OnPropertyChanged(nameof(EmptyStateActionText));
    }

    private void RaiseAllCommandsCanExecuteChanged()
    {
        _refreshCommand.RaiseCanExecuteChanged();
        _searchCommand.RaiseCanExecuteChanged();
        _clearFiltersCommand.RaiseCanExecuteChanged();
        _addMedicineCommand.RaiseCanExecuteChanged();
        _viewMedicineCommand.RaiseCanExecuteChanged();
        _editMedicineCommand.RaiseCanExecuteChanged();
        _toggleActiveStatusCommand.RaiseCanExecuteChanged();
    }
}
