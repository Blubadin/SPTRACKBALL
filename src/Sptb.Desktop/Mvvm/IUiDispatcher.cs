using System.Windows.Threading;

namespace Sptb.Desktop.Mvvm;

/// <summary>Queues work for the UI thread without waiting for it (never Invoke: the player's frame handler must not block, IVideoPlayer threading rule).</summary>
public interface IUiDispatcher
{
    /// <summary>Queues <paramref name="action"/> on the UI thread and returns at once.</summary>
    void Post(Action action);
}

/// <summary><see cref="IUiDispatcher"/> over a WPF <see cref="Dispatcher"/>, using BeginInvoke at render priority (after pending input and data-binding work).</summary>
public sealed class DispatcherUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher _dispatcher;

    /// <summary>Creates the dispatcher wrapper.</summary>
    public DispatcherUiDispatcher(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    /// <inheritdoc/>
    public void Post(Action action) => _dispatcher.BeginInvoke(action, DispatcherPriority.Render);
}
