using MediCarePharmacy.Helpers;

namespace MediCarePharmacy.ViewModels;

/// <summary>
/// Base class for all ViewModels in the application.
/// Provides page metadata for the shell header and busy-state tracking.
/// </summary>
public abstract class BaseViewModel : ObservableObject
{
    private bool _isBusy;
    private string _pageTitle = string.Empty;
    private string _pageSubtitle = string.Empty;

    public bool IsBusy
    {
        get => _isBusy;
        protected set => SetProperty(ref _isBusy, value);
    }

    public string PageTitle
    {
        get => _pageTitle;
        protected set => SetProperty(ref _pageTitle, value);
    }

    public string PageSubtitle
    {
        get => _pageSubtitle;
        protected set => SetProperty(ref _pageSubtitle, value);
    }
}
