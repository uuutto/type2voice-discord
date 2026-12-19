using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Type2Voice.Presentation;
using Type2Voice.Windows;

namespace Type2Voice.Desktop;

public partial class SettingsWindow : Window
{
    private readonly DesktopSettings original;
    private readonly Func<DesktopSettings, Task<string?>> apply;
    private readonly WindowsCredentialStore credentials = new();
    private readonly WindowsCredentialStore doubaoCredentials = new("Type2Voice/Doubao");
    private readonly ObservableCollection<VoiceRow> voices;
    private readonly ObservableCollection<VoiceRow> doubaoVoices;
    private readonly ObservableCollection<PhraseRow> phrases;
    private bool applying;
    internal SettingsWindow(DesktopSettings settings, Func<DesktopSettings, Task<string?>> apply)
    {
        original = settings; this.apply = apply; InitializeComponent();
        voices = new(settings.Voices.Select(v => new VoiceRow { Name = v.Name, Id = v.Id }));
        doubaoVoices = new(settings.DoubaoVoices.Select(v => new VoiceRow { Name = v.Name, Id = v.Id }));
        phrases = new(settings.Phrases.Select(p => new PhraseRow { Text = p.Text }));
        VoicesGrid.ItemsSource = voices; PhrasesGrid.ItemsSource = phrases;
        DoubaoVoicesGrid.ItemsSource = doubaoVoices;
        ProviderCombo.SelectedIndex = settings.Provider == "Doubao" ? 1 : 0;
        ModelCombo.SelectedIndex = settings.Model == "speech-2.8-hd" ? 1 : 0;
        RegionCombo.SelectedIndex = new Uri(settings.Endpoint).Host == "api.minimax.io" ? 1 : 0;
        LoadDevices(settings.DeviceId); UpdateCredentialStatus();
        Closing += (_, e) => { if (applying) e.Cancel = true; };
    }
    private void LoadDevices(string selector)
    {
        try
        {
            var devices = AudioDevices.List(); DeviceCombo.ItemsSource = devices;
            DeviceCombo.SelectedItem = devices.FirstOrDefault(d => d.Id == selector) ?? devices.FirstOrDefault(d => d.Name.Contains(selector, StringComparison.OrdinalIgnoreCase));
            if (DeviceCombo.SelectedItem == null) ErrorText.Text = "原输出设备不可用，请重新选择。";
        }
        catch (Exception error) { ErrorText.Text = DesktopViewModel.FriendlyError(error); }
    }
    private void RefreshDevices(object sender, RoutedEventArgs e) => LoadDevices((DeviceCombo.SelectedItem as OutputDevice)?.Id ?? original.DeviceId);
    private void UpdateCredentialStatus()
    {
        try
        {
            CredentialStatus.Text = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MINIMAX_API_KEY")) ? "当前优先使用环境变量 MINIMAX_API_KEY" :
                string.IsNullOrWhiteSpace(credentials.Read()) ? "尚未保存密钥 · 已缓存短语仍可离线播放" : "已安全保存于 Windows 凭据管理器";
            DoubaoCredentialStatus.Text = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOUBAO_API_KEY")) ? "当前优先使用环境变量 DOUBAO_API_KEY" :
                string.IsNullOrWhiteSpace(doubaoCredentials.Read()) ? "尚未保存豆包密钥" : "豆包密钥已安全保存于 Windows 凭据管理器";
        }
        catch (Exception) { CredentialStatus.Text = "暂时无法读取 Windows 凭据管理器"; }
    }
    private void SaveDoubaoCredential(object sender, RoutedEventArgs e)
    {
        try { doubaoCredentials.Save(DoubaoApiKeyBox.Password.Trim()); DoubaoApiKeyBox.Clear(); UpdateCredentialStatus(); ErrorText.Text = "豆包密钥已保存，点击“保存并应用”以连接。"; }
        catch (Exception error) { ErrorText.Text = error.Message; }
    }
    private void RemoveDoubaoCredential(object sender, RoutedEventArgs e)
    {
        try { doubaoCredentials.Delete(); UpdateCredentialStatus(); ErrorText.Text = "豆包密钥已移除，点击“保存并应用”生效。"; }
        catch (Exception error) { ErrorText.Text = error.Message; }
    }
    private void SaveCredential(object sender, RoutedEventArgs e)
    {
        try { credentials.Save(ApiKeyBox.Password.Trim()); ApiKeyBox.Clear(); UpdateCredentialStatus(); ErrorText.Text = "密钥已保存，点击“保存并应用”以连接。"; }
        catch (Exception error) { ErrorText.Text = error.Message; }
    }
    private void RemoveCredential(object sender, RoutedEventArgs e)
    {
        try { credentials.Delete(); UpdateCredentialStatus(); ErrorText.Text = "已移除保存的密钥，点击“保存并应用”生效。"; }
        catch (Exception error) { ErrorText.Text = error.Message; }
    }
    private void ImportCredential(object sender, RoutedEventArgs e)
    {
        try
        {
            string? path = null;
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                var candidate = Path.Combine(folder.FullName, "config.yaml");
                if (File.Exists(candidate)) { path = candidate; break; }
            }
            if (path == null)
            {
                var picker = new OpenFileDialog { Filter = "旧配置文件|config.yaml;*.yaml;*.yml", Title = "选择旧程序配置（只读取 API Key）" };
                if (picker.ShowDialog(this) != true) return;
                path = picker.FileName;
            }
            var match = Regex.Match(File.ReadAllText(path), "(?m)^\\s*api_key:\\s*[\"']([^\"'\\r\\n]+)[\"']\\s*$");
            if (!match.Success) throw new ArgumentException("此文件未包含有效的带引号 api_key。");
            credentials.Save(match.Groups[1].Value); UpdateCredentialStatus(); ErrorText.Text = "旧配置密钥已安全导入，点击“保存并应用”生效。";
        }
        catch (Exception error) { ErrorText.Text = error.Message; }
    }
    private async void ApplySettings(object sender, RoutedEventArgs e)
    {
        try
        {
            VoicesGrid.CommitEdit(DataGridEditingUnit.Cell, true); VoicesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            DoubaoVoicesGrid.CommitEdit(DataGridEditingUnit.Cell, true); DoubaoVoicesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            PhrasesGrid.CommitEdit(DataGridEditingUnit.Cell, true); PhrasesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var voiceList = voices.Where(v => !string.IsNullOrWhiteSpace(v.Name) || !string.IsNullOrWhiteSpace(v.Id)).Select(v => new VoicePreset(v.Name.Trim(), v.Id.Trim())).ToList();
            var doubaoList = doubaoVoices.Where(v => !string.IsNullOrWhiteSpace(v.Name) || !string.IsNullOrWhiteSpace(v.Id)).Select(v => new VoicePreset(v.Name.Trim(), v.Id.Trim())).ToList();
            var settings = original with
            {
                DeviceId = (DeviceCombo.SelectedItem as OutputDevice)?.Id ?? "",
                Provider = ((ComboBoxItem)ProviderCombo.SelectedItem).Tag.ToString()!,
                DoubaoVoices = doubaoList,
                DoubaoVoiceId = doubaoList.Any(v => v.Id == original.DoubaoVoiceId) ? original.DoubaoVoiceId : doubaoList.FirstOrDefault()?.Id ?? "",
                Voices = voiceList,
                VoiceId = voiceList.Any(v => v.Id == original.VoiceId) ? original.VoiceId : voiceList.FirstOrDefault()?.Id ?? "",
                Phrases = phrases.Where(p => !string.IsNullOrWhiteSpace(p.Text)).Select(p => new PhrasePreset(p.Text.Trim())).ToList(),
                Model = ((ComboBoxItem)ModelCombo.SelectedItem).Content.ToString()!, Endpoint = ((ComboBoxItem)RegionCombo.SelectedItem).Tag.ToString()!
            };
            settings.Validate();
            if (ApiKeyBox.Password.Length > 0) { credentials.Save(ApiKeyBox.Password.Trim()); ApiKeyBox.Clear(); }
            if (DoubaoApiKeyBox.Password.Length > 0) { doubaoCredentials.Save(DoubaoApiKeyBox.Password.Trim()); DoubaoApiKeyBox.Clear(); }
            applying = true; ApplyButton.IsEnabled = false; ErrorText.Text = "正在保存并连接音频设备…";
            var error = await apply(settings);
            applying = false;
            if (error != null) { ErrorText.Text = error; return; }
            DialogResult = true;
        }
        catch (Exception error) { ErrorText.Text = error.Message; }
        finally { applying = false; ApplyButton.IsEnabled = true; }
    }
    public sealed class VoiceRow { public string Name { get; set; } = ""; public string Id { get; set; } = ""; }
    public sealed class PhraseRow { public string Text { get; set; } = ""; }
}
