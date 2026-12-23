using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace CRPConverter.GUI;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var initialFile = desktop.Args?.FirstOrDefault(a => a.EndsWith(".crp", StringComparison.OrdinalIgnoreCase));
            desktop.MainWindow = new MainWindow(initialFile);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
