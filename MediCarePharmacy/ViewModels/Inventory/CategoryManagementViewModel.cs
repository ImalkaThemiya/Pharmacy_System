using System.Collections.ObjectModel;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Inventory;
using MediCarePharmacy.Services.Inventory.Contracts;

namespace MediCarePharmacy.ViewModels.Inventory;

/// <summary>
/// Full MVVM ViewModel for Medicine Category Management (search, status filter, view, add, edit,
/// and soft deactivation). Notifies listeners via <see cref="CategoriesChanged"/> so medicine
/// dropdowns remain synchronized after mutations.
/// </summary>
public sealed class CategoryManagementViewModel : BaseViewModel
{
    private readonly IMedicineCategoryService _categoryService;
    private readonly ICategoryDialogService _categoryDialogService;
    private readonly IDialogService _dialogService;
    private readonly IInventoryAuthorizationProvider _authorizationProvider;

    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _searchCommand;
    private readonly AsyncRelayCommand _clearFiltersCommand;
    private readonly AsyncRelayCommand _addCategoryCommand;
    private readonly RelayCommand _viewCategoryCommand;
    private readonly RelayCommand _editCategoryCommand;
    private readonly RelayCommand _toggleActiveStatusCommand;

    private bool _isInitialized;
    private bool _suppressAutoFilter;
    private string _searchText = string.Empty;
    private ActiveStatusFilterOption _selectedStatusFilter;
    private MedicineCategorySummaryItem? _selectedCategory;
    private string _loadingMessage = "Loading categories...";
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;
    private string _recordsSummary = "0 categories";

