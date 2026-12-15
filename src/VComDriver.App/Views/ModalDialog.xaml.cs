using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace VComDriver.App.Views;

public enum DialogKind
{
    Info,
    Success,
    Warning,
    Error,
    Question,
}

/// <summary>The app's modal popup; used instead of MessageBox everywhere.</summary>
public partial class ModalDialog : Window
{
    private ModalDialog()
    {
        InitializeComponent();
    }

    public static bool Show(Window? owner, string title, string message, DialogKind kind,
        string confirmText = "OK", string? cancelText = null, bool danger = false, string? details = null)
    {
        var dialog = new ModalDialog();
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.Title = title;
        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.ConfirmButton.Content = confirmText;

        if (cancelText is null)
        {
            dialog.CancelButton.Visibility = Visibility.Collapsed;
            dialog.ConfirmButton.IsCancel = true;
        }
        else
        {
            dialog.CancelButton.Content = cancelText;
        }

        if (danger)
        {
            dialog.ConfirmButton.Style = (Style)dialog.FindResource("DangerButton");
        }

        if (!string.IsNullOrWhiteSpace(details))
        {
            dialog.DetailsExpander.Visibility = Visibility.Visible;
            dialog.DetailsText.Text = details;
        }

        var (glyph, fg, bg) = kind switch
        {
            DialogKind.Success => ("", "SuccessBrush", "SuccessSoftBrush"),
            DialogKind.Warning => ("", "WarningBrush", "WarningSoftBrush"),
            DialogKind.Error => ("", "DangerBrush", "DangerSoftBrush"),
            DialogKind.Question => ("", "AccentBrush", "AccentSoftBrush"),
            _ => ("", "AccentBrush", "AccentSoftBrush"),
        };
        dialog.IconGlyph.Text = glyph;
        dialog.IconGlyph.Foreground = (Brush)dialog.FindResource(fg);
        dialog.IconHost.Background = (Brush)dialog.FindResource(bg);

        return dialog.ShowDialog() == true;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
