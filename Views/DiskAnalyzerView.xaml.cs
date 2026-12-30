using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DarkClean.Models;
using DarkClean.ViewModels;

namespace DarkClean.Views;

public partial class DiskAnalyzerView : UserControl
{
    public DiskAnalyzerView() => InitializeComponent();

    private void OnExpanderClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is DiskAnalyzerViewModel viewModel && sender is FrameworkElement element && element.DataContext is DiskTreeNode node)
        {
            viewModel.ToggleNode(node);
            e.Handled = true;
        }
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is DiskAnalyzerViewModel viewModel && sender is DataGrid grid && grid.SelectedItem is DiskTreeNode node)
        {
            viewModel.ToggleNode(node);
            e.Handled = true;
        }
    }
}
