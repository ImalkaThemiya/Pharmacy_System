using System.Windows;
using System.Windows.Threading;

namespace MediCarePharmacy.Views.Auth;

/// <summary>
/// Interactive countdown dialog displayed shortly before an inactive session expires.
/// DialogResult = true means the user chose to continue; DialogResult = false means Sign Out Now / expired.
/// </summary>
public partial class SessionTimeoutWarningWindow : Window
{
    private readonly DispatcherTimer _countdownTimer;
    private int _remainingSeconds;

    public SessionTimeoutWarningWindow(TimeSpan remainingTime)
    {
        InitializeComponent();

        _remainingSeconds = Math.Max(5, (int)Math.Ceiling(remainingTime.TotalSeconds));
        UpdateMessage();

        _countdownTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _countdownTimer.Tick += OnCountdownTick;
        _countdownTimer.Start();
    }

    public bool TimedOutWithoutResponse { get; private set; }

    protected override void OnClosed(EventArgs e)
    {
        _countdownTimer.Stop();
        _countdownTimer.Tick -= OnCountdownTick;
        base.OnClosed(e);
    }

    private void OnCountdownTick(object? sender, EventArgs e)
    {
        _remainingSeconds--;
        if (_remainingSeconds <= 0)
        {
            _countdownTimer.Stop();
            TimedOutWithoutResponse = true;
            DialogResult = false;
            Close();
            return;
        }

        UpdateMessage();
    }

    private void UpdateMessage()
    {
        CountdownTextBlock.Text =
            $"Your session will automatically sign out in {_remainingSeconds} second(s) due to inactivity. Click 'Continue Session' to stay signed in.";
    }

    private void ContinueSessionButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void LogoutNowButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
