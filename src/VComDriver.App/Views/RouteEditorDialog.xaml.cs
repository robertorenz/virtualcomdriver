using System.Windows;
using System.Windows.Input;
using VComDriver.App.ViewModels;

namespace VComDriver.App.Views;

public partial class RouteEditorDialog : Window
{
    public RouteEditorDialog()
    {
        InitializeComponent();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is RouteEditorViewModel editor && editor.Validate())
        {
            DialogResult = true;
        }
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
