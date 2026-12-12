namespace Audit.Tests;

/// <summary>A scan root written for one test.</summary>
sealed class TempEstate : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("audit-test-").FullName;

    public string Write(string path, string content)
    {
        var full = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public TempEstate Project(string name, string frameworkVersion, string source, string references = "")
    {
        Write($"{name}/{name}.csproj", $"""
            <Project ToolsVersion="4.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><AssemblyName>{name}</AssemblyName><TargetFrameworkVersion>{frameworkVersion}</TargetFrameworkVersion></PropertyGroup>
              <ItemGroup>{references}<Compile Include="Code.cs" /></ItemGroup>
            </Project>
            """);
        Write($"{name}/Code.cs", source);
        return this;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
