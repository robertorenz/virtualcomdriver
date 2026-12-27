using System.Linq;
using System.Windows;
using VComDriver.App.ViewModels;
using VComDriver.App.Views;

namespace VComDriver.App.Services;

public interface IDialogService
{
    void Info(string title, string message);
    void Error(string title, string message, string? details = null);
    bool Confirm(string title, string message, string confirmText = "OK", bool danger = false);
    bool EditRoute(RouteEditorViewModel editor);
    void ShowPorts(PortOverviewViewModel ports);
    string? PickSaveFile(string filter, string defaultFileName);
    string? PickOpenFile(string filter, string title);
}

public sealed class DialogService : IDialogService
{
    private static Window? Owner =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
        ?? Application.Current?.MainWindow;

    public void Info(string title, string message) =>
        ModalDialog.Show(Owner, title, message, DialogKind.Info);

    public void Error(string title, string message, string? details = null) =>
        ModalDialog.Show(Owner, title, message, DialogKind.Error, details: details);

    public bool Confirm(string title, string message, string confirmText = "OK", bool danger = false) =>
        ModalDialog.Show(Owner, title, message, danger ? DialogKind.Warning : DialogKind.Question,
            confirmText, "Cancel", danger);

    public bool EditRoute(RouteEditorViewModel editor)
    {
        var dialog = new RouteEditorDialog { DataContext = editor };
        if (Owner is { IsVisible: true } owner)
        {
            dialog.Owner = owner;
        }
        return dialog.ShowDialog() == true;
    }

    public void ShowPorts(PortOverviewViewModel ports)
    {
        var dialog = new PortOverviewDialog { DataContext = ports };
        if (Owner is { IsVisible: true } owner)
        {
            dialog.Owner = owner;
        }
        dialog.ShowDialog();
    }

    public string? PickSaveFile(string filter, string defaultFileName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = defaultFileName };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? PickOpenFile(string filter, string title)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter, Title = title };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }
}
