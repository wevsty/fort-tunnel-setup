using System;
using System.Windows;

namespace FortTunnel.Launcher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string[] args = e.Args;
        if (args.Length == 0)
        {
            MainWindow emptyWindow = new();
            MainWindow = emptyWindow;
            emptyWindow.Show();
            return;
        }

        switch (args[0])
        {
            case "--version":
                if (args.Length != 1)
                {
                    Shutdown(2);
                    return;
                }
                ShowInfo(ProductInfo.Name + " " + ProductInfo.Version);
                Shutdown(0);
                return;

            case "--check-core":
                if (args.Length != 2)
                {
                    Shutdown(2);
                    return;
                }
                try
                {
                    LauncherPaths.Check(args[1]);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    ShowError(ex.Message);
                    Shutdown(1);
                }
                return;
        }

        if (args.Length != 1)
        {
            ShowError("only one .ftyaml configuration file can be opened at a time");
            Shutdown(2);
            return;
        }

        string configPath;
        try
        {
            configPath = LauncherPaths.Check(args[0]);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            Shutdown(1);
            return;
        }

        MainWindow window = new(configPath);
        MainWindow = window;
        window.Show();
    }

    private static void ShowError(string message)
    {
        MessageBox.Show(message, "fort-tunnel", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static void ShowInfo(string message)
    {
        MessageBox.Show(message, "fort-tunnel", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
