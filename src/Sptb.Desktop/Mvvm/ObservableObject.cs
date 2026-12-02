// Copied from SportScout v2 src/SportScout.Presentation/Mvvm/ObservableObject.cs (read-only reference, C:\dev\SportScout); namespace changed to Sptb.Desktop.Mvvm.
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Sptb.Desktop.Mvvm;

/// <summary>Minimal <see cref="INotifyPropertyChanged"/> base for view models (no MVVM library).</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Sets <paramref name="field"/> and raises <see cref="PropertyChanged"/> when the value changes.</summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>Raises <see cref="PropertyChanged"/>; an empty name tells bindings that every property may have changed.</summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
