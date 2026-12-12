using System.Windows.Input;

namespace ContextChecks;

internal sealed partial class CommandProbe : ICommand
{
    internal int Reads, Queries, Calls;
    public ICommand Save { get { Reads++; return this; } }
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    internal Action? DuringCheck;
    public bool CanExecute(object? parameter)
    {
        Queries++;
        DuringCheck?.Invoke();
        return parameter is "go";
    }
    public void Execute(object? parameter) => Calls++;
}
