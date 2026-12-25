using System.IO;
using System.Windows;
using SketchDrill.Core;

namespace SketchDrill.Desktop;

public partial class App : Application
{
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SketchDrill");

    public static Store Store { get; } = new(DataFolder);

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "SketchDrill", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        base.OnStartup(e);
    }
}
