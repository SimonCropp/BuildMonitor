/// <summary>
/// A path as a line with little room shows it: its start as %LocalAppData%, where it is in there,
/// which Explorer's address bar and Run take as typed. For showing only, since nothing in .NET opens
/// a path written that way.
/// </summary>
static class ShortPath
{
    const string variable = "LocalAppData";

    /// <summary>
    /// Taken from the variable rather than the known folder, so what is shown always leads back to
    /// the path. Only Windows expands one written this way, so elsewhere the path is left whole.
    /// </summary>
    public static string Of(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return path;
        }

        return Of(path, Environment.GetEnvironmentVariable(variable));
    }

    internal static string Of(string path, string? localAppData)
    {
        var root = localAppData?.TrimEnd('\\');
        if (string.IsNullOrEmpty(root) ||
            !path.StartsWith($@"{root}\", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return $"%{variable}%{path[root.Length..]}";
    }
}
