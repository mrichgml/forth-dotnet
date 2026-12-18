using System.Windows.Input;

namespace Forth.Ide;

/// <summary>A command that runs an action (for key bindings and menus).</summary>
internal sealed class RelayCommand(Action run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => run();
}
