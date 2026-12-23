using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Kernel.Wpf;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Changed(property);
        return true;
    }
}
public sealed class Command(Action<object?> execute) : ICommand
{
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute(parameter);
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}
public sealed class AsyncCommand(Func<Task> execute, Action<Exception> failed) : Observable, ICommand
{
    public bool Busy
    {
        get; private set;
    }
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => !Busy;
    public async void Execute(object? parameter)
    {
        if (Busy)
            return;
        Busy = true;
        Notify();
        try
        {
            await execute();
        }
        catch (Exception e) { failed(e); }
        finally { Busy = false; Notify(); }
    }
    private void Notify()
    {
        Changed(nameof(Busy));
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
