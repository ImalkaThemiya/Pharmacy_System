using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Inventory;
using MediCarePharmacy.Services.Inventory;

namespace MediCarePharmacy.ViewModels.Inventory;

public enum MedicineFormMode
{
    Add,
    Edit,
    View
}

/// <summary>
/// ViewModel backing the Add, Edit, and View Medicine modal dialog.
/// Enforces client-side validation and delegates persistence to <see cref="IMedicineService"/>.
/// Stock quantities are read-only and derived exclusively from <c>medicine_batches</c>.
/// </summary>
public sealed class MedicineFormViewModel : BaseViewModel
{
    private readonly IMedicineService _medicineService;
    private readonly MedicineFormMode _mode;
    private readonly uint _medicineId;
    private readonly AsyncRelayCommand _saveCommand;

    private string _medicineCode = string.Empty;
    private MedicineCategory? _selectedCategory;
    private string _genericName = string.Empty;
    private string _brandName = string.Empty;
    private string _dosageStrength = string.Empty;
    private string _dosageForm = string.Empty;
    private string _unitOfMeasure = string.Empty;
    private string _reorderLevelText = "10";
    private string _barcode = string.Empty;
    private bool _requiresPrescription;
    private bool _isActive = true;
    private int _sellableQuantity;
    private string _timestampsSummary = string.Empty;

    private string _formError = string.Empty;
    private string _medicineCodeError = string.Empty;
    private string _categoryError = string.Empty;
    private string _genericNameError = string.Empty;
    private string _brandNameError = string.Empty;
    private string _dosageStrengthError = string.Empty;
    private string _dosageFormError = string.Empty;
    private string _unitOfMeasureError = string.Empty;
    private string _reorderLevelError = string.Empty;
    private string _barcodeError = string.Empty;

