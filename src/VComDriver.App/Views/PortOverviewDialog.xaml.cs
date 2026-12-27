using System.Windows;
using System.Windows.Input;

namespace VComDriver.App.Views;

public partial class PortOverviewDialog : Window
{
    public PortOverviewDialog()
    {
        InitializeComponent();
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
