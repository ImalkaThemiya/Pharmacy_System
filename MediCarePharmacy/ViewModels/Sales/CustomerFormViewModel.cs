using System.Windows.Input;
using MediCarePharmacy.Helpers;
using MediCarePharmacy.Models.Sales;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.Services.Common;
using MediCarePharmacy.Services.Sales;

namespace MediCarePharmacy.ViewModels.Sales;

public enum CustomerFormMode
{
    Add = 0,
    Edit = 1
}

/// <summary>
/// ViewModel backing the Add Customer and Edit Customer modal dialog.
/// Implements <see cref="IUnsavedChangesAware"/> so closing the dialog or logging out prompts
/// before discarding unsaved edits, validates inputs via <see cref="SalesValidationHelper"/>,
/// and preserves entered values if persistence fails (e.g., duplicate phone conflict).
/// </summary>
public sealed class CustomerFormViewModel : BaseViewModel, IUnsavedChangesAware
{
    private readonly ICustomerService _customerService;
    private readonly CustomerFormMode _mode;
    private readonly uint _customerId;
    private readonly bool _isActive;

    private readonly string _initialFullName;
    private readonly string _initialPhone;
    private readonly string _initialEmail;
    private readonly string _initialAddress;

    private readonly AsyncRelayCommand _saveCommand;
    private readonly RelayCommand _cancelCommand;

    private string _fullName;
    private string _phone;
    private string _email;
    private string _address;

    private string _formError = string.Empty;
    private string _fullNameError = string.Empty;
    private string _phoneError = string.Empty;
    private string _emailError = string.Empty;
    private string _addressError = string.Empty;

    private bool _savedSuccessfully;

    public CustomerFormViewModel(
        ICustomerService customerService,
        CustomerFormMode mode,
        Customer? existingCustomer = null)
    {
        _customerService = customerService ?? throw new ArgumentNullException(nameof(customerService));
        _mode = mode;

        if (_mode == CustomerFormMode.Edit)
        {
            ArgumentNullException.ThrowIfNull(existingCustomer);
            _customerId = existingCustomer.CustomerId;
            _isActive = existingCustomer.IsActive;
            _initialFullName = existingCustomer.FullName;
            _initialPhone = existingCustomer.Phone ?? string.Empty;
            _initialEmail = existingCustomer.Email ?? string.Empty;
            _initialAddress = existingCustomer.Address ?? string.Empty;
        }
        else
        {
            _isActive = true;
            _initialFullName = string.Empty;
            _initialPhone = string.Empty;
            _initialEmail = string.Empty;
            _initialAddress = string.Empty;
        }

        _fullName = _initialFullName;
        _phone = _initialPhone;
        _email = _initialEmail;
        _address = _initialAddress;

        PageTitle = _mode == CustomerFormMode.Add ? "Add New Customer" : "Edit Customer";
        PageSubtitle = _mode == CustomerFormMode.Add
            ? "Register an optional customer profile for POS lookup and purchase history. Walk-in sales do not require a customer account."
            : "Update customer contact details. Historical sales invoices remain preserved.";

        _saveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        _cancelCommand = new RelayCommand(_ => RequestClose?.Invoke(this, false), _ => !IsBusy);
    }

    public event EventHandler<bool>? RequestClose;

    public CustomerFormMode Mode => _mode;

    public bool IsEditMode => _mode == CustomerFormMode.Edit;

    public Customer? SavedCustomer { get; private set; }

    public string StatusBadgeText => _mode == CustomerFormMode.Add
        ? "New Active"
        : (_isActive ? "Active" : "Inactive");

    public string StatusBadgeState => _isActive ? "Success" : "Neutral";

    public string StatusHelpNote => _mode == CustomerFormMode.Add
        ? "New customer profiles are created as Active. Phone number is optional, but non-empty phone numbers must be unique."
        : (_isActive
            ? "This customer is Active and available for POS checkout selection. Use Deactivate in the Customer Directory to retire them safely."
            : "This customer is currently Inactive and excluded from new POS checkout selection. Historical sales remain intact.");

    public string LoadingMessage => _mode == CustomerFormMode.Add ? "Saving customer..." : "Updating customer...";

