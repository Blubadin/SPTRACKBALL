namespace Sptb.Desktop.Shell;

/// <summary>AutomationIds added to the Calibrate page by T16p (camera model choice), kept in one block so that it merges cleanly.</summary>
public static partial class AutomationIds
{
    /// <summary>Calibrate: radio button for the straight-picture model (homography).</summary>
    public const string CalibrateModelHomography = "Calibrate.Model.Homography";

    /// <summary>Calibrate: radio button for the curved-panorama model (cylinder).</summary>
    public const string CalibrateModelCylinder = "Calibrate.Model.Cylinder";

    /// <summary>Calibrate (T28): button to auto-detect the pitch mask polygon from grass colour on the current frame.</summary>
    public const string CalibrateMaskDetect = "Calibrate.Mask.Detect";

    /// <summary>Calibrate (T28): check box to toggle interactive pitch mask polygon editing.</summary>
    public const string CalibrateMaskEdit = "Calibrate.Mask.Edit";

    /// <summary>Calibrate (T28): button to save the pitch mask polygon for the current video.</summary>
    public const string CalibrateMaskSave = "Calibrate.Mask.Save";

    /// <summary>Calibrate (T28): button to clear the saved pitch mask polygon for the current video.</summary>
    public const string CalibrateMaskClear = "Calibrate.Mask.Clear";

    /// <summary>Calibrate (T28): status line for the pitch mask polygon (vertices, grass ratio, wide-shot warning).</summary>
    public const string CalibrateMaskStatus = "Calibrate.Mask.Status";

    /// <summary>Calibrate (T28): warning line shown when the current frame is not a wide pitch shot.</summary>
    public const string CalibrateMaskWarning = "Calibrate.Mask.Warning";

    /// <summary>Calibrate (T28): hint line about dragging, inserting and removing polygon vertices (shown while editing).</summary>
    public const string CalibrateMaskEditHint = "Calibrate.Mask.EditHint";
}
