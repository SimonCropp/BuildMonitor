public class FormScrollTests
{
    // Six fields of 30, shown 100 at a time
    static readonly int[] even = [30, 30, 30, 30, 30, 30];

    [Test]
    [Arguments(ScrollKind.LineOn, 0, 30)]
    [Arguments(ScrollKind.LineOn, 10, 30)]
    [Arguments(ScrollKind.LineBack, 45, 30)]
    [Arguments(ScrollKind.LineBack, 30, 0)]
    // The field cut off at the bottom, or the one just below, comes to the top
    [Arguments(ScrollKind.PageOn, 0, 90)]
    [Arguments(ScrollKind.PageOn, 20, 120)]
    // The field just above, or the one cut off at the top, ends whole at the bottom
    [Arguments(ScrollKind.PageBack, 90, 0)]
    [Arguments(ScrollKind.PageBack, 100, 30)]
    public async Task AMoveGoesByFields(ScrollKind kind, int from, int expected) =>
        await Assert.That(FormScroll.Target(new(-1, kind), from, even, 100)).IsEqualTo(expected);

    [Test]
    public async Task APositionIsWhereTheBarPutIt() =>
        await Assert.That(FormScroll.Target(new(17, ScrollKind.Position), 0, even, 100)).IsEqualTo(17);

    // Past the last field, the bar's own step, which Apply then holds to the end
    [Test]
    [Arguments(ScrollKind.LineOn, 150)]
    [Arguments(ScrollKind.PageOn, 100)]
    [Arguments(ScrollKind.LineBack, 0)]
    [Arguments(ScrollKind.PageBack, 0)]
    public async Task NoFieldLeftIsTheBarsStep(ScrollKind kind, int from) =>
        await Assert.That(FormScroll.Target(new(-1, kind), from, even, 100)).IsEqualTo(-1);

    // A field taller than the panel is not skipped past unread
    [Test]
    [Arguments(ScrollKind.LineOn, 30)]
    [Arguments(ScrollKind.PageOn, 30)]
    [Arguments(ScrollKind.LineBack, 330)]
    [Arguments(ScrollKind.PageBack, 330)]
    public async Task ATallFieldIsTheBarsStep(ScrollKind kind, int from) =>
        await Assert.That(FormScroll.Target(new(-1, kind), from, [30, 300, 30], 100)).IsEqualTo(-1);

    // Yet comes to the top from above it
    [Test]
    public async Task ATallFieldComesToTheTop() =>
        await Assert.That(FormScroll.Target(new(-1, ScrollKind.PageOn), 0, [30, 300, 30], 100)).IsEqualTo(30);
}