    public string FullName
    {
        get => _fullName;
        set
        {
            if (SetProperty(ref _fullName, value))
            {
                FullNameError = string.Empty;
                FormError = string.Empty;
                NotifyUnsavedStateChanged();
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
                NotifyUnsavedStateChanged();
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
                NotifyUnsavedStateChanged();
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
                NotifyUnsavedStateChanged();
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

    public string FullNameError
    {
        get => _fullNameError;
        private set => SetProperty(ref _fullNameError, value);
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
        !_savedSuccessfully
        && (!string.Equals(FullName, _initialFullName, StringComparison.Ordinal)
            || !string.Equals(Phone, _initialPhone, StringComparison.Ordinal)
            || !string.Equals(Email, _initialEmail, StringComparison.Ordinal)
            || !string.Equals(Address, _initialAddress, StringComparison.Ordinal));

    public string UnsavedChangesDescription =>
        _mode == CustomerFormMode.Add
            ? "New customer form contains unsaved information."
            : "Customer edits have not been saved.";

    public void DiscardUnsavedChanges()
    {
        _fullName = _initialFullName;
        _phone = _initialPhone;
        _email = _initialEmail;
        _address = _initialAddress;
        ClearErrors();
        OnPropertyChanged(nameof(FullName));
        OnPropertyChanged(nameof(Phone));
        OnPropertyChanged(nameof(Email));
        OnPropertyChanged(nameof(Address));
        NotifyUnsavedStateChanged();
    }

    public ICommand SaveCommand => _saveCommand;

    public ICommand CancelCommand => _cancelCommand;

    public async Task<bool> SaveAsync()
    {
        if (IsBusy)
        {
            return false;
        }

        ClearErrors();

        SalesValidationResult validation = SalesValidationHelper.ValidateCustomer(
            FullName,
            Phone,
            Email,
            Address,
            out CustomerCreateRequest? normalized);

        if (!validation.IsValid || normalized is null)
        {
            ApplyFieldErrors(validation.FieldErrors);
            FormError = "Please correct the highlighted fields before saving.";
            return false;
        }

        try
        {
            SetBusy(true);

            if (_mode == CustomerFormMode.Add)
            {
                SavedCustomer = await _customerService.CreateAsync(normalized);
            }
            else
            {
                CustomerUpdateRequest updateRequest = new(
                    CustomerId: _customerId,
                    FullName: normalized.FullName,
                    Phone: normalized.Phone,
                    Email: normalized.Email,
                    Address: normalized.Address);

                SavedCustomer = await _customerService.UpdateAsync(updateRequest);
            }

            _savedSuccessfully = true;
            NotifyUnsavedStateChanged();
            RequestClose?.Invoke(this, true);
            return true;
        }
        catch (CustomerValidationException ex)
        {
            ApplyFieldErrors(ex.FieldErrors);
            FormError = ex.Message;
            return false;
        }
        catch (AuthorizationDeniedException ex)
        {
            FormError = ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            FormError = ex.Message;
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ApplyFieldErrors(IReadOnlyDictionary<string, string> fieldErrors)
    {
        if (fieldErrors.TryGetValue(SalesValidationHelper.CustomerFields.FullName, out string? nameErr))
        {
            FullNameError = nameErr;
        }

        if (fieldErrors.TryGetValue(SalesValidationHelper.CustomerFields.Phone, out string? phoneErr))
        {
            PhoneError = phoneErr;
        }

        if (fieldErrors.TryGetValue(SalesValidationHelper.CustomerFields.Email, out string? emailErr))
        {
            EmailError = emailErr;
        }

        if (fieldErrors.TryGetValue(SalesValidationHelper.CustomerFields.Address, out string? addrErr))
        {
            AddressError = addrErr;
        }
    }

    private void ClearErrors()
    {
        FormError = string.Empty;
        FullNameError = string.Empty;
        PhoneError = string.Empty;
        EmailError = string.Empty;
        AddressError = string.Empty;
    }

    private void SetBusy(bool busy)
    {
        IsBusy = busy;
        _saveCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();
    }

    private void NotifyUnsavedStateChanged()
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }
}
