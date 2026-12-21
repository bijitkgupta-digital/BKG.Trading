using System.Windows;

namespace BKG.Trading.Desktop.Services;

public sealed class ConfirmationService : IConfirmationService
{
    public bool Confirm(string title, string message)
    {
        return MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}