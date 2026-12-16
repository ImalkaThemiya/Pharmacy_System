using MediCarePharmacy.Helpers;

namespace MediCarePharmacy.ViewModels;

/// <summary>
/// Base class for all ViewModels in the application.
/// </summary>
public abstract class BaseViewModel : ObservableObject
{
    private bool _isBusy;

    public bool IsBusy
    {
        get => _isBusy;
        protected set => SetProperty(ref _isBusy, value);
    }
}
