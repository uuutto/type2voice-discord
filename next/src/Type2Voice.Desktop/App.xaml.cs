using System.Windows;
using Type2Voice.Presentation;

namespace Type2Voice.Desktop;

public partial class App : Application
{
    private Mutex? singleInstance;
    private EventWaitHandle? activation;
    private readonly EventWaitHandle shutdownSignal = new(false, EventResetMode.ManualReset);
    private bool ownsMutex;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Type2Voice");
            if (e.Args.Length == 2 && e.Args[0] == "--data-dir") data = Path.GetFullPath(e.Args[1]);
            else if (e.Args.Length != 0) throw new ArgumentException("支持参数：--data-dir 目录");
            data = AppIdentity.NormalizeDirectory(data);
            var name = AppIdentity.InstanceKey(data);
            singleInstance = new Mutex(true, name, out ownsMutex);
            activation = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Activate");
            if (!ownsMutex) { activation.Set(); Shutdown(); return; }
            var store = new SettingsStore(Path.Combine(data, "Desktop"));
            var loaded = await store.LoadAsync();
            var session = new DesktopSpeechSession(Path.Combine(data, "cache-v1"));
            var window = new MainWindow(session, loaded.Settings, store, loaded.Warning);
            MainWindow = window; window.Show();
            _ = Task.Run(() =>
            {
                while (WaitHandle.WaitAny([activation, shutdownSignal]) == 0)
                    Dispatcher.BeginInvoke(() => window.ShowAndFocus());
            });
        }
        catch (Exception error)
        {
            MessageBox.Show("无法启动 Type2Voice。\n" + DesktopViewModel.FriendlyError(error), "Type2Voice", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        shutdownSignal.Set(); activation?.Dispose();
        if (ownsMutex) singleInstance?.ReleaseMutex();
        singleInstance?.Dispose(); base.OnExit(e);
    }
}
