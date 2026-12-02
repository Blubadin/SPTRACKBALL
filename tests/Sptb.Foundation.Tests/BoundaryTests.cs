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

    private static readonly string[] AllowedTestPackages =
    [
        "Microsoft.NET.Test.Sdk",
        "xunit",
        "xunit.runner.visualstudio",
    ];

    // T06: only Sptb.Storage may take packages, and only these two (both MIT, recorded in docs/licenses.md). Every other src project: none.
    private static readonly Dictionary<string, string[]> AllowedSrcPackages = new(StringComparer.Ordinal)
    {
        ["Sptb.Storage"] = ["Microsoft.Data.Sqlite", "Parquet.Net"],
    };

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
                    Assert.Equal(["Sptb.Domain"], references);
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
            var allowed = AllowedSrcPackages.TryGetValue(name, out var list) ? list : [];
            Assert.True(packages.All(p => allowed.Contains(p, StringComparer.Ordinal)),
                $"{name} declares PackageReference entries outside its allowlist: {string.Join(", ", packages.Except(allowed, StringComparer.Ordinal))}");
        }

        var testFiles = GetProjectFiles("tests");
        Assert.Contains("Sptb.Foundation.Tests", testFiles.Keys);

        foreach (var (name, path) in testFiles)
        {
            var project = XDocument.Load(path);
            Assert.DoesNotContain(project.Descendants(), x => x.Name.LocalName is "UseWPF" or "UseWindowsForms" or "UseWinUI");

            var packages = GetPackageReferences(project);
            if (name == "Sptb.Foundation.Tests")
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
