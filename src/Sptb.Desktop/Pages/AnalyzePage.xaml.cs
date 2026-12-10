using System.Windows.Controls;
using System.Windows.Input;
using Sptb.Desktop.Analyze;

namespace Sptb.Desktop.Pages;

/// <summary>Analyze page view (logic in <see cref="Analyze.AnalyzeViewModel"/>).</summary>
public partial class AnalyzePage : UserControl
{
    /// <summary>Creates the view.</summary>
    public AnalyzePage()
    {
        InitializeComponent();
    }

    // A double click opens the row under the pointer. It is handled on the row items (not on the whole list box), so a double click on the empty part of the table or on the scroll bar does nothing.
    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: EventRowItem row } && DataContext is AnalyzeViewModel vm)
        {
            vm.SelectedRow = row;
            if (vm.OpenSelectedCommand.CanExecute(null))
            {
                vm.OpenSelectedCommand.Execute(null);
            }

            e.Handled = true;
        }
    }
}
