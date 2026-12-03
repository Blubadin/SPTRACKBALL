using System.Globalization;

namespace Sptb.CvHost;

/// <summary>
/// Finds the Python that runs <c>python -m sptb_cv</c> (T15 item 1). Order: env <c>SPTB_CV_PYTHON</c> (an explicit choice: when it is set and the file is
/// missing that is an error, never a silent fallback to another interpreter, so a run is always made by the interpreter the user named), then
/// <c>&lt;app&gt;\cv\python.exe</c> (the installer layout of T25), then the developer venv <c>C:\SPTRACKBALL\cv\.venv\Scripts\python.exe</c>.
/// </summary>
public static class CvPythonLocator
{
    /// <summary>Environment variable that names the interpreter.</summary>
    public const string EnvironmentVariable = "SPTB_CV_PYTHON";

    /// <summary>Developer venv interpreter.</summary>
    public const string DevVenvPython = @"C:\SPTRACKBALL\cv\.venv\Scripts\python.exe";

    /// <summary>Resolves with the real environment, the folder of this app and the real file system.</summary>
    public static string Resolve() =>
        Resolve(Environment.GetEnvironmentVariable(EnvironmentVariable), AppContext.BaseDirectory, DevVenvPython, File.Exists);

    /// <summary>Resolves from explicit inputs (testable).</summary>
    /// <exception cref="CvHostException"><see cref="CvHostErrorCodes.PythonNotFound"/> with every place that was tried.</exception>
    public static string Resolve(string? environmentValue, string? appDirectory, string devVenvPython, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(devVenvPython);
        ArgumentNullException.ThrowIfNull(fileExists);
        var tried = new List<string>();

        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            var fromEnvironment = environmentValue.Trim();
            if (Path.IsPathFullyQualified(fromEnvironment) && fileExists(fromEnvironment))
            {
                return fromEnvironment;
            }

            throw new CvHostException(
                CvHostErrorCodes.PythonNotFound,
                string.Create(CultureInfo.InvariantCulture, $"{EnvironmentVariable} is set to '{fromEnvironment}' but that is not an existing absolute path to python.exe."));
        }

        tried.Add($"{EnvironmentVariable} (not set)");
        if (!string.IsNullOrWhiteSpace(appDirectory))
        {
            var bundled = Path.Combine(appDirectory, "cv", "python.exe");
            if (fileExists(bundled))
            {
                return bundled;
            }

            tried.Add(bundled);
        }

        if (fileExists(devVenvPython))
        {
            return devVenvPython;
        }

        tried.Add(devVenvPython);
        throw new CvHostException(CvHostErrorCodes.PythonNotFound, "No Python interpreter found. Tried: " + string.Join("; ", tried));
    }
}
