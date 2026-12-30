using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DarkClean.ViewModels;

namespace DarkClean.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private void OnPickTrayColorClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel viewModel) return;
        try
        {
            using var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true,
                AnyColor = true,
                Color = System.Drawing.ColorTranslator.FromHtml(viewModel.TrayNumberColor)
            };
            var owner = new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(this)).Handle;
            var result = owner == IntPtr.Zero
                ? dialog.ShowDialog()
                : dialog.ShowDialog(new WindowHandleOwner(owner));
            if (result == System.Windows.Forms.DialogResult.OK)
                viewModel.SetTrayNumberColor($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
        }
        catch (Exception)
        {
            // A malformed stored colour must never stop the settings page working.
        }
    }

    /// <summary>Lets the Windows colour dialog own itself to the DarkClean window.</summary>
    private sealed class WindowHandleOwner(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private void OnRamShortcutGotFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel viewModel)
            viewModel.BeginRamShortcutCapture();
    }

    private void OnRamShortcutLostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel viewModel)
            viewModel.EndRamShortcutCapture();
    }

    private void OnRamShortcutPreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (DataContext is SettingsViewModel viewModel)
            viewModel.CaptureRamShortcut(Keyboard.Modifiers, key);
    }
}
