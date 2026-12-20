/// <summary>
/// The rules for picking out several rows of a list together, whichever list: what a Control
/// click, a Shift click, Shift and an arrow, and Control and A do to the rows picked, the anchor
/// and the selection. Worked over each row's key, which is all a list has to say about its rows, so
/// the builds and the pull requests cannot come to pick differently. A row with no key, a group's
/// or a section's header, stands for rows acted on one at a time and is never picked.
/// <para>
/// Keys rather than indexes, so a poll that re-sorts a list leaves the same rows picked rather than
/// whichever moved into their places. The set's own comparer is kept through every change, so a
/// list whose keys match ignoring case, as a pull request's URL does, goes on matching that way.
/// </para>
/// </summary>
static class RowPicks
{
    /// <summary>
    /// The rows picked that are still shown, by index, in order and each key once. Empty where fewer
    /// than two are: one alone is just the selection, and a command acts on it as it always did.
    /// </summary>
    public static ImmutableArray<int> Shown(ImmutableArray<string?> keys, ImmutableHashSet<string> marked)
    {
        if (marked.Count < 2)
        {
            return [];
        }

        var shown = ImmutableArray.CreateBuilder<int>();
        var seen = new HashSet<string>(marked.KeyComparer);
        for (var index = 0; index < keys.Length; index++)
        {
            if (keys[index] is { } key &&
                marked.Contains(key) &&
                seen.Add(key))
            {
                shown.Add(index);
            }
        }

        if (shown.Count < 2)
        {
            return [];
        }

        return shown.ToImmutable();
    }

    /// <summary>
    /// A row clicked with Control: picked out beside those already picked, or put back if it was.
    /// The first such click picks out the selected row as well, which was the selection a moment
    /// before and would otherwise drop out from under the click meant to add to it. The click moves
    /// the selection there and leaves the row as the anchor a Shift click ranges from. A row with no
    /// key is the caller's to handle, as a plain click.
    /// </summary>
    public static Pick Toggle(ImmutableArray<string?> keys, Pick pick, int row)
    {
        var key = keys[row]!;
        var picked = Picked(keys, pick);
        var marked = picked.Remove(key);
        if (ReferenceEquals(marked, picked))
        {
            marked = picked.Add(key);
        }

        return Settle(keys, new(marked, key, row));
    }

    /// <summary>
    /// A row clicked with Shift, or the selection moved with Shift and an arrow: every row from the
    /// anchor to it picked out, those between included, and a row with no key in the range passed
    /// over rather than ending it. The anchor stays where it was, so the range can be widened or
    /// narrowed again from the same row, as every list does.
    /// </summary>
    /// <param name="add">With Control too: the range joins the rows already picked, rather than
    /// taking their place.</param>
    public static Pick Range(ImmutableArray<string?> keys, Pick pick, int row, bool add)
    {
        var anchor = AnchorRow(keys, pick);
        var marked = add ? Picked(keys, pick) : pick.Marked.Clear();
        for (var index = Math.Min(anchor, row); index <= Math.Max(anchor, row); index++)
        {
            if (keys[index] is { } key)
            {
                marked = marked.Add(key);
            }
        }

        // A range that holds one row, the anchor's with only a group's or a section's beside it,
        // leaves the selection where it went rather than back on the anchor: there, Shift and Down
        // onto a header came back to the row above every time, and could never reach past it.
        if (marked.Count < 2)
        {
            return new(marked.Clear(), KeyAt(keys, anchor), row);
        }

        return new(marked, KeyAt(keys, anchor), row);
    }

    /// <summary>
    /// Every row with a key picked out. The rows a closed group or section hides have none to show
    /// them picked, so are left out.
    /// </summary>
    public static Pick All(ImmutableArray<string?> keys, Pick pick)
    {
        var marked = pick.Marked.Clear().ToBuilder();
        foreach (var key in keys)
        {
            if (key is not null)
            {
                marked.Add(key);
            }
        }

        return Settle(keys, pick with
        {
            Marked = marked.ToImmutable()
        });
    }

    /// <summary>
    /// The picked rows a change to the rows has left shown, or none where fewer than two are left,
    /// so a row that left the list does not come back picked when it next shows. The same set when
    /// every one is still there.
    /// </summary>
    public static ImmutableHashSet<string> StillShown(ImmutableHashSet<string> marked, IEnumerable<string?> keys)
    {
        if (marked.Count == 0)
        {
            return marked;
        }

        var shown = marked.Clear().ToBuilder();
        foreach (var key in keys)
        {
            if (key is not null &&
                marked.Contains(key))
            {
                shown.Add(key);
            }
        }

        if (shown.Count == marked.Count)
        {
            return marked;
        }

        if (shown.Count < 2)
        {
            return marked.Clear();
        }

        return shown.ToImmutable();
    }

    /// <summary>
    /// The rows picked now, or the selected one alone where none are, which a Control click adds
    /// to. Only those still shown: a key left behind by a filter would come back picked when the
    /// filter was cleared, having been out of sight for every command in between.
    /// </summary>
    static ImmutableHashSet<string> Picked(ImmutableArray<string?> keys, Pick pick)
    {
        var empty = pick.Marked.Clear();
        var shown = Shown(keys, pick.Marked);
        if (!shown.IsEmpty)
        {
            return empty.Union(shown.Select(_ => keys[_]!));
        }

        if (KeyAt(keys, pick.Selected) is { } selected)
        {
            return empty.Add(selected);
        }

        return empty;
    }

    /// <summary>
    /// Holds two or more picked rows. One left alone becomes the selection, wherever the selection
    /// was, since it is the one row the user still has picked: putting back the selected one of a
    /// pair left the other looking unpicked and the put back one looking chosen.
    /// </summary>
    static Pick Settle(ImmutableArray<string?> keys, Pick pick)
    {
        if (pick.Marked.Count >= 2)
        {
            return pick;
        }

        var settled = pick with
        {
            Marked = pick.Marked.Clear()
        };
        if (pick.Marked.Count == 0)
        {
            return settled;
        }

        for (var index = 0; index < keys.Length; index++)
        {
            if (keys[index] is { } key &&
                pick.Marked.Contains(key))
            {
                return settled with
                {
                    Selected = index
                };
            }
        }

        return settled;
    }

    /// <summary>
    /// The row a range starts from: the anchor's, where it is still shown, otherwise the selected
    /// one.
    /// </summary>
    static int AnchorRow(ImmutableArray<string?> keys, Pick pick)
    {
        if (pick.Anchor is { } anchor)
        {
            for (var index = 0; index < keys.Length; index++)
            {
                if (keys[index] is { } key &&
                    pick.Marked.KeyComparer.Equals(key, anchor))
                {
                    return index;
                }
            }
        }

        return Math.Clamp(pick.Selected, 0, Math.Max(0, keys.Length - 1));
    }

    static string? KeyAt(ImmutableArray<string?> keys, int row)
    {
        if (row < 0 ||
            row >= keys.Length)
        {
            return null;
        }

        return keys[row];
    }
}
