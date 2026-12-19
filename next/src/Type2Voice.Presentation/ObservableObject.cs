using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Type2Voice.Presentation;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; Notify(name); return true;
    }
}

public sealed class RelayCommand(Action<object?> action, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => action(parameter);
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class PhraseItem(PhrasePreset preset) : ObservableObject
{
    public string Text => preset.Text;
    private string cacheLabel = "待准备";
    public string CacheLabel { get => cacheLabel; set => Set(ref cacheLabel, value); }
}
