using System.Windows;
using System.Windows.Controls;
using PZModInspector.Core.Localization;
using PZModInspector.Core.Logs;

namespace PZModInspector.App.Views;

/// <summary>
/// "Choose log": the Build 42 DebugLogs of Zomboid\Logs, newest first, with the log shown now (or the newest) selected;
/// "Choose log manually" closes it so the caller opens the file dialog.
/// </summary>
public partial class LogPickerWindow : Window
{
    public LogPickerWindow(string logsDirectory, IReadOnlyList<DebugLogFile> logs, string? current)
    {
        InitializeComponent();
        foreach (var log in logs)
            Logs.Items.Add(new ComboBoxItem { Content = Text.DebugLog(log), ToolTip = log.Path, Tag = log.Path });
        if (logs.Count == 0)
        {
            Logs.Visibility = Visibility.Collapsed;
            NoneText.Text = Loc.Instance.Format("Log.Pick.None", logsDirectory);
            NoneText.Visibility = Visibility.Visible;
            OkButton.IsEnabled = false;
            return;
        }
        var index = current is null ? -1 : logs.ToList().FindIndex(l => l.Path.Equals(current, StringComparison.OrdinalIgnoreCase));
        Logs.SelectedIndex = Math.Max(index, 0);
    }

    /// <summary>The DebugLog chosen; null after "Choose log manually".</summary>
    public string? Result { get; private set; }

    /// <summary>"Choose log manually" was clicked.</summary>
    public bool Manual { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (Logs.SelectedItem is not ComboBoxItem { Tag: string path })
            return;
        Result = path;
        DialogResult = true;
    }

    private void Manual_Click(object sender, RoutedEventArgs e)
    {
        Manual = true;
        DialogResult = true;
    }
}
