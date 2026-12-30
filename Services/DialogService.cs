using System.Windows;

namespace DarkClean.Services;

public sealed class DialogService
{
    public bool Confirm(string title, string message) => Show(title, message, confirm: true);
    public void Info(string title, string message) => Show(title, message, confirm: false);
    public void Error(string title, string message) => Show(title, message, confirm: false, isError: true);

    private static bool Show(string title, string message, bool confirm, bool isError = false)
    {
        var dialog = new DarkDialogWindow(title, message, confirm, isError);
        var owner = Application.Current?.MainWindow;
        if (owner is not null && owner.IsVisible && owner != dialog) dialog.Owner = owner;
        return dialog.ShowDialog() == true;
    }
}
