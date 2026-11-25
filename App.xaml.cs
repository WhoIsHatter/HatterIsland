using System.Windows;

namespace Island;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is [WindowsBannerSuppression.RestoreArgument, var process, var name] &&
            int.TryParse(process, out int processId))
        {
            WindowsBannerSuppression.WaitAndRestore(processId, name);
            Shutdown();
            return;
        }
        new MainWindow().Show();
    }
}
