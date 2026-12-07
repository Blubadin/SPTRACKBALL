using System.Xml.Linq;
using Xunit;

namespace Sptb.Foundation.Tests;

public sealed class BoundaryTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static readonly string[] DomainPeers =
    [
        "Sptb.Storage",
        "Sptb.Analytics",
        "Sptb.Input",
        "Sptb.Media",
        "Sptb.CvHost",
    ];

    private static readonly string[] AllSourceLibraries =
    [
        "Sptb.Domain",
        .. DomainPeers,
    ];

    // T05m: FFmpeg.AutoGen (MIT bindings to the LGPL FFmpeg DLLs) is allowed in Sptb.Media only.
    // T06: Microsoft.Data.Sqlite and Parquet.Net (both MIT) are allowed in Sptb.Storage only.
    // Every other src project: no packages.
    private static readonly Dictionary<string, string[]> AllowedSourcePackages = new(StringComparer.Ordinal)
    {
        ["Sptb.Media"] = ["FFmpeg.AutoGen"],
        ["Sptb.Storage"] = ["Microsoft.Data.Sqlite", "Parquet.Net"],
    };

    private const string WpfTestProject = "Sptb.Desktop.Tests";

    private static readonly string[] AllowedTestPackages =
    [
        "Microsoft.NET.Test.Sdk",
        "xunit",
        "xunit.runner.visualstudio",
    ];

    [Fact]
    public void Source_projects_obey_layer_boundaries_and_ui_isolation()
    {
        var srcFiles = GetProjectFiles("src");
        var expectedSrc = AllSourceLibraries.Append("Sptb.Desktop").OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedSrc, srcFiles.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray());

        foreach (var (name, path) in srcFiles)
        {
            var project = XDocument.Load(path);
            Assert.DoesNotContain(project.Descendants(), x => x.Name.LocalName is "UseWindowsForms" or "UseWinUI");

            var references = GetProjectReferences(path, project);

            if (name == "Sptb.Desktop")
            {
                Assert.Contains(project.Descendants(), x => x.Name.LocalName == "UseWPF" && string.Equals(x.Value, "true", StringComparison.OrdinalIgnoreCase));
                Assert.Equal(AllSourceLibraries.OrderBy(x => x, StringComparer.Ordinal), references.OrderBy(x => x, StringComparer.Ordinal));
            }
            else
            {
                Assert.DoesNotContain(project.Descendants(), x => x.Name.LocalName == "UseWPF");

                if (name == "Sptb.Domain")
                {
                    Assert.Empty(references);
                }
                else
                {
                    Assert.Contains(name, DomainPeers);
                    // T15: the CV host imports a finished run through ProjectStore.ImportCvRunAsync, so it may also reference Sptb.Storage.
                    var allowedReferences = name == "Sptb.CvHost" ? new[] { "Sptb.Domain", "Sptb.Storage" } : ["Sptb.Domain"];
                    Assert.Equal(allowedReferences, references.OrderBy(x => x, StringComparer.Ordinal));
                }
            }
        }
    }

    [Fact]
    public void Package_references_match_allowlist_and_exclude_src_projects()
    {
        foreach (var (name, path) in GetProjectFiles("src"))
        {
            var project = XDocument.Load(path);
            var packages = GetPackageReferences(project);
            var allowed = AllowedSourcePackages.TryGetValue(name, out var list) ? list : [];
            Assert.True(
                packages.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(allowed.OrderBy(x => x, StringComparer.Ordinal)),
                $"{name} may declare only [{string.Join(", ", allowed)}] as PackageReference, found: [{string.Join(", ", packages)}]");
        }

        var testFiles = GetProjectFiles("tests");
        Assert.Contains("Sptb.Foundation.Tests", testFiles.Keys);

        foreach (var (name, path) in testFiles)
        {
            var project = XDocument.Load(path);
            Assert.DoesNotContain(project.Descendants(), x => x.Name.LocalName is "UseWindowsForms" or "UseWinUI");

            // T05: only the desktop test project may use WPF (it renders the shell's controls on an STA thread).
            if (name != WpfTestProject)
            {
                Assert.DoesNotContain(project.Descendants(), x => x.Name.LocalName == "UseWPF");
            }

            var packages = GetPackageReferences(project);
            if (name is "Sptb.Foundation.Tests" or "Sptb.Media.Tests" or "Sptb.CvHost.Tests" or "Sptb.Input.Tests" or WpfTestProject)
            {
                Assert.Equal(AllowedTestPackages.OrderBy(x => x, StringComparer.Ordinal), packages.OrderBy(x => x, StringComparer.Ordinal));
            }
        }
    }

    [Fact]
    public void Project_reference_graph_is_acyclic_across_src_and_tests()
    {
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (name, path) in GetProjectFiles("src").Concat(GetProjectFiles("tests")))
        {
            var project = XDocument.Load(path);
            graph[name] = GetProjectReferences(path, project);
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        void Visit(string node)
        {
            if (visited.Contains(node))
            {
                return;
            }

            Assert.True(visiting.Add(node), $"Dependency cycle detected at {node}");
            if (graph.TryGetValue(node, out var deps))
            {
                foreach (var dep in deps)
                {
                    Visit(dep);
                }
            }

            visiting.Remove(node);
            visited.Add(node);
        }

        foreach (var node in graph.Keys)
        {
            Visit(node);
        }
    }

    private static Dictionary<string, string> GetProjectFiles(string folder)
    {
        var directory = Path.Combine(RepoRoot, folder);
        if (!Directory.Exists(directory))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return Directory
            .GetFiles(directory, "*.csproj", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetFileNameWithoutExtension(p), p => p, StringComparer.Ordinal);
    }

    private static string[] GetProjectReferences(string projectPath, XDocument project)
    {
        var projectDir = Path.GetDirectoryName(projectPath)!;
        return project
            .Descendants("ProjectReference")
            .Select(x =>
            {
                var include = (string?)x.Attribute("Include")
                    ?? throw new InvalidDataException($"Missing Include attribute on ProjectReference in {projectPath}.");
                var normalizedInclude = include.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                var targetPath = Path.GetFullPath(Path.Combine(projectDir, normalizedInclude));
                Assert.True(File.Exists(targetPath), $"Referenced project not found: {targetPath}");
                return Path.GetFileNameWithoutExtension(targetPath);
            })
            .ToArray();
    }

    private static string[] GetPackageReferences(XDocument project)
    {
        return project
            .Descendants("PackageReference")
            .Select(x => (string?)x.Attribute("Include")
                ?? throw new InvalidDataException("Missing Include attribute on PackageReference."))
            .ToArray();
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SPTRACKBALL.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate SPTRACKBALL.slnx from test base directory.");
    }
}
