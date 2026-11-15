namespace Kryvnoq.Tests.Infrastructure;

internal sealed class TemporaryUserData : IDisposable
{
    public TemporaryUserData()
    {
        Root = Path.Combine(Path.GetTempPath(), $"kryvnoq-vm-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
