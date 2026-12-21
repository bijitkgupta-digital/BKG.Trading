namespace BKG.Trading.Desktop.Services;

public interface IConfirmationService
{
    bool Confirm(string title, string message);
}