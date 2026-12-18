using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Purchasing;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Purchasing;

namespace MediCarePharmacy.ViewModels.Purchasing;

public enum SupplierFormMode
{
    Add = 0,
    Edit = 1
}

/// <summary>
/// ViewModel backing the Add New Supplier and Edit Supplier modal dialog.
/// Enforces client-side field validation, delegates persistence to <see cref="ISupplierService"/>,
/// tracks unsaved edits via <see cref="IUnsavedChangesAware"/>, and preserves entered inputs on failure.
/// </summary>
public sealed class SupplierFormViewModel : BaseViewModel, IUnsavedChangesAware
{
    private readonly ISupplierService _supplierService;
    private readonly SupplierFormMode _mode;
    private readonly uint _supplierId;
    private readonly DateTime? _expectedUpdatedAt;
    private readonly bool _isActive;

    private readonly string _initialSupplierCode;
    private readonly string _initialSupplierName;
    private readonly string _initialContactPerson;
    private readonly string _initialPhone;
    private readonly string _initialEmail;
    private readonly string _initialAddress;

    private readonly AsyncRelayCommand _saveCommand;
    private readonly RelayCommand _cancelCommand;

    private string _supplierCode;
    private string _supplierName;
    private string _contactPerson;
    private string _phone;
    private string _email;
    private string _address;

    private string _formError = string.Empty;
    private string _supplierCodeError = string.Empty;
    private string _supplierNameError = string.Empty;
    private string _contactPersonError = string.Empty;
    private string _phoneError = string.Empty;
    private string _emailError = string.Empty;
    private string _addressError = string.Empty;

    private bool _savedSuccessfully;

