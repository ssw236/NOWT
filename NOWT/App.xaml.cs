using System;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using AutoUpdaterDotNET;
using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.DependencyInjection;
using RestoreWindowPlace;
using Serilog;
using NOWT.Helpers;
using NOWT.Properties;
using NOWT.ViewModels;
using static NOWT.Helpers.ValApi;

namespace NOWT;

public partial class App : Application
{
    public App()
    {
        Dispatcher.UnhandledException += OnDispatcherUnhandledException;

        WindowPlace = new WindowPlace(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                + "\\NOWT\\placement.config"
        );

        if (string.IsNullOrEmpty(Settings.Default.Language))
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InstalledUICulture;
            Thread.CurrentThread.CurrentUICulture = CultureInfo.InstalledUICulture;
            Settings.Default.Language = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
        }
        else
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo(Settings.Default.Language);
            Thread.CurrentThread.CurrentUICulture = new CultureInfo(Settings.Default.Language);
        }

        Settings.Default.Save();
    }

    public WindowPlace WindowPlace { get; }

    private static void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs e
    )
    {
        Constants.Log.Error(
            "Unhandled Exception: {Message}, {Stacktrace}",
            e.Exception.Message,
            e.Exception.StackTrace
        );
        e.Handled = true;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var version = Assembly.GetExecutingAssembly().GetName().Version.ToString();

        Constants.LocalAppDataPath =
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\NOWT";
        Constants.Log = new LoggerConfiguration().MinimumLevel
            .Debug()
            .WriteTo.Async(
                a =>
                    a.File(
                        Constants.LocalAppDataPath + "\\logs\\log.txt",
                        shared: true,
                        rollingInterval: RollingInterval.Day
                    )
            )
            .CreateLogger();
        Constants.Log.Information("Application Start. Version: {Version}", version);

        // Opening NOWT while it's already running (say, hidden in the tray) shows that copy.
        if (!SingleInstance.Claim())
        {
            Constants.Log.Information("NOWT is already running; showed that copy instead");
            _secondCopy = true;
            Shutdown();
            return;
        }
        SingleInstance.CloseOlderCopies();

        StartUpdate();

        var conventionViewFactory = new NamingConventionViewFactory();

        Ioc.Default.ConfigureServices(
            new ServiceCollection()
                .AddTransient<HomeViewModel>()
                .AddTransient<InfoViewModel>()
                .AddTransient<MatchViewModel>()
                .AddTransient<SettingsViewModel>()
                .AddSingleton<MainViewModel>()
                .AddSingleton<IViewFactory>(conventionViewFactory)
                .BuildServiceProvider()
        );

        AutoUpdater.ShowSkipButton = false;
        // NOWT installs for your user only, so the installer needs no administrator rights. Run
        // as administrator, it would also start the updated NOWT as administrator.
        AutoUpdater.RunUpdateAsAdmin = false;
        AutoUpdater.InstalledVersion = new Version(System.Windows.Forms.Application.ProductVersion);
        AutoUpdater.Start(UpdateUrl);

        MainWindow = new MainWindow();
        MainWindow.Show();
        Tray.Start();
        // Opening NOWT again brings this copy up, and checks for an update, since a copy kept
        // in the tray may not be restarted for a long time.
        SingleInstance.Listen(() =>
        {
            Tray.ShowWindow();
            AutoUpdater.Start(UpdateUrl);
        });
        // Signing out or shutting down Windows really closes NOWT instead of hiding it.
        SessionEnding += (_, _) => Tray.MarkExiting();
    }

    private const string UpdateUrl = "https://raw.githubusercontent.com/ssw236/NOWT/main/NOWT/VersionInfo.xml";

    // A second copy only shows the running one and exits: it saves nothing, so it can't
    // overwrite the running copy's settings or window position.
    private bool _secondCopy;

    private void Application_Exit(object sender, ExitEventArgs e)
    {
        Constants.Log.Information("Application Stop");
        if (!_secondCopy)
        {
            Tray.Stop();
            Settings.Default.Save();
            WindowPlace.Save();
        }
        // Writes out what's still queued for the log before NOWT exits.
        (Constants.Log as IDisposable)?.Dispose();
    }
}
