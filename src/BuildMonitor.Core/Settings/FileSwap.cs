/// <summary>
/// Moves a file written beside another over it. Windows refuses that while anything has the old file
/// open, and a virus scanner, an indexer or another BuildMonitor process reading it does for a
/// moment, most of all just after a login. Moved once and trusted, a tray started at login found the
/// key the last session left held that way, and failed to start.
/// </summary>
static class FileSwap
{
    const int attempts = 40;
    static readonly TimeSpan pause = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Tries for about two seconds. The refusal is an <see cref="UnauthorizedAccessException"/>, which
    /// is not an <see cref="IOException"/>, so both are waited out. A move that never succeeds throws,
    /// and takes the temp file with it rather than leave a copy of a key or a secret behind.
    /// </summary>
    public static void Move(string temp, string path)
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                File.Move(temp, path, true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == attempts)
                {
                    TryDelete(temp);
                    throw;
                }
            }

            Thread.Sleep(pause);
        }
    }

    static void TryDelete(string temp)
    {
        try
        {
            File.Delete(temp);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
