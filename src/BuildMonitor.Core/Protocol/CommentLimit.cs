/// <summary>
/// What was said on a pull request, small enough to answer with, as <see cref="LogTail"/> is for a
/// log. A busy one runs to hundreds of comments, and a bot's report to tens of thousands of
/// characters, which would fill an assistant's context, or be refused by its client, before it
/// reached the one thread still open.
/// <para>
/// Whatever is dropped is counted. Left out in silence, a thread nobody had answered would read as
/// a pull request with nothing left to do.
/// </para>
/// </summary>
static class CommentLimit
{
    /// <summary>
    /// The body of a <see cref="Verb.PullRequestComments"/> message that asks for the resolved
    /// threads and the hidden comments as well.
    /// </summary>
    public const string WithResolved = "resolved";

    /// <summary>
    /// The most of one comment, which is longer than people write and shorter than a bot's report.
    /// </summary>
    public const int CommentLength = 4000;

    /// <summary>
    /// The most of every comment together: about ten thousand tokens.
    /// </summary>
    public const int TotalLength = 40_000;

    /// <summary>
    /// What a comment costs beside its text, for its author, its date and the names of its fields.
    /// Without it a thousand one word comments would count for next to nothing.
    /// </summary>
    const int overhead = 100;

    public static PullRequestCommentsDto Take(PullRequestComments comments, bool includeResolved)
    {
        var resolved = 0;
        var open = new List<PullRequestThread>();
        foreach (var thread in comments.Threads)
        {
            if (includeResolved)
            {
                open.Add(thread);
                continue;
            }

            if (thread.Resolved == true)
            {
                resolved++;
                continue;
            }

            List<PullRequestComment> shown = [.. thread.Comments.Where(_ => !_.Hidden)];
            resolved += thread.Comments.Count - shown.Count;
            open.Add(thread with { Comments = shown });
        }

        var newest = Newest(open);
        var older = comments.NotRead;
        var threads = new List<PullRequestThreadDto>();
        foreach (var thread in open)
        {
            List<PullRequestCommentDto> kept = [.. thread.Comments.Where(newest.Contains).Select(Comment)];
            older += thread.Comments.Count - kept.Count;
            if (kept.Count > 0)
            {
                threads.Add(Thread(thread, kept));
            }
        }

        return new(threads, resolved, older);
    }

    /// <summary>
    /// The newest comments that fit, whichever thread each is in. By reference, since two people
    /// can say the same thing at once.
    /// </summary>
    static HashSet<PullRequestComment> Newest(List<PullRequestThread> threads)
    {
        var newest = new HashSet<PullRequestComment>(ReferenceEqualityComparer.Instance);
        var left = TotalLength;
        foreach (var comment in threads
                     .SelectMany(_ => _.Comments)
                     .OrderByDescending(_ => _.Created))
        {
            left -= Math.Min(comment.Text.Length, CommentLength) + overhead;
            if (left < 0)
            {
                break;
            }

            newest.Add(comment);
        }

        return newest;
    }

    static PullRequestThreadDto Thread(PullRequestThread thread, List<PullRequestCommentDto> comments) =>
        new(
            comments,
            thread.File,
            thread.Line,
            TrueOrNothing(thread.OnBase),
            TrueOrNothing(thread.Outdated),
            thread.Resolved);

    static PullRequestCommentDto Comment(PullRequestComment comment)
    {
        string? verdict = null;
        if (comment.Verdict != PullRequestReview.None)
        {
            verdict = comment.Verdict.ToString();
        }

        var cut = comment.Text.Length - CommentLength;
        if (cut <= 0)
        {
            return new(comment.Author, comment.Created, comment.Text, verdict);
        }

        return new(comment.Author, comment.Created, comment.Text[..CommentLength], verdict, cut);
    }

    static bool? TrueOrNothing(bool value)
    {
        if (value)
        {
            return true;
        }

        return null;
    }
}
