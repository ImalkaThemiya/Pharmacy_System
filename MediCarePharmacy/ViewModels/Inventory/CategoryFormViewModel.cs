using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Inventory;

namespace MediCarePharmacy.ViewModels.Inventory;

public enum CategoryFormMode
{
    Add,
    Edit,
    View
}

/// <summary>
/// ViewModel backing the Add, Edit, and View Medicine Category modal dialog.
/// </summary>
public sealed class CategoryFormViewModel : BaseViewModel
{
    private readonly IMedicineCategoryService _categoryService;
    private readonly CategoryFormMode _mode;
    private readonly uint _categoryId;
    private readonly AsyncRelayCommand _saveCommand;

    private string _categoryName = string.Empty;
    private string _description = string.Empty;
    private bool _isActive = true;
    private int _assignedMedicineCount;
    private string _timestampsSummary = string.Empty;

    private string _formError = string.Empty;
    private string _categoryNameError = string.Empty;
    private string _descriptionError = string.Empty;

    public CategoryFormViewModel(
        IMedicineCategoryService categoryService,
        CategoryFormMode mode,
        MedicineCategory? existingCategory = null,
        int assignedMedicineCount = 0)
    {
        _categoryService = categoryService ?? throw new ArgumentNullException(nameof(categoryService));
        _mode = mode;
        _assignedMedicineCount = assignedMedicineCount;

        if (existingCategory is not null)
        {
            _categoryId = existingCategory.CategoryId;
            _categoryName = existingCategory.CategoryName;
            _description = existingCategory.Description ?? string.Empty;
            _isActive = existingCategory.IsActive;
            _timestampsSummary = $"Created: {existingCategory.CreatedAt:yyyy-MM-dd HH:mm}  ·  Updated: {existingCategory.UpdatedAt:yyyy-MM-dd HH:mm}";
        }

        PageTitle = _mode switch
        {
            CategoryFormMode.Add => "Add Category",
            CategoryFormMode.Edit => "Edit Category",
            _ => "Category Details"
        };

        PageSubtitle = _mode switch
        {
            CategoryFormMode.Add => "Create a new therapeutic classification for organizing medicines.",
            CategoryFormMode.Edit => "Update category name or description. Existing medicine assignments are preserved.",
            _ => "Read-only medicine category details and assignment summary."
        };

        _saveCommand = new AsyncRelayCommand(SaveAsync, () => IsEditable && !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public bool IsEditable => _mode != CategoryFormMode.View;

    public bool IsReadOnly => _mode == CategoryFormMode.View;

    public bool ShowMetadataSummary => _mode != CategoryFormMode.Add;

    public string SaveButtonText => _mode == CategoryFormMode.Add ? "Add Category" : "Save Changes";

    public string CancelButtonText => IsReadOnly ? "Close" : "Cancel";

    public string StatusBadgeText => _isActive ? "Active" : "Inactive";

    public string StatusBadgeState => _isActive ? "Success" : "Neutral";

    public int AssignedMedicineCount => _assignedMedicineCount;

    public string TimestampsSummary => _timestampsSummary;

    public string CategoryName
    {
        get => _categoryName;
        set
        {
            if (SetProperty(ref _categoryName, value))
            {
                CategoryNameError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string Description
    {
        get => _description;
        set
        {
            if (SetProperty(ref _description, value))
            {
                DescriptionError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string FormError
    {
        get => _formError;
        private set
        {
            if (SetProperty(ref _formError, value))
            {
                OnPropertyChanged(nameof(HasFormError));
            }
        }
    }

    public bool HasFormError => !string.IsNullOrWhiteSpace(FormError);

    public string CategoryNameError
    {
        get => _categoryNameError;
        private set => SetProperty(ref _categoryNameError, value);
    }

    public string DescriptionError
    {
        get => _descriptionError;
        private set => SetProperty(ref _descriptionError, value);
    }

    public ICommand SaveCommand => _saveCommand;

    private async Task SaveAsync()
    {
        if (!IsEditable)
        {
            return;
        }

        if (!Validate())
        {
            return;
        }

        IsBusy = true;
        _saveCommand.RaiseCanExecuteChanged();
        FormError = string.Empty;

        try
        {
            MedicineCategory category = new()
            {
                CategoryId = _categoryId,
                CategoryName = CategoryName.Trim(),
                Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                IsActive = _isActive
            };

            if (_mode == CategoryFormMode.Add)
            {
                await _categoryService.CreateAsync(category);
            }
            else if (_mode == CategoryFormMode.Edit)
            {
                await _categoryService.UpdateAsync(category);
            }

            RequestClose?.Invoke(this, true);
        }
        catch (UnauthorizedAccessException ex)
        {
            FormError = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            FormError = ex.Message;
        }
        catch (Exception ex)
        {
            FormError = $"Unable to save category: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _saveCommand.RaiseCanExecuteChanged();
        }
    }

    private bool Validate()
    {
        bool isValid = true;

        string name = CategoryName.Trim();
        if (name.Length == 0)
        {
            CategoryNameError = "Category Name is required.";
            isValid = false;
        }
        else if (name.Length > MedicineCategoryService.MaxCategoryNameLength)
        {
            CategoryNameError = $"Maximum {MedicineCategoryService.MaxCategoryNameLength} characters.";
            isValid = false;
        }

        string description = Description.Trim();
        if (description.Length > MedicineCategoryService.MaxDescriptionLength)
        {
            DescriptionError = $"Maximum {MedicineCategoryService.MaxDescriptionLength} characters.";
            isValid = false;
        }

        if (!isValid)
        {
            FormError = "Please correct the highlighted validation errors before saving.";
        }

        return isValid;
    }
}
