namespace FleetWatch.Tests;

internal sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("fleetwatch-tests-").FullName;

    public string FilePath(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(Path))
        {
            File.Delete(file);
        }

        Directory.Delete(Path);
    }
}
