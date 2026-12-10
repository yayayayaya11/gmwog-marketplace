using System.Windows;

namespace Gmwog.Wpf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        new MarketWindow().Show();
    }
}
