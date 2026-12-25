using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using PZModInspector.App.ViewModels;
using PZModInspector.App.Views;
using PZModInspector.Core;
using PZModInspector.Core.Localization;
using PZModInspector.Core.Settings;
using PZModInspector.Core.Updates;

namespace PZModInspector.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var settings = AppSettings.Load();
        Loc.Instance.SetLanguage(settings.Language);
        // Before anything else: a new version may be the cure for what stops this one (the game not recognised, a crash).
        if (settings.CheckForUpdates && await LeavesToUpdateAsync())
        {
            Shutdown();
            return;
        }
        var viewModel = new MainViewModel(settings);
        var window = new MainWindow(viewModel);
        MainWindow = window;
        window.Show();
    }

    /// <summary>With a newer version on GitHub, asks at every start whether to update.</summary>
    /// <returns>True when the user goes to the download page: the program closes, so that its file can be replaced.</returns>
    private static async Task<bool> LeavesToUpdateAsync()
    {
        if (await new UpdateChecker(AppSettings.UpdateCheckPath).FindNewerVersionAsync() is not { } version)
            return false;
        var L = Loc.Instance;
        var answer = MessageBox.Show(L.Format("Startup.Update", version, AppInfo.Version), L["Startup.Update.Title"],
            MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes);
        if (answer != MessageBoxResult.Yes)
            return false;
        try
        {
            Process.Start(new ProcessStartInfo(UpdateChecker.DownloadPage) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(L.Format("Startup.Update.NoBrowser", UpdateChecker.DownloadPage), L["Startup.Update.Title"],
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }
}
