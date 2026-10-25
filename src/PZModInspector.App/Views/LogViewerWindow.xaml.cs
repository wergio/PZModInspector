using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PZModInspector.Core.Localization;

namespace PZModInspector.App.Views;

/// <summary>
/// The program's own log viewer, used when no text editor is set: the file at a line of a group, with the other lines of
/// the group marked and a click (F3, Shift+F3) away.
/// </summary>
public partial class LogViewerWindow : Window
{
    public sealed record Line(int Number, string Text, bool IsOccurrence);

    private readonly IReadOnlyList<int> _occurrences;
    private int _index;
    private List<Line> _lines = [];

    /// <param name="occurrences">The lines of the group, in file order: it opens at the last one.</param>
    /// <param name="changed">The file was written after the Console tab read it: the lines may not match.</param>
    public LogViewerWindow(string path, IReadOnlyList<int> occurrences, bool changed)
    {
        InitializeComponent();
        var L = Loc.Instance;
        _occurrences = occurrences;
        _index = occurrences.Count - 1;
        Title = $"{Path.GetFileName(path)} · {L["LogViewer.Title"]}";
        PathText.Text = path;
        if (changed)
        {
            WarningText.Text = L["LogViewer.Changed"];
            WarningText.Visibility = Visibility.Visible;
        }
        LinesList.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, Copy_Executed));
        Loaded += async (_, _) => await LoadAsync(path);
    }

    private async Task LoadAsync(string path)
    {
        PositionText.Text = Loc.Instance["LogViewer.Loading"];
        PreviousButton.IsEnabled = NextButton.IsEnabled = false;
        try
        {
            var marked = _occurrences.ToHashSet();
            _lines = await Task.Run(() => Read(path, marked));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PositionText.Text = Loc.Instance.Format("Log.ReadError", ex.Message);
            return;
        }
        LinesList.ItemsSource = _lines;
        GoTo(_index);
    }

    private static List<Line> Read(string path, HashSet<int> marked)
    {
        // The game keeps console.txt open while it runs.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = new List<Line>();
        while (reader.ReadLine() is { } text)
            lines.Add(new Line(lines.Count + 1, text, marked.Contains(lines.Count + 1)));
        return lines;
    }

    private void GoTo(int index)
    {
        if (_occurrences.Count == 0)
            return;
        _index = index;
        var number = _occurrences[index];
        var L = Loc.Instance;
        PositionText.Text = L.Format("LogViewer.Position", number, index + 1, _occurrences.Count)
                            + (number > _lines.Count ? " · " + L["LogViewer.Beyond"] : "");
        PreviousButton.IsEnabled = index > 0;
        NextButton.IsEnabled = index < _occurrences.Count - 1;
        if (number < 1 || number > _lines.Count)
            return;
        LinesList.SelectedItem = _lines[number - 1];
        // The list scrolls by item: the line lands near the top, with a few lines of context above it.
        Dispatcher.InvokeAsync(() =>
        {
            FindScrollViewer(LinesList)?.ScrollToVerticalOffset(Math.Max(0, number - 6));
            LinesList.UpdateLayout();
            if (LinesList.ItemContainerGenerator.ContainerFromItem(LinesList.SelectedItem) is UIElement item)
                item.Focus();
        }, DispatcherPriority.Loaded);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScrollViewer(child)) is { } found)
                return found;
        }
        return null;
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => GoTo(Math.Max(0, _index - 1));

    private void Next_Click(object sender, RoutedEventArgs e) => GoTo(Math.Min(_occurrences.Count - 1, _index + 1));

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F3 || _lines.Count == 0)
            return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            Previous_Click(sender, e);
        else
            Next_Click(sender, e);
        e.Handled = true;
    }

    private void Copy_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var text = string.Join(Environment.NewLine, LinesList.SelectedItems.Cast<Line>().OrderBy(l => l.Number).Select(l => l.Text));
        if (text.Length > 0)
            Clipboard.SetText(text);
        e.Handled = true;
    }
}
