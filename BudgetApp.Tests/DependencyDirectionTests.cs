using System.Reflection;
using System.Xml.Linq;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Persistence;

namespace BudgetApp.Tests;

// Sens des dépendances : Desktop -> Infrastructure -> Core. Core ne dépend de rien d'autre que du framework .NET.
// Les contrôles portent à la fois sur les assemblies réellement référencées et sur les fichiers de projet.
public class DependencyDirectionTests
{
    private static readonly Assembly CoreAssembly = typeof(Money).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(DataLocation).Assembly;

    private static string[] ReferencedNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty).ToArray();

    private static XDocument LoadProject(string projectName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BudgetApp.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return XDocument.Load(Path.Combine(directory.FullName, projectName, projectName + ".csproj"));
    }

    private static string[] Includes(XDocument project, string elementName) =>
        project.Descendants(elementName).Select(element => (string?)element.Attribute("Include") ?? string.Empty).ToArray();

    [Fact]
    public void Core_ne_reference_ni_Microsoft_Data_Sqlite_ni_SQLitePCLRaw()
    {
        var names = ReferencedNames(CoreAssembly);

        Assert.DoesNotContain(names, name => name.StartsWith("Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.StartsWith("SQLitePCLRaw", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Core_ne_depend_que_du_framework_dotnet()
    {
        var names = ReferencedNames(CoreAssembly);

        Assert.All(names, name => Assert.True(
            name == "System" || name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib",
            $"Référence inattendue dans Core : {name}"));
    }

    [Fact]
    public void Le_projet_Core_ne_declare_ni_paquet_ni_reference_de_projet()
    {
        var project = LoadProject("BudgetApp.Core");

        Assert.Empty(Includes(project, "PackageReference"));
        Assert.Empty(Includes(project, "ProjectReference"));
    }

    [Fact]
    public void Infrastructure_ne_reference_ni_Desktop_ni_Tests()
    {
        var names = ReferencedNames(InfrastructureAssembly);

        Assert.Contains("Microsoft.Data.Sqlite", names);
        Assert.DoesNotContain("BudgetApp.Desktop", names);
        Assert.DoesNotContain("BudgetApp.Tests", names);
    }

    [Fact]
    public void Le_projet_Infrastructure_ne_depend_que_de_Core_et_de_Microsoft_Data_Sqlite_10_0_14()
    {
        var project = LoadProject("BudgetApp.Infrastructure");

        var projects = Includes(project, "ProjectReference");
        Assert.Single(projects);
        Assert.EndsWith("BudgetApp.Core.csproj", projects[0], StringComparison.Ordinal);

        var package = Assert.Single(project.Descendants("PackageReference"));
        Assert.Equal("Microsoft.Data.Sqlite", (string?)package.Attribute("Include"));
        Assert.Equal("10.0.14", (string?)package.Attribute("Version"));
    }
}
