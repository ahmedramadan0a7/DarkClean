using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DarkClean.Services;

internal sealed class DarkDialogWindow : Window
{
    public DarkDialogWindow(string title, string message, bool confirm, bool isError = false)
    {
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        MinHeight = 205;
        MaxHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;

        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(25, 31, 45)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 67, 88)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(24)
        };
        var layout = new StackPanel();
        var eyebrow = new TextBlock
        {
            Text = confirm ? "CONFIRMATION" : (isError ? "ATTENTION" : "DARKCLEAN"),
            Foreground = new SolidColorBrush(isError ? Color.FromRgb(255, 181, 71) : Color.FromRgb(0, 214, 185)),
            FontSize = 9,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10)
        };
        var heading = new TextBlock
        {
            Text = title,
            Foreground = new SolidColorBrush(Color.FromRgb(242, 244, 248)),
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        var body = new TextBlock
        {
            Text = message,
            Foreground = new SolidColorBrush(Color.FromRgb(176, 187, 204)),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 340
        };
        layout.Children.Add(eyebrow);
        layout.Children.Add(heading);
        layout.Children.Add(body);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        if (confirm)
        {
            buttons.Children.Add(MakeButton("Cancel", false));
            buttons.Children.Add(MakeButton("Continue", true, primary: true));
        }
        else buttons.Children.Add(MakeButton("Close", true, primary: true));
        layout.Children.Add(buttons);
        border.Child = layout;
        Content = border;
    }

    private Button MakeButton(string text, bool dialogResult, bool primary = false)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 92,
            Padding = new Thickness(15, 9, 15, 9),
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(242, 244, 248)),
            Background = new SolidColorBrush(primary ? Color.FromRgb(112, 92, 255) : Color.FromRgb(37, 45, 62)),
            BorderThickness = new Thickness(0),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        button.Click += (_, _) => DialogResult = dialogResult;
        return button;
    }
}
