/// <summary>
/// What of a pull request's comments is answered with, and that whatever is not is counted: left
/// out in silence, a thread still open would read as nothing left to do.
/// </summary>
public class CommentLimitTests
{
    static PullRequestComment Said(string text, int minute = 0, bool hidden = false) =>
        new("jdoe", Fixtures.Now + TimeSpan.FromMinutes(minute), text, Hidden: hidden);

    static PullRequestComments Mixed() =>
        new(
        [
            new([Said("Old coverage", hidden: true), Said("Ready", 1)]),
            new([Said("Open", 2)], "src/Open.cs", 4, Resolved: false),
            new([Said("Done", 3), Said("Thanks", 4)], "src/Done.cs", 9, Resolved: true),
            new([Said("Spam", 5, hidden: true)], "src/Spam.cs", 1, Resolved: false)
        ]);

    /// <summary>
    /// A resolved thread counts once, whatever it holds, and a thread left with nothing is not
    /// listed empty.
    /// </summary>
    [Test]
    public async Task ResolvedAndHiddenAreLeftOutAndCounted()
    {
        var taken = CommentLimit.Take(Mixed(), false);
        await Assert.That(taken.Threads.SelectMany(_ => _.Comments).Select(_ => _.Text)).IsEquivalentTo(["Ready", "Open"]);
        await Assert.That(taken.Threads.Count).IsEqualTo(2);
        await Assert.That(taken.ResolvedLeftOut).IsEqualTo(3);
        await Assert.That(taken.OlderLeftOut).IsEqualTo(0);
    }

    [Test]
    public async Task AskedForTheyAreAllThere()
    {
        var taken = CommentLimit.Take(Mixed(), true);
        await Assert.That(taken.Threads.Count).IsEqualTo(4);
        await Assert.That(taken.Threads.Sum(_ => _.Comments.Count)).IsEqualTo(6);
        await Assert.That(taken.ResolvedLeftOut).IsEqualTo(0);
    }

    [Test]
    public async Task ALongCommentIsCutAndSaysHowMuch()
    {
        var whole = Said(new('a', CommentLimit.CommentLength));
        var longer = Said(new('b', CommentLimit.CommentLength + 25), 1);
        var comments = CommentLimit.Take(new([new([whole, longer])]), false).Threads.Single().Comments;
        await Assert.That(comments[0].Text.Length).IsEqualTo(CommentLimit.CommentLength);
        await Assert.That(comments[0].CharactersCut).IsNull();
        await Assert.That(comments[1].Text.Length).IsEqualTo(CommentLimit.CommentLength);
        await Assert.That(comments[1].CharactersCut).IsEqualTo(25);
    }

    /// <summary>
    /// The newest are kept whichever thread they are in, still in the order of their threads, and
    /// the rest join those the host was not asked for. A thread whose every comment is too old goes
    /// with them.
    /// </summary>
    [Test]
    public async Task PastTheTotalTheNewestAreKept()
    {
        static string Text(char letter) =>
            new(letter, CommentLimit.CommentLength);

        var old = new PullRequestThread([Said(Text('o'), -10), Said(Text('p'), -9)], "src/Old.cs", 1, Resolved: false);
        var busy = new PullRequestThread([.. Enumerable.Range(0, 12).Select(_ => Said(Text((char) ('a' + _)), _))]);
        var taken = CommentLimit.Take(new([old, busy], NotRead: 5), false);

        var kept = taken.Threads.Single().Comments;
        await Assert.That(kept.Count).IsEqualTo(9);
        await Assert.That(new string([.. kept.Select(_ => _.Text[0])])).IsEqualTo("defghijkl");
        await Assert.That(taken.OlderLeftOut).IsEqualTo(5 + 2 + 3);
        await Assert.That(kept.Sum(_ => _.Text.Length)).IsLessThanOrEqualTo(CommentLimit.TotalLength);
    }

    /// <summary>
    /// The text alone would let hundreds of short ones through, each of which also costs its author,
    /// its date and the names of its fields.
    /// </summary>
    [Test]
    public async Task ManyShortOnesAreHeldToTheTotalToo()
    {
        var chatter = new PullRequestThread([.. Enumerable.Range(0, 1000).Select(_ => Said("+1", _))]);
        var taken = CommentLimit.Take(new([chatter]), false);
        await Assert.That(taken.Threads.Single().Comments.Count).IsLessThan(400);
        await Assert.That(taken.Threads.Single().Comments.Count + taken.OlderLeftOut).IsEqualTo(1000);
    }

    /// <summary>
    /// Two people saying the same thing at the same moment are two comments.
    /// </summary>
    [Test]
    public async Task EqualCommentsAreBothKept()
    {
        var taken = CommentLimit.Take(new([new([Said("+1"), Said("+1")])]), false);
        await Assert.That(taken.Threads.Single().Comments.Count).IsEqualTo(2);
        await Assert.That(taken.OlderLeftOut).IsEqualTo(0);
    }
}
