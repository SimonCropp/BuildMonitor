/// <summary>
/// The managed mirrors of bm.h, sized against the header by hand: a field added on one side
/// and not the other reads every element after it at the wrong offset. The snapshot pins the
/// sizes so a change here is a deliberate one, made together with BM_VERSION.
/// </summary>
public class BmStructTests
{
    [Test]
    [Arguments(typeof(BmString), 8)]
    [Arguments(typeof(BmRow), 8 + 6 * 8 + 8 + 4 + 4 + 16 + 8)]
    [Arguments(typeof(BmChip), 4 * 8 + 4)]
    [Arguments(typeof(BmSpan), 2 * 8 + 4)]
    [Arguments(typeof(BmTooltip), 8 + 4)]
    [Arguments(typeof(BmField), 8 + 5 * 8 + 8)]
    [Arguments(typeof(BmButton), 2 * 8 + 4)]
    [Arguments(typeof(BmMenuItem), 8 + 4)]
    [Arguments(typeof(BmPlacement), 6 * 4)]
    // Two of the fours are padding: before the names' pointer, and at the end to the pointers'
    // alignment, as a C compiler pads it.
    [Arguments(typeof(BmList), 8 + 8 + 7 * 4 + 4 + 8 + 4 * 4 + 8 + 2 * 4 + 8 + 4 + 2 * 8 + 4)]
    [Arguments(typeof(BmTab), 3 * 8 + 4)]
    public async Task Sizes(Type type, int expected) =>
        await Assert.That(Marshal.SizeOf(type)).IsEqualTo(expected);

    [Test]
    public Task Layout() =>
        Verify(new
        {
            PointerSize = IntPtr.Size,
            Screen = Marshal.SizeOf<BmScreen>(),
            Input = Marshal.SizeOf<BmInput>(),
            ScreenOffsets = Offsets<BmScreen>(),
            InputOffsets = Offsets<BmInput>(),
            Keys = Enum.GetValues<BmKey>().Select(_ => $"{_}={(int) _}"),
            Version = Bm.ExpectedVersion
        });

    static IEnumerable<string> Offsets<T>() =>
        typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Select(_ => $"{_.Name}@{Marshal.OffsetOf<T>(_.Name)}");
}
