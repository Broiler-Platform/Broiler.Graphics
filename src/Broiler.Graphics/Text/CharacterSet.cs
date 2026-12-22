using System.Collections.Generic;

namespace Broiler.Graphics.Text;

/// <summary>A set of characters, with a bit for each: 5 KB for all of a Chinese font, and less than 1 KB for most others.</summary>
internal sealed class CharacterSet
{
    /// <summary>The bits of 256 characters each, by their number divided by 256.</summary>
    private readonly Dictionary<int, ulong[]> _blocks = [];

    public int Count { get; private set; }

    public bool Contains(int codepoint) =>
        _blocks.TryGetValue(codepoint >> 8, out ulong[]? block) && (block[(codepoint >> 6) & 3] & (1UL << codepoint)) != 0;

    public void Add(int codepoint)
    {
        if (Contains(codepoint))
            return;

        if (!_blocks.TryGetValue(codepoint >> 8, out ulong[]? block))
            _blocks.Add(codepoint >> 8, block = new ulong[4]);

        block[(codepoint >> 6) & 3] |= 1UL << codepoint;
        Count++;
    }
}
