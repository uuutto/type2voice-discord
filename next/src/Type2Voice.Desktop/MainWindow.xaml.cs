using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Type2Voice.Presentation;
using Type2Voice.Windows;
using Forms = System.Windows.Forms;

namespace Type2Voice.Desktop;

public partial class MainWindow : Window
{
    private readonly DesktopViewModel viewModel;
    private readonly SettingsStore store;
    private readonly Forms.NotifyIcon tray;
    private readonly Icon trayIcon;
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private SettingsWindow? settingsWindow;
    private bool exiting, composing;
    private long compositionCommit;

    internal MainWindow(DesktopSpeechSession session, DesktopSettings settings, SettingsStore store, string? warning)
    {
        this.store = store;
        viewModel = new(session, settings, action => { if (Dispatcher.CheckAccess()) action(); else Dispatcher.BeginInvoke(action); });
        InitializeComponent(); DataContext = viewModel;
        trayIcon = CreateTrayIcon();
        Icon = Imaging.CreateBitmapSourceFromHIcon(trayIcon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("显示主窗口", null, (_, _) => Dispatcher.BeginInvoke(ShowAndFocus));
        menu.Items.Add("停止播报", null, (_, _) => Dispatcher.BeginInvoke(viewModel.Stop));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 Type2Voice", null, (_, _) => Dispatcher.BeginInvoke(async () => await ExitAsync()));
        tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "Type2Voice · 文字转语音", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(ShowAndFocus);
        Loaded += async (_, _) =>
        {
            await viewModel.InitializeAsync();
            if (warning != null) viewModel.NotifyWarning(warning);
            Composer.Focus();
        };
        Closing += OnClosing;
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized && !exiting) Hide(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || composing) return;
            viewModel.Stop();
            // Leave Escape to an open combo's own handler so it can dismiss its popup.
            e.Handled = !(Keyboard.FocusedElement is System.Windows.Controls.ComboBox { IsDropDownOpen: true });
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(Composer, (_, _) => composing = true);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(Composer, (_, _) => composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(Composer, (_, _) =>
        {
            if (composing) compositionCommit = Stopwatch.GetTimestamp();
            composing = false;
        });
        Composer.LostKeyboardFocus += (_, _) => composing = false;
        viewModel.SettingsChanged += () => { saveTimer.Stop(); saveTimer.Start(); };
        saveTimer.Tick += async (_, _) =>
        {
            saveTimer.Stop();
            try { await store.SaveAsync(viewModel.CurrentSettings); }
            catch (Exception error) { viewModel.NotifyWarning("设置未保存：" + error.Message); }
        };
    }
    public void ShowAndFocus()
    {
        if (exiting) return;
        if (settingsWindow is { IsVisible: true }) { settingsWindow.Activate(); return; }
        Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); Dispatcher.BeginInvoke(() => { Composer.Focus(); Keyboard.Focus(Composer); });
    }
    private async void ComposerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed || composing || (compositionCommit != 0 && Stopwatch.GetElapsedTime(compositionCommit).TotalMilliseconds < 80)) return;
        if (e.Key != Key.Return || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || e.IsRepeat) return;
        e.Handled = true;
        if (viewModel.IsReady) await viewModel.SpeakInputAsync();
    }
    private void HideToTray(object sender, RoutedEventArgs e) => Hide();
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (exiting) return;
        e.Cancel = true; Hide();
    }
    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        if (settingsWindow != null) { settingsWindow.Activate(); return; }
        settingsWindow = new SettingsWindow(viewModel.CurrentSettings, async settings =>
        {
            settings.Validate(); saveTimer.Stop();
            try { await store.SaveAsync(settings); }
            catch (Exception failure) { return "设置未保存：" + failure.Message; }
            await viewModel.ApplySettingsAsync(settings);
            return null;
        }) { Owner = this };
        settingsWindow.ShowDialog(); settingsWindow = null; ShowAndFocus();
    }
    private async void ExitApplication(object sender, RoutedEventArgs e) => await ExitAsync();
    private async Task ExitAsync()
    {
        if (exiting) return;
        exiting = true; saveTimer.Stop();
        tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); trayIcon.Dispose();
        try { await store.SaveAsync(viewModel.CurrentSettings); } catch (Exception) { }
        await viewModel.DisposeAsync();
        Application.Current.Shutdown();
    }
    private static Icon CreateTrayIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias; graphics.Clear(Color.FromArgb(23, 100, 83));
            using var pen = new Pen(Color.FromArgb(224, 247, 204), 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            graphics.DrawLine(pen, 7, 13, 7, 19); graphics.DrawLine(pen, 13, 8, 13, 24); graphics.DrawLine(pen, 19, 5, 19, 27); graphics.DrawLine(pen, 25, 11, 25, 21);
        }
        var handle = bitmap.GetHicon();
        try { using var original = System.Drawing.Icon.FromHandle(handle); return (Icon)original.Clone(); }
        finally { DestroyIcon(handle); }
    }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(nint handle);
}
