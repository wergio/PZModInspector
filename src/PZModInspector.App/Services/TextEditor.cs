using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace PZModInspector.App.Services;

/// <summary>The text editor chosen in the settings: opens a log at a line.</summary>
public static class TextEditor
{
    /// <summary>A known editor: executable name, where its installer puts it, and how it takes a line.</summary>
    private sealed record Known(string Name, string Executable, string[] Folders, string Arguments);

    /// <summary>In the order they are proposed when more than one is installed.</summary>
    private static readonly Known[] KnownEditors =
    [
        new("Notepad++", "notepad++.exe", ["Notepad++"], "-n{line} \"{file}\""),
        new("Visual Studio Code", "Code.exe", ["Microsoft VS Code"], "--goto \"{file}:{line}\""),
        new("Sublime Text", "sublime_text.exe", ["Sublime Text", "Sublime Text 3"], "\"{file}:{line}\""),
        // TextPad reads the line in parentheses right after the file name.
        new("TextPad", "TextPad.exe", ["TextPad 9", "TextPad 8", "TextPad 7"], "\"{file}\"({line})"),
        new("Notepad3", "Notepad3.exe", ["Notepad3"], "/g {line} \"{file}\""),
        new("EmEditor", "EmEditor.exe", ["EmEditor"], "/l {line} \"{file}\""),
    ];

    /// <summary>
    /// The known editors installed, for the "use this" links in the settings: where their installers put them, or wherever
    /// the App Paths key of Windows says they are.
    /// </summary>
    public static IReadOnlyList<(string Name, string Path)> DetectAll()
    {
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        ];
        var found = new List<(string Name, string Path)>();
        foreach (var editor in KnownEditors)
        {
            var path = roots.Where(r => r.Length > 0)
                .SelectMany(r => editor.Folders.Select(f => Path.Combine(r, f, editor.Executable)))
                .Prepend(AppPath(editor.Executable))
                .FirstOrDefault(p => p is not null && File.Exists(p));
            if (path is not null)
                found.Add((editor.Name, path));
        }
        return found;
    }

    /// <summary>HKCU or HKLM\Software\Microsoft\Windows\CurrentVersion\App Paths\&lt;exe&gt;, set by many installers.</summary>
    private static string? AppPath(string executable)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\App Paths\{executable}");
                if (key?.GetValue(null) is string path && path.Trim('"') is { Length: > 0 } clean)
                    return Environment.ExpandEnvironmentVariables(clean);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        return null;
    }

    /// <summary>How the editor takes file and line; for an unknown editor only the file (it opens at the start).</summary>
    public static string AutomaticArguments(string program) =>
        KnownEditors.FirstOrDefault(e => e.Executable.Equals(Path.GetFileName(program), StringComparison.OrdinalIgnoreCase))?.Arguments
        ?? "\"{file}\"";

    /// <param name="arguments">With {file} and {line}; null or blank: <see cref="AutomaticArguments"/>.</param>
    /// <exception cref="System.ComponentModel.Win32Exception">The program cannot be started.</exception>
    public static void Launch(string program, string? arguments, string file, int line)
    {
        var template = string.IsNullOrWhiteSpace(arguments) ? AutomaticArguments(program) : arguments;
        var command = template.Replace("{file}", file, StringComparison.OrdinalIgnoreCase)
            .Replace("{line}", line.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        Process.Start(new ProcessStartInfo(program, command) { UseShellExecute = false })?.Dispose();
    }
}
