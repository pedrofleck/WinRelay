using Microsoft.UI.Xaml;
using WinRelay.Helpers;

namespace WinRelay;

/// <summary>
/// Minimal starter shell window with Mica backdrop and custom 48 DIPs title bar.
/// Step 2 will build out the NavigationView, virtualized torrent list, CommandBar, and status bar.
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        Title = ResourceStrings.Get(ResourceKeys.AppDisplayName);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
    }
}
