// Adapted from SportScout v2 src/SportScout.Presentation/Mvvm/RelayCommand.cs and AsyncRelayCommand.cs (read-only reference, C:\dev\SportScout);
// namespace changed to Sptb.Desktop.Mvvm, parameterless variants.
using System.Windows.Input;
using System.Windows.Threading;

namespace Sptb.Desktop.Mvvm;

/// <summary>
/// Raises <c>CanExecuteChanged</c> on the thread that made the command. A bound button asks its command again from that handler and refuses to be touched from another thread, while the
/// reasons to ask again (a language switch, a state change of a view model) can come from any thread. A command made on a thread without a dispatcher raises on the caller as before.
/// </summary>
internal static class CommandNotifier
{
    internal static Dispatcher? Owner() => Dispatcher.FromThread(Thread.CurrentThread);

    internal static void Raise(Dispatcher? owner, ICommand source, EventHandler? handler)
    {
        if (handler is null)
        {
            return;
        }

        if (owner is null || owner.CheckAccess())
        {
            handler(source, EventArgs.Empty);
        }
        else if (!owner.HasShutdownStarted)
        {
            _ = owner.BeginInvoke(() => handler(source, EventArgs.Empty));
        }
    }
}

/// <summary>A synchronous command. An exception from the action is not caught: use it only for work that cannot fail beyond a bug.</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private readonly Dispatcher? _owner = CommandNotifier.Owner();

    /// <summary>Creates the command.</summary>
    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    /// <inheritdoc/>
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc/>
    public bool CanExecute(object? parameter) => _canExecute is null || _canExecute(parameter);

    /// <inheritdoc/>
    public void Execute(object? parameter) => _execute(parameter);

    /// <summary>Tells bound controls to ask <see cref="CanExecute"/> again (on the thread that made the command, whatever thread this is called on).</summary>
    public void RaiseCanExecuteChanged() => CommandNotifier.Raise(_owner, this, CanExecuteChanged);
}

/// <summary>
/// An <see cref="ICommand"/> over an async method (no <c>async void</c>). While a run is in progress the command cannot execute again. A failure is never swallowed:
/// it goes to the required <c>onError</c> callback, which shows it; cancellation is not a failure.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Action<Exception> _onError;
    private readonly Func<bool>? _canExecute;
    private readonly Dispatcher? _owner = CommandNotifier.Owner();
    private Task? _running;

    /// <summary>Creates the command.</summary>
    public AsyncRelayCommand(Func<Task> execute, Action<Exception> onError, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _onError = onError ?? throw new ArgumentNullException(nameof(onError));
        _canExecute = canExecute;
    }

    /// <inheritdoc/>
    public event EventHandler? CanExecuteChanged;

    /// <summary>Gets a value indicating whether a run is in progress.</summary>
    public bool IsRunning => _running is { IsCompleted: false };

    /// <inheritdoc/>
    public bool CanExecute(object? parameter) => !IsRunning && (_canExecute is null || _canExecute());

    /// <inheritdoc/>
    public void Execute(object? parameter) => _ = ExecuteAsync(); // ExecuteAsync never faults: failures go to onError

    /// <summary>Runs the command and completes when it is done; never throws (failures go to the error callback).</summary>
    public Task ExecuteAsync()
    {
        if (IsRunning)
        {
            return _running!;
        }

        _running = RunAsync();
        RaiseCanExecuteChanged();
        return _running;
    }

    /// <summary>Tells bound controls to ask <see cref="CanExecute"/> again (on the thread that made the command, whatever thread this is called on).</summary>
    public void RaiseCanExecuteChanged() => CommandNotifier.Raise(_owner, this, CanExecuteChanged);

    private async Task RunAsync()
    {
        try
        {
            await _execute().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Cancelled or superseded by a newer request: not an error.
        }
        catch (Exception error)
        {
            // UI boundary: hand every failure to the callback that shows it.
            _onError(error);
        }
        finally
        {
            _running = null;
            RaiseCanExecuteChanged();
        }
    }
}
