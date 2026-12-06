using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]

namespace WinRelay;

/// <summary>
/// Application entry point configuring dependency injection and initial window activation.
/// </summary>
public partial class App : Application
{
    private readonly IServiceProvider _services;
    private MainWindow? _mainWindow;

    /// <summary>
    /// Gets the current application instance strongly typed.
    /// </summary>
    public static App CurrentApp => (App)Current;

    /// <summary>
    /// Gets the application-wide dependency injection service provider.
    /// </summary>
    public IServiceProvider Services => _services;

    /// <summary>
    /// Initializes the singleton application object and configures dependency injection.
    /// </summary>
    public App()
    {
        UnhandledException += OnAppUnhandledException;
        _services = ConfigureServices();
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _mainWindow = _services.GetRequiredService<MainWindow>();
        _mainWindow.Activate();
    }

    private static ServiceProvider ConfigureServices()
    {
        ServiceCollection services = new();
        services.AddSingleton<MainWindow>();
        return services.BuildServiceProvider();
    }

    private static void OnAppUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Debug.WriteLine($"Unhandled UI exception: {e.Exception}");
    }
}
