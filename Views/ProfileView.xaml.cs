using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace DarkClean.Views;

public partial class ProfileView : UserControl
{
    public ProfileView() => InitializeComponent();

    private void OnLinkRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // A link that cannot be opened leaves the page untouched.
        }
        e.Handled = true;
    }
}
