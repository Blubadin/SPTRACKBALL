namespace Sptb.Desktop.Pages;

/// <summary>
/// Maps picture pixels (origin top-left of the picture) to the Calibrate image area and back, with zoom and pan on top of the "fit the whole picture" view. Zoom 1 shows the whole picture centred;
/// pan is a shift in control units. Pure maths: the page keeps zoom and pan, tests need no window.
/// </summary>
/// <param name="SourceWidth">Picture width in pixels.</param>
/// <param name="SourceHeight">Picture height in pixels.</param>
/// <param name="ControlWidth">Width of the image area.</param>
/// <param name="ControlHeight">Height of the image area.</param>
/// <param name="Zoom">Zoom factor (1 = whole picture).</param>
/// <param name="PanX">Horizontal shift in control units.</param>
/// <param name="PanY">Vertical shift in control units.</param>
public readonly record struct CalibrateViewMapper(double SourceWidth, double SourceHeight, double ControlWidth, double ControlHeight, double Zoom = 1, double PanX = 0, double PanY = 0)
{
    /// <summary>Smallest zoom (the whole picture).</summary>
    public const double MinZoom = 1;

    /// <summary>Largest zoom.</summary>
    public const double MaxZoom = 32;

    /// <summary>How much of the picture must stay inside the area when panning (control units).</summary>
    public const double KeepVisible = 60;

    /// <summary>Gets the picture-pixel to control-unit scale; 0 when a size is empty.</summary>
    public double Scale
    {
        get
        {
            if (!(SourceWidth > 0) || !(SourceHeight > 0) || !(ControlWidth > 0) || !(ControlHeight > 0))
            {
                return 0;
            }

            return Math.Min(ControlWidth / SourceWidth, ControlHeight / SourceHeight) * Math.Clamp(Zoom, MinZoom, MaxZoom);
        }
    }

    /// <summary>Gets the left edge of the picture in control units.</summary>
    public double OffsetX => ((ControlWidth - (SourceWidth * Scale)) / 2) + PanX;

    /// <summary>Gets the top edge of the picture in control units.</summary>
    public double OffsetY => ((ControlHeight - (SourceHeight * Scale)) / 2) + PanY;

    /// <summary>Maps a picture point to control units.</summary>
    public (double X, double Y) SourceToControl(double x, double y) => (OffsetX + (x * Scale), OffsetY + (y * Scale));

    /// <summary>Maps a control point to picture pixels; null when the area is empty. Points outside the picture map outside [0, W] × [0, H].</summary>
    public (double X, double Y)? ControlToSource(double x, double y)
    {
        var s = Scale;
        return s > 0 ? ((x - OffsetX) / s, (y - OffsetY) / s) : null;
    }

    /// <summary>True when the picture point lies inside the picture.</summary>
    public bool IsInsidePicture(double x, double y) => x >= 0 && y >= 0 && x <= SourceWidth && y <= SourceHeight;

    /// <summary>Zooms by <paramref name="factor"/> so that the picture point under (<paramref name="controlX"/>, <paramref name="controlY"/>) stays under it.</summary>
    public CalibrateViewMapper ZoomedAt(double controlX, double controlY, double factor)
    {
        var anchor = ControlToSource(controlX, controlY);
        var zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        if (anchor is not { } point || !double.IsFinite(zoom))
        {
            return this with { Zoom = double.IsFinite(zoom) ? zoom : Zoom };
        }

        var next = this with { Zoom = zoom, PanX = 0, PanY = 0 };
        var scale = next.Scale;
        var panX = controlX - (point.X * scale) - ((ControlWidth - (SourceWidth * scale)) / 2);
        var panY = controlY - (point.Y * scale) - ((ControlHeight - (SourceHeight * scale)) / 2);
        return (next with { PanX = panX, PanY = panY }).Clamped();
    }

    /// <summary>Shifts the view by (<paramref name="dx"/>, <paramref name="dy"/>) control units.</summary>
    public CalibrateViewMapper PannedBy(double dx, double dy) => (this with { PanX = PanX + dx, PanY = PanY + dy }).Clamped();

    /// <summary>The whole picture, centred.</summary>
    public CalibrateViewMapper Fitted() => this with { Zoom = 1, PanX = 0, PanY = 0 };

    /// <summary>Keeps at least <see cref="KeepVisible"/> control units of the picture inside the area, so it can never be lost off screen.</summary>
    public CalibrateViewMapper Clamped()
    {
        var s = Scale;
        if (s <= 0)
        {
            return this;
        }

        var width = SourceWidth * s;
        var height = SourceHeight * s;
        var centredX = (ControlWidth - width) / 2;
        var centredY = (ControlHeight - height) / 2;
        var keepX = Math.Min(KeepVisible, width);
        var keepY = Math.Min(KeepVisible, height);
        var minPanX = keepX - width - centredX;
        var maxPanX = ControlWidth - keepX - centredX;
        var minPanY = keepY - height - centredY;
        var maxPanY = ControlHeight - keepY - centredY;
        return this with { PanX = Math.Clamp(PanX, minPanX, maxPanX), PanY = Math.Clamp(PanY, minPanY, maxPanY) };
    }
}
