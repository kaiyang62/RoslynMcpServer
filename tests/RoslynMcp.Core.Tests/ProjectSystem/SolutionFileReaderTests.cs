using RoslynMcp.Core.ProjectSystem;
using RoslynMcp.Core.Tests.Fakes;

namespace RoslynMcp.Core.Tests.ProjectSystem;

public sealed class SolutionFileReaderTests
{
    [Fact]
    public void ReadProjectPaths_ClassicSolution_ReturnsCSharpProjectsOnly()
    {
        var fs = new InMemoryFileSystem().Add("All.sln", """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Legacy", "legacy\Legacy\Legacy.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Modern", "src\Modern\Modern.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "Solution Items", "Solution Items", "{33333333-3333-3333-3333-333333333333}"
            EndProject
            Project("{F184B08F-C81C-45F6-A57F-5ABD9991F28F}") = "VbLib", "vb\VbLib.vbproj", "{44444444-4444-4444-4444-444444444444}"
            EndProject
            """);

        var paths = new SolutionFileReader(fs).ReadProjectPaths(InMemoryFileSystem.PathOf("All.sln"));

        Assert.Equal(
            [InMemoryFileSystem.PathOf("legacy/Legacy/Legacy.csproj"), InMemoryFileSystem.PathOf("src/Modern/Modern.csproj")],
            paths);
    }

    [Fact]
    public void ReadProjectPaths_XmlSolution_ReturnsProjectsInFolders()
    {
        var fs = new InMemoryFileSystem().Add("All.slnx", """
            <Solution>
              <Folder Name="/legacy/">
                <Project Path="legacy/Legacy/Legacy.csproj" />
              </Folder>
              <Project Path="src\Modern\Modern.csproj" />
            </Solution>
            """);

        var paths = new SolutionFileReader(fs).ReadProjectPaths(InMemoryFileSystem.PathOf("All.slnx"));

        Assert.Equal(
            [InMemoryFileSystem.PathOf("legacy/Legacy/Legacy.csproj"), InMemoryFileSystem.PathOf("src/Modern/Modern.csproj")],
            paths);
    }
}