    public MedicineFormViewModel(
        IMedicineService medicineService,
        IEnumerable<MedicineCategory> categories,
        MedicineFormMode mode,
        Medicine? existingMedicine = null,
        int sellableQuantity = 0)
    {
        _medicineService = medicineService ?? throw new ArgumentNullException(nameof(medicineService));
        _mode = mode;

        Categories = new ObservableCollection<MedicineCategory>(categories ?? Array.Empty<MedicineCategory>());
        DosageFormSuggestions = new ObservableCollection<string>
        {
            "Tablet", "Capsule", "Syrup", "Suspension", "Injection",
            "Inhaler", "Cream", "Ointment", "Drops", "Powder", "Suppository"
        };
        UnitOfMeasureSuggestions = new ObservableCollection<string>
        {
            "Tablet", "Capsule", "Bottle", "Strip", "Box",
            "Inhaler", "Tube", "Vial", "Ampoule", "Sachet"
        };

        _sellableQuantity = sellableQuantity;

        if (existingMedicine is not null)
        {
            _medicineId = existingMedicine.MedicineId;
            _medicineCode = existingMedicine.MedicineCode;
            _selectedCategory = Categories.FirstOrDefault(c => c.CategoryId == existingMedicine.CategoryId);
            _genericName = existingMedicine.GenericName;
            _brandName = existingMedicine.BrandName;
            _dosageStrength = existingMedicine.DosageStrength;
            _dosageForm = existingMedicine.DosageForm;
            _unitOfMeasure = existingMedicine.UnitOfMeasure;
            _reorderLevelText = existingMedicine.ReorderLevel.ToString(CultureInfo.InvariantCulture);
            _barcode = existingMedicine.Barcode ?? string.Empty;
            _requiresPrescription = existingMedicine.RequiresPrescription;
            _isActive = existingMedicine.IsActive;
            _timestampsSummary = $"Created: {existingMedicine.CreatedAt:yyyy-MM-dd HH:mm}  ·  Updated: {existingMedicine.UpdatedAt:yyyy-MM-dd HH:mm}";
        }

        PageTitle = _mode switch
        {
            MedicineFormMode.Add => "Add Medicine",
            MedicineFormMode.Edit => "Edit Medicine",
            _ => "Medicine Details"
        };

        PageSubtitle = _mode switch
        {
            MedicineFormMode.Add => "Register a new medicine in the master catalog. Batch stock is added separately via Purchases or Inventory.",
            MedicineFormMode.Edit => "Update catalog attributes. Stock quantities remain derived from active medicine batches.",
            _ => "Read-only medicine catalog record and live derived sellable stock."
        };

        _saveCommand = new AsyncRelayCommand(SaveAsync, () => IsEditable && !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public ObservableCollection<MedicineCategory> Categories { get; }

    public ObservableCollection<string> DosageFormSuggestions { get; }

    public ObservableCollection<string> UnitOfMeasureSuggestions { get; }

    public bool IsEditable => _mode != MedicineFormMode.View;

    public bool IsReadOnly => _mode == MedicineFormMode.View;

    public bool ShowMetadataSummary => _mode != MedicineFormMode.Add;

    public string SaveButtonText => _mode == MedicineFormMode.Add ? "Add Medicine" : "Save Changes";

    public string CancelButtonText => IsReadOnly ? "Close" : "Cancel";

    public string StatusBadgeText => _isActive ? "Active" : "Inactive";

    public string StatusBadgeState => _isActive ? "Success" : "Neutral";

    public int SellableQuantity => _sellableQuantity;

    public string TimestampsSummary => _timestampsSummary;

    public string MedicineCode
    {
        get => _medicineCode;
        set
        {
            if (SetProperty(ref _medicineCode, value))
            {
                MedicineCodeError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public MedicineCategory? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                CategoryError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string GenericName
    {
        get => _genericName;
        set
        {
            if (SetProperty(ref _genericName, value))
            {
                GenericNameError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string BrandName
    {
        get => _brandName;
        set
        {
            if (SetProperty(ref _brandName, value))
            {
                BrandNameError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string DosageStrength
    {
        get => _dosageStrength;
        set
        {
            if (SetProperty(ref _dosageStrength, value))
            {
                DosageStrengthError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string DosageForm
    {
        get => _dosageForm;
        set
        {
            if (SetProperty(ref _dosageForm, value))
            {
                DosageFormError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string UnitOfMeasure
    {
        get => _unitOfMeasure;
        set
        {
            if (SetProperty(ref _unitOfMeasure, value))
            {
                UnitOfMeasureError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string ReorderLevelText
    {
        get => _reorderLevelText;
        set
        {
            if (SetProperty(ref _reorderLevelText, value))
            {
                ReorderLevelError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public string Barcode
    {
        get => _barcode;
        set
        {
            if (SetProperty(ref _barcode, value))
            {
                BarcodeError = string.Empty;
                FormError = string.Empty;
            }
        }
    }

    public bool RequiresPrescription
    {
        get => _requiresPrescription;
        set => SetProperty(ref _requiresPrescription, value);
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

    public string MedicineCodeError { get => _medicineCodeError; private set => SetProperty(ref _medicineCodeError, value); }
    public string CategoryError { get => _categoryError; private set => SetProperty(ref _categoryError, value); }
    public string GenericNameError { get => _genericNameError; private set => SetProperty(ref _genericNameError, value); }
    public string BrandNameError { get => _brandNameError; private set => SetProperty(ref _brandNameError, value); }
    public string DosageStrengthError { get => _dosageStrengthError; private set => SetProperty(ref _dosageStrengthError, value); }
    public string DosageFormError { get => _dosageFormError; private set => SetProperty(ref _dosageFormError, value); }
    public string UnitOfMeasureError { get => _unitOfMeasureError; private set => SetProperty(ref _unitOfMeasureError, value); }
    public string ReorderLevelError { get => _reorderLevelError; private set => SetProperty(ref _reorderLevelError, value); }
    public string BarcodeError { get => _barcodeError; private set => SetProperty(ref _barcodeError, value); }

    public ICommand SaveCommand => _saveCommand;

    private async Task SaveAsync()
    {
        if (!IsEditable)
        {
            return;
        }

        if (!TryValidate(out uint parsedReorderLevel))
        {
            return;
        }

        IsBusy = true;
        _saveCommand.RaiseCanExecuteChanged();
        FormError = string.Empty;

        try
        {
            Medicine model = new()
            {
                MedicineId = _medicineId,
                MedicineCode = MedicineCode.Trim(),
                CategoryId = SelectedCategory!.CategoryId,
                GenericName = GenericName.Trim(),
                BrandName = BrandName.Trim(),
                DosageStrength = DosageStrength.Trim(),
                DosageForm = DosageForm.Trim(),
                UnitOfMeasure = UnitOfMeasure.Trim(),
                ReorderLevel = parsedReorderLevel,
                RequiresPrescription = RequiresPrescription,
                Barcode = string.IsNullOrWhiteSpace(Barcode) ? null : Barcode.Trim(),
                IsActive = _isActive
            };

            if (_mode == MedicineFormMode.Add)
            {
                await _medicineService.CreateAsync(model);
            }
            else if (_mode == MedicineFormMode.Edit)
            {
                await _medicineService.UpdateAsync(model);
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
            FormError = $"Unable to save medicine: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _saveCommand.RaiseCanExecuteChanged();
        }
    }

    private bool TryValidate(out uint reorderLevel)
    {
        bool isValid = true;
        reorderLevel = 0;

        string code = MedicineCode.Trim();
        if (code.Length == 0)
        {
            MedicineCodeError = "Medicine Code is required.";
            isValid = false;
        }
        else if (code.Length > MedicineService.MaxMedicineCodeLength)
        {
            MedicineCodeError = $"Maximum {MedicineService.MaxMedicineCodeLength} characters.";
            isValid = false;
        }

        if (SelectedCategory is null || SelectedCategory.CategoryId == 0)
        {
            CategoryError = "Select a valid category.";
            isValid = false;
        }

        string generic = GenericName.Trim();
        if (generic.Length == 0)
        {
            GenericNameError = "Generic Name is required.";
            isValid = false;
        }
        else if (generic.Length > MedicineService.MaxGenericNameLength)
        {
            GenericNameError = $"Maximum {MedicineService.MaxGenericNameLength} characters.";
            isValid = false;
        }

        string brand = BrandName.Trim();
        if (brand.Length == 0)
        {
            BrandNameError = "Brand Name is required.";
            isValid = false;
        }
        else if (brand.Length > MedicineService.MaxBrandNameLength)
        {
            BrandNameError = $"Maximum {MedicineService.MaxBrandNameLength} characters.";
            isValid = false;
        }

        string strength = DosageStrength.Trim();
        if (strength.Length == 0)
        {
            DosageStrengthError = "Dosage Strength is required.";
            isValid = false;
        }
        else if (strength.Length > MedicineService.MaxDosageStrengthLength)
        {
            DosageStrengthError = $"Maximum {MedicineService.MaxDosageStrengthLength} characters.";
            isValid = false;
        }

        string form = DosageForm.Trim();
        if (form.Length == 0)
        {
            DosageFormError = "Dosage Form is required.";
            isValid = false;
        }
        else if (form.Length > MedicineService.MaxDosageFormLength)
        {
            DosageFormError = $"Maximum {MedicineService.MaxDosageFormLength} characters.";
            isValid = false;
        }

        string unit = UnitOfMeasure.Trim();
        if (unit.Length == 0)
        {
            UnitOfMeasureError = "Unit of Measure is required.";
            isValid = false;
        }
        else if (unit.Length > MedicineService.MaxUnitOfMeasureLength)
        {
            UnitOfMeasureError = $"Maximum {MedicineService.MaxUnitOfMeasureLength} characters.";
            isValid = false;
        }

        if (!uint.TryParse(ReorderLevelText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out reorderLevel)
            || reorderLevel > MedicineService.MaxReorderLevel)
        {
            ReorderLevelError = $"Enter a whole number between 0 and {MedicineService.MaxReorderLevel:N0}.";
            isValid = false;
        }

        string barcode = Barcode.Trim();
        if (barcode.Length > MedicineService.MaxBarcodeLength)
        {
            BarcodeError = $"Maximum {MedicineService.MaxBarcodeLength} characters.";
            isValid = false;
        }

        if (!isValid)
        {
            FormError = "Please fix the highlighted validation errors before saving.";
        }

        return isValid;
    }
}