    public CategoryManagementViewModel(
        IMedicineCategoryService categoryService,
        ICategoryDialogService categoryDialogService,
        IDialogService dialogService,
        IInventoryAuthorizationProvider authorizationProvider)
    {
        _categoryService = categoryService ?? throw new ArgumentNullException(nameof(categoryService));
        _categoryDialogService = categoryDialogService ?? throw new ArgumentNullException(nameof(categoryDialogService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _authorizationProvider = authorizationProvider ?? throw new ArgumentNullException(nameof(authorizationProvider));

        PageTitle = "Medicine Categories";
        PageSubtitle = "Organize therapeutic classifications for medicines and inventory valuation reports.";

        Categories = new ObservableCollection<MedicineCategorySummaryItem>();
        StatusFilters = new ObservableCollection<ActiveStatusFilterOption>
        {
            new(true, "Active Only"),
            new(false, "Inactive Only"),
            new(null, "All Statuses")
        };
        _selectedStatusFilter = StatusFilters[0];

        _refreshCommand = new AsyncRelayCommand(LoadCategoriesAsync, () => !IsBusy);
        _searchCommand = new AsyncRelayCommand(LoadCategoriesAsync, () => !IsBusy);
        _clearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync, () => !IsBusy);
        _addCategoryCommand = new AsyncRelayCommand(AddCategoryAsync, () => !IsBusy && CanManageCategories);
        _viewCategoryCommand = new RelayCommand(
            param => _ = ViewCategoryAsync(param as MedicineCategorySummaryItem),
            param => !IsBusy && param is MedicineCategorySummaryItem);
        _editCategoryCommand = new RelayCommand(
            param => _ = EditCategoryAsync(param as MedicineCategorySummaryItem),
            param => !IsBusy && CanManageCategories && param is MedicineCategorySummaryItem);
        _toggleActiveStatusCommand = new RelayCommand(
            param => _ = ToggleActiveStatusAsync(param as MedicineCategorySummaryItem),
            param => !IsBusy && CanManageCategories && param is MedicineCategorySummaryItem);
    }

    /// <summary>
    /// Raised whenever a category is created, edited, deactivated, or reactivated
    /// so dependent medicine category dropdowns refresh automatically.
    /// </summary>
    public event EventHandler? CategoriesChanged;

    public ObservableCollection<MedicineCategorySummaryItem> Categories { get; }

    public ObservableCollection<ActiveStatusFilterOption> StatusFilters { get; }

    public bool CanManageCategories => _authorizationProvider.CanManageCategories;

    public bool IsReadOnlyMode => !CanManageCategories;

    public string AuthorizationNotice => _authorizationProvider.AccessDeniedMessage;

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public ActiveStatusFilterOption SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (value is not null && SetProperty(ref _selectedStatusFilter, value) && _isInitialized && !_suppressAutoFilter)
            {
                _ = LoadCategoriesAsync();
            }
        }
    }

    public MedicineCategorySummaryItem? SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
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

    public bool IsEmpty => !IsBusy && Categories.Count == 0;

    public bool HasItems => Categories.Count > 0;

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        SelectedStatusFilter.IsActive != true;

    public string EmptyStateTitle => HasActiveFilters
        ? "No Matching Categories"
        : "No Categories Available";

    public string EmptyStateDescription => HasActiveFilters
        ? "No medicine categories matched your search or status filter. Clear filters to view available categories."
        : "No categories were found for the selected status. Use 'Add Category' once authorized to create one.";

    public string EmptyStateActionText => HasActiveFilters ? "Clear Filters" : string.Empty;

    public string RecordsSummary
    {
        get => _recordsSummary;
        private set => SetProperty(ref _recordsSummary, value);
    }

    public ICommand RefreshCommand => _refreshCommand;
    public ICommand SearchCommand => _searchCommand;
    public ICommand ClearFiltersCommand => _clearFiltersCommand;
    public ICommand AddCategoryCommand => _addCategoryCommand;
    public ICommand ViewCategoryCommand => _viewCategoryCommand;
    public ICommand EditCategoryCommand => _editCategoryCommand;
    public ICommand ToggleActiveStatusCommand => _toggleActiveStatusCommand;

    public async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        await LoadCategoriesAsync();
    }

    public async Task LoadCategoriesAsync()
    {
        ClearMessages();
        SetBusy(true, "Loading medicine categories...");

        try
        {
            await LoadCategoriesCoreAsync();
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
            SelectedStatusFilter = StatusFilters[0];
        }
        finally
        {
            _suppressAutoFilter = false;
        }

        await LoadCategoriesAsync();
    }

    private async Task AddCategoryAsync()
    {
        ClearMessages();

        if (!CanManageCategories)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        try
        {
            bool saved = _categoryDialogService.ShowCategoryDialog(
                _categoryService,
                CategoryFormMode.Add);

            if (saved)
            {
                await LoadCategoriesAsync();
                SuccessMessage = "Category added successfully.";
                CategoriesChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private async Task ViewCategoryAsync(MedicineCategorySummaryItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearMessages();

        try
        {
            SetBusy(true, "Loading category details...");
            MedicineCategory? category = await _categoryService.GetByIdAsync(item.CategoryId);
            SetBusy(false);

            if (category is null)
            {
                ErrorMessage = $"Category '{item.CategoryName}' could not be found. Refreshing list.";
                await LoadCategoriesAsync();
                return;
            }

            _categoryDialogService.ShowCategoryDialog(
                _categoryService,
                CategoryFormMode.View,
                category,
                item.AssignedMedicineCount);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ErrorMessage = ex.Message;
        }
    }

    private async Task EditCategoryAsync(MedicineCategorySummaryItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearMessages();

        if (!CanManageCategories)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        try
        {
            SetBusy(true, "Loading category for editing...");
            MedicineCategory? category = await _categoryService.GetByIdAsync(item.CategoryId);
            SetBusy(false);

            if (category is null)
            {
                ErrorMessage = $"Category '{item.CategoryName}' could not be found. Refreshing list.";
                await LoadCategoriesAsync();
                return;
            }

            bool saved = _categoryDialogService.ShowCategoryDialog(
                _categoryService,
                CategoryFormMode.Edit,
                category,
                item.AssignedMedicineCount);

            if (saved)
            {
                await LoadCategoriesAsync();
                SuccessMessage = $"Category '{item.CategoryName}' updated successfully.";
                CategoriesChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ErrorMessage = ex.Message;
        }
    }

    private async Task ToggleActiveStatusAsync(MedicineCategorySummaryItem? item)
    {
        if (item is null)
        {
            return;
        }

        ClearMessages();

        if (!CanManageCategories)
        {
            ErrorMessage = AuthorizationNotice;
            return;
        }

        bool targetActive = !item.IsActive;
        string actionTitle = targetActive ? "Reactivate Category" : "Deactivate Category";
        string actionVerb = targetActive ? "Reactivate" : "Deactivate";

        string assignedNotice = item.AssignedMedicineCount > 0
            ? $" It currently has {item.AssignedMedicineCount} assigned medicine(s); those records will remain intact, and the category will no longer be selectable for new medicines."
            : " It will no longer appear in active category selection dropdowns.";

        string message = targetActive
            ? $"Reactivate category '{item.CategoryName}' so it becomes available again in medicine category dropdowns?"
            : $"Deactivate category '{item.CategoryName}'?{assignedNotice}";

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

        SetBusy(true, targetActive ? "Reactivating category..." : "Deactivating category...");

        try
        {
            await _categoryService.SetActiveStatusAsync(item.CategoryId, targetActive);
            await LoadCategoriesCoreAsync();
            SuccessMessage = targetActive
                ? $"Category '{item.CategoryName}' reactivated."
                : $"Category '{item.CategoryName}' deactivated.";
            CategoriesChanged?.Invoke(this, EventArgs.Empty);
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
        IReadOnlyList<MedicineCategorySummaryItem> results = await _categoryService.SearchSummariesAsync(
            searchTerm: SearchText,
            isActiveFilter: SelectedStatusFilter.IsActive);

        Categories.Clear();
        foreach (MedicineCategorySummaryItem item in results)
        {
            Categories.Add(item);
        }

        RecordsSummary = results.Count == 1
            ? "1 category"
            : $"{results.Count} categories";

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
        _addCategoryCommand.RaiseCanExecuteChanged();
        _viewCategoryCommand.RaiseCanExecuteChanged();
        _editCategoryCommand.RaiseCanExecuteChanged();
        _toggleActiveStatusCommand.RaiseCanExecuteChanged();
    }
}