    public SupplierFormViewModel(
        ISupplierService supplierService,
        SupplierFormMode mode,
        Supplier? existingSupplier = null)
    {
        _supplierService = supplierService ?? throw new ArgumentNullException(nameof(supplierService));
        _mode = mode;

        if (_mode == SupplierFormMode.Edit)
        {
            ArgumentNullException.ThrowIfNull(existingSupplier);
            _supplierId = existingSupplier.SupplierId;
            _expectedUpdatedAt = existingSupplier.UpdatedAt;
            _isActive = existingSupplier.IsActive;
            _initialSupplierCode = existingSupplier.SupplierCode;
            _initialSupplierName = existingSupplier.SupplierName;
            _initialContactPerson = existingSupplier.ContactPerson ?? string.Empty;
            _initialPhone = existingSupplier.Phone;
            _initialEmail = existingSupplier.Email ?? string.Empty;
            _initialAddress = existingSupplier.Address ?? string.Empty;
        }
        else
        {
            _isActive = true;
            _initialSupplierCode = string.Empty;
            _initialSupplierName = string.Empty;
            _initialContactPerson = string.Empty;
            _initialPhone = string.Empty;
            _initialEmail = string.Empty;
            _initialAddress = string.Empty;
        }

        _supplierCode = _initialSupplierCode;
        _supplierName = _initialSupplierName;
        _contactPerson = _initialContactPerson;
        _phone = _initialPhone;
        _email = _initialEmail;
        _address = _initialAddress;

        PageTitle = _mode == SupplierFormMode.Add ? "Add New Supplier" : "Edit Supplier";
        PageSubtitle = _mode == SupplierFormMode.Add
            ? "Register a pharmaceutical supplier for purchasing and batch receiving."
            : "Update supplier profile and contact information. Historical purchase records remain preserved.";

        _saveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        _cancelCommand = new RelayCommand(ExecuteCancel, () => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public bool IsEditMode => _mode == SupplierFormMode.Edit;

    public bool IsActive => _isActive;

    public string StatusBadgeText => _mode == SupplierFormMode.Add
        ? "Active (Default)"
        : (_isActive ? "Active" : "Inactive");

    public string StatusBadgeState => _isActive ? "Success" : "Neutral";

    public string StatusHelpNote => _mode == SupplierFormMode.Add
        ? "New suppliers are created as Active and immediately available for purchase orders."
        : "Supplier activation/deactivation is managed from the Supplier Directory actions while preserving all purchase history.";

    public string LoadingMessage => _mode == SupplierFormMode.Add
        ? "Creating supplier..."
        : "Saving supplier changes...";

    public string SupplierCode
    {
        get => _supplierCode;
        set
        {
            if (SetProperty(ref _supplierCode, value))
            {
                SupplierCodeError = string.Empty;
                FormError = string.Empty;
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }
        }
    }

    public string SupplierName
    {
        get => _supplierName;
        set
        {
            if (SetProperty(ref _supplierName, value))
            {
                SupplierNameError = string.Empty;
                FormError = string.Empty;
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }
        }
    }

    public string ContactPerson
    {
        get => _contactPerson;
        set
        {
            if (SetProperty(ref _contactPerson, value))
            {
                ContactPersonError = string.Empty;
                FormError = string.Empty;
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }
        }
    }

    public string Phone
    {
        get => _phone;
        set
        {
            if (SetProperty(ref _phone, value))
            {
                PhoneError = string.Empty;
                FormError = string.Empty;
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }
        }
    }

    public string Email
    {
        get => _email;
        set
        {
            if (SetProperty(ref _email, value))
            {
                EmailError = string.Empty;
                FormError = string.Empty;
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }
        }
    }

    public string Address
    {
        get => _address;
        set
        {
            if (SetProperty(ref _address, value))
            {
                AddressError = string.Empty;
                FormError = string.Empty;
                OnPropertyChanged(nameof(HasUnsavedChanges));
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

    public string SupplierCodeError
    {
        get => _supplierCodeError;
        private set => SetProperty(ref _supplierCodeError, value);
    }

    public string SupplierNameError
    {
        get => _supplierNameError;
        private set => SetProperty(ref _supplierNameError, value);
    }

    public string ContactPersonError
    {
        get => _contactPersonError;
        private set => SetProperty(ref _contactPersonError, value);
    }

    public string PhoneError
    {
        get => _phoneError;
        private set => SetProperty(ref _phoneError, value);
    }

    public string EmailError
    {
        get => _emailError;
        private set => SetProperty(ref _emailError, value);
    }

    public string AddressError
    {
        get => _addressError;
        private set => SetProperty(ref _addressError, value);
    }

    public bool HasUnsavedChanges =>
        !_savedSuccessfully && (
            !string.Equals(SupplierCode, _initialSupplierCode, StringComparison.Ordinal) ||
            !string.Equals(SupplierName, _initialSupplierName, StringComparison.Ordinal) ||
            !string.Equals(ContactPerson, _initialContactPerson, StringComparison.Ordinal) ||
            !string.Equals(Phone, _initialPhone, StringComparison.Ordinal) ||
            !string.Equals(Email, _initialEmail, StringComparison.Ordinal) ||
            !string.Equals(Address, _initialAddress, StringComparison.Ordinal));

    public string? UnsavedChangesDescription =>
        _mode == SupplierFormMode.Add
            ? "Unsaved new supplier entry"
            : $"Unsaved changes to supplier '{_initialSupplierName}'";

    public ICommand SaveCommand => _saveCommand;

    public ICommand CancelCommand => _cancelCommand;

    public void DiscardUnsavedChanges()
    {
        _supplierCode = _initialSupplierCode;
        _supplierName = _initialSupplierName;
        _contactPerson = _initialContactPerson;
        _phone = _initialPhone;
        _email = _initialEmail;
        _address = _initialAddress;

        ClearErrors();
        OnPropertyChanged(nameof(SupplierCode));
        OnPropertyChanged(nameof(SupplierName));
        OnPropertyChanged(nameof(ContactPerson));
        OnPropertyChanged(nameof(Phone));
        OnPropertyChanged(nameof(Email));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private async Task SaveAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ClearErrors();

        IReadOnlyDictionary<string, string> fieldErrors = SupplierInputValidator.ValidateAndNormalize(
            SupplierCode,
            SupplierName,
            ContactPerson,
            Phone,
            Email,
            Address,
            out NormalizedSupplierInput normalized);

        if (fieldErrors.Count > 0)
        {
            ApplyFieldErrors(fieldErrors);
            FormError = "Please correct the highlighted fields before saving.";
            return;
        }

        try
        {
            SetBusyState(true);

            if (_mode == SupplierFormMode.Add)
            {
                await _supplierService.CreateAsync(new SupplierCreateRequest(
                    SupplierCode: normalized.SupplierCode,
                    SupplierName: normalized.SupplierName,
                    ContactPerson: normalized.ContactPerson,
                    Phone: normalized.Phone,
                    Email: normalized.Email,
                    Address: normalized.Address));
            }
            else
            {
                await _supplierService.UpdateAsync(new SupplierUpdateRequest(
                    SupplierId: _supplierId,
                    SupplierCode: normalized.SupplierCode,
                    SupplierName: normalized.SupplierName,
                    ContactPerson: normalized.ContactPerson,
                    Phone: normalized.Phone,
                    Email: normalized.Email,
                    Address: normalized.Address,
                    ExpectedUpdatedAt: _expectedUpdatedAt));
            }

            _savedSuccessfully = true;
            OnPropertyChanged(nameof(HasUnsavedChanges));
            RequestClose?.Invoke(this, true);
        }
        catch (SupplierValidationException ex)
        {
            ApplyFieldErrors(ex.FieldErrors);
            FormError = ex.Message;
        }
        catch (AuthorizationDeniedException ex)
        {
            FormError = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            ApplyMessageHintIfDuplicate(ex.Message);
            FormError = ex.Message;
        }
        catch (Exception)
        {
            FormError = "Unable to save the supplier right now. Please verify database connectivity and try again.";
        }
        finally
        {
            SetBusyState(false);
        }
    }

    private void ExecuteCancel()
    {
        if (!IsBusy)
        {
            RequestClose?.Invoke(this, false);
        }
    }

    private void SetBusyState(bool busy)
    {
        IsBusy = busy;
        _saveCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();
    }

    private void ClearErrors()
    {
        FormError = string.Empty;
        SupplierCodeError = string.Empty;
        SupplierNameError = string.Empty;
        ContactPersonError = string.Empty;
        PhoneError = string.Empty;
        EmailError = string.Empty;
        AddressError = string.Empty;
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> errors)
    {
        SupplierCodeError = errors.GetValueOrDefault(nameof(Supplier.SupplierCode), string.Empty);
        SupplierNameError = errors.GetValueOrDefault(nameof(Supplier.SupplierName), string.Empty);
        ContactPersonError = errors.GetValueOrDefault(nameof(Supplier.ContactPerson), string.Empty);
        PhoneError = errors.GetValueOrDefault(nameof(Supplier.Phone), string.Empty);
        EmailError = errors.GetValueOrDefault(nameof(Supplier.Email), string.Empty);
        AddressError = errors.GetValueOrDefault(nameof(Supplier.Address), string.Empty);
    }

    private void ApplyMessageHintIfDuplicate(string message)
    {
        if (message.Contains("code already exists", StringComparison.OrdinalIgnoreCase))
        {
            SupplierCodeError = message;
        }
        else if (message.Contains("name already exists", StringComparison.OrdinalIgnoreCase))
        {
            SupplierNameError = message;
        }
    }
}
