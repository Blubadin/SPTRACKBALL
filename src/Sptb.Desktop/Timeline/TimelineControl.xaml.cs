using System.Windows.Controls;

namespace Sptb.Desktop.Timeline;

/// <summary>Timeline user control for TagPage (T10).</summary>
public partial class TimelineControl : UserControl
{
    /// <summary>Creates the timeline control.</summary>
    public TimelineControl()
    {
        InitializeComponent();
        Loaded += (_, _) => TrackCanvas.RefreshThemeBrushes();
    }

    /// <summary>Gets the underlying track canvas.</summary>
    public TimelineTrackCanvas Canvas => TrackCanvas;
}
