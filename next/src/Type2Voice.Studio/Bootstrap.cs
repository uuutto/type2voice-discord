global using System.IO;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using Type2Voice.Presentation;
global using Type2Voice.Windows;
using App = System.Windows.Application;

namespace Type2Voice.Studio;

internal static class Bootstrap
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var root = args is ["--data-dir", var path] ? Path.GetFullPath(path) :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Type2Voice", "Studio");
            string name = AppIdentity.InstanceKey(root) + ".V2";
            using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".activate");
            using var mutex = new Mutex(true, name, out var first);
            if (!first) { signal.Set(); return 0; }
            Directory.CreateDirectory(root);
            var app = new App { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            var window = new Shell(root);
            app.MainWindow = window;
            var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => window.Dispatcher.BeginInvoke(window.Reveal), null, -1, false);
            try { return app.Run(window); } finally { wait.Unregister(null); mutex.ReleaseMutex(); }
        }
        catch (Exception e)
        {
            System.Windows.MessageBox.Show("Type2Voice 无法启动\n" + e.Message, "Type2Voice");
            return 1;
        }
    }
}
internal static class Fields
{
    public static string S(this JsonNode n, string key, string fallback = "") => n[key]?.GetValue<string>() ?? fallback;
    public static bool B(this JsonNode n, string key, bool fallback = false) => n[key]?.GetValue<bool>() ?? fallback;
    public static double D(this JsonNode n, string key, double fallback = 0) => n[key]?.GetValue<double>() ?? fallback;
}
