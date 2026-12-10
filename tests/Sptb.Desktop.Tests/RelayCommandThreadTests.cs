using Sptb.Desktop.Mvvm;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>A command raises CanExecuteChanged on the thread that made it, whatever thread asks (a bound button refuses to be touched from another thread).</summary>
public sealed class RelayCommandThreadTests
{
    [Fact]
    public async Task A_command_made_on_the_dispatcher_raises_on_the_dispatcher_even_when_asked_from_another_thread()
    {
        int? dispatcherThread = null;
        var raisedOn = new List<int>();
        var relay = await Sta.RunAsync(() =>
        {
            dispatcherThread = Environment.CurrentManagedThreadId;
            var command = new RelayCommand(_ => { });
            command.CanExecuteChanged += (_, _) => raisedOn.Add(Environment.CurrentManagedThreadId);
            return Task.FromResult(command);
        });
        var asyncCommand = await Sta.RunAsync(() =>
        {
            var command = new AsyncRelayCommand(() => Task.CompletedTask, _ => { });
            command.CanExecuteChanged += (_, _) => raisedOn.Add(Environment.CurrentManagedThreadId);
            return Task.FromResult(command);
        });

        await Task.Run(() =>
        {
            relay.RaiseCanExecuteChanged();
            asyncCommand.RaiseCanExecuteChanged();
        });
        await Sta.RunAsync(Sta.DrainAsync);

        Assert.Equal(2, raisedOn.Count);
        Assert.All(raisedOn, id => Assert.Equal(dispatcherThread, id));
    }

    [Fact]
    public void A_command_made_on_a_thread_without_a_dispatcher_raises_on_the_caller()
    {
        var count = 0;
        var command = new RelayCommand(_ => { });
        command.CanExecuteChanged += (_, _) => count++;

        command.RaiseCanExecuteChanged();

        Assert.Equal(1, count);
    }
}
