/// <summary>
/// Windows only, since macOS and Linux move over a file whoever has it open.
/// </summary>
[RunOn(TUnit.Core.Enums.OS.Windows)]
public class FileSwapTests :
    IDisposable
{
    string directory = Directory.CreateTempSubdirectory().FullName;

    /// <summary>
    /// A tray started at login failed on the key file the last session left, which something was
    /// reading at that moment.
    /// </summary>
    [Test]
    public async Task ATrayBindsOnceTheOldKeyIsLetGo()
    {
        var file = Path.Combine(directory, "tray.key");
        await File.WriteAllTextAsync(file, "old");
        var reader = Hold(file);
        var binding = Task.Run(() =>
        {
            var bound = LocalServer.TryBind(0, out var server, file);
            return (bound, server);
        });
        await Task.Delay(200);
        await Assert.That(binding.IsCompleted).IsFalse();
        await reader.DisposeAsync();

        var (bound, server) = await binding;
        using (server)
        {
            await Assert.That(bound).IsTrue();
            await Assert.That(TrayKey.Read(file)).IsEquivalentTo(server!.Key);
        }
    }

    [Test]
    public async Task AFileNeverLetGoThrowsAndLeavesNoTemp()
    {
        var file = Path.Combine(directory, "held");
        var temp = $"{file}.tmp";
        await File.WriteAllTextAsync(file, "old");
        await File.WriteAllTextAsync(temp, "new");
        await using (Hold(file))
        {
            await Assert.That(() => FileSwap.Move(temp, file)).Throws<UnauthorizedAccessException>();
        }

        await Assert.That(File.Exists(temp)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("old");
    }

    static FileStream Hold(string file) =>
        new(file, FileMode.Open, FileAccess.Read, FileShare.Read);

    public void Dispose() =>
        Directory.Delete(directory, true);
}
