using System.Windows;

namespace MediCarePharmacy.Views.Components;

/// <summary>
/// Reusable modal confirmation dialog supporting standard and destructive actions.
/// </summary>
public partial class ConfirmationDialog : Window
{
    public ConfirmationDialog(
        string title,
        string message,
        string confirmText = "Confirm",
        string cancelText = "Cancel",
        bool isDestructive = false)
    {
        InitializeComponent();

        Title = title;
        TitleTextBlock.Text = title;
        MessageTextBlock.Text = message;
        ConfirmButton.Content = confirmText;

        if (string.IsNullOrWhiteSpace(cancelText))
        {
            CancelButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            CancelButton.Content = cancelText;
        }

        if (isDestructive && TryFindResource("DangerButtonStyle") is Style dangerStyle)
        {
            ConfirmButton.Style = dangerStyle;
        }
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
