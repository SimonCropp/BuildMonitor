/// <summary>
/// Where a line or a page of <see cref="FormPanel"/>'s bar goes, counted in its fields rather than
/// its pixels. The bar's own line is a fixed height and its page the height of the panel, so either
/// left a field cut in half at the edge, and a page could carry the field cut off at the bottom past
/// the top without it ever being shown whole.
/// <para>
/// Where no field fits, as with one taller than the panel, which a step to the next field would
/// carry past unread, it goes where the bar put it.
/// </para>
/// </summary>
static class FormScroll
{
    /// <param name="move">What the bar did, and where it put the value.</param>
    /// <param name="from">Where the value was before: the offset into the fields shown at their top.</param>
    /// <param name="heights">The height of each row of fields, top to bottom.</param>
    /// <param name="view">The height the fields show in.</param>
    public static int Target(ScrollMove move, int from, IReadOnlyList<int> heights, int view)
    {
        List<int> tops = [];
        var top = 0;
        foreach (var height in heights)
        {
            tops.Add(top);
            top += height;
        }

        var target = move.Kind switch
        {
            ScrollKind.LineOn => LineOn(tops, from, view),
            ScrollKind.LineBack => LineBack(tops, from, view),
            ScrollKind.PageOn => PageOn(tops, heights, from, view),
            ScrollKind.PageBack => PageBack(tops, heights, from, view),
            _ => null
        };

        if (target is { } value)
        {
            return value;
        }

        return move.Value;
    }

    /// <summary>
    /// The next field to the top.
    /// </summary>
    static int? LineOn(List<int> tops, int from, int view)
    {
        foreach (var top in tops)
        {
            if (top > from)
            {
                if (top - from > view)
                {
                    return null;
                }

                return top;
            }
        }

        return null;
    }

    /// <summary>
    /// The field above to the top.
    /// </summary>
    static int? LineBack(List<int> tops, int from, int view)
    {
        for (var index = tops.Count - 1; index >= 0; index--)
        {
            var top = tops[index];
            if (top < from)
            {
                if (from - top > view)
                {
                    return null;
                }

                return top;
            }
        }

        return null;
    }

    /// <summary>
    /// The field cut off at the bottom, or the one just below it, to the top.
    /// </summary>
    static int? PageOn(List<int> tops, IReadOnlyList<int> heights, int from, int view)
    {
        var bottom = from + view;
        for (var index = 0; index < tops.Count; index++)
        {
            if (tops[index] + heights[index] > bottom)
            {
                if (tops[index] <= from)
                {
                    return null;
                }

                return tops[index];
            }
        }

        return null;
    }

    /// <summary>
    /// The field cut off at the top, or the one just above it, whole at the bottom, with a field at
    /// the top.
    /// </summary>
    static int? PageBack(List<int> tops, IReadOnlyList<int> heights, int from, int view)
    {
        for (var index = tops.Count - 1; index >= 0; index--)
        {
            if (tops[index] >= from)
            {
                continue;
            }

            var need = tops[index] + heights[index] - view;
            foreach (var top in tops)
            {
                if (top >= need)
                {
                    if (top >= from)
                    {
                        return null;
                    }

                    return top;
                }
            }

            return null;
        }

        return null;
    }
}
