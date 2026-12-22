/// <summary>
/// Text a CI service or a code host holds, which someone other than the user may have written,
/// made fit to set into a prompt.
/// <para>
/// A prompt is read by an assistant that acts on what it reads, and a pull request's title, its
/// branch, or a commit's subject is whatever its author typed. Set in as it stood, a line break in
/// one began a line of the prompt's own, a heading or a numbered step of the author's choosing,
/// and a branch name in a command ran as shell.
/// </para>
/// </summary>
static class PromptText
{
    /// <summary>
    /// <paramref name="text"/> on one line: control characters and runs of whitespace, line and
    /// paragraph separators among them, as one space, and none at either end.
    /// </summary>
    public static string Line(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var character in text)
        {
            if (char.IsControl(character) ||
                char.IsWhiteSpace(character))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Whether a branch name can go into a shell command as it stands: letters, digits, dot, dash,
    /// underscore and slash, and no leading dash, which git takes for an option. Git lets a branch
    /// be named with a semicolon, a pipe, a dollar, a backtick or a quote, and a command holding
    /// one runs whatever follows it.
    /// </summary>
    public static bool IsPlain(string name) =>
        name.Length > 0 &&
        name[0] != '-' &&
        name.All(_ => char.IsAsciiLetterOrDigit(_) || _ is '.' or '-' or '_' or '/');
}
