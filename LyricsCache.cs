namespace DynamicIsland;

// A UI-owned FIFO. Limit the count, the number of Line values and the UTF-16 text payload independently.
internal sealed class LyricsCache<T>(int maxTracks, int maxLines, int maxCharacters) where T : class
{
    sealed record Entry(string Key, T Value, long Lines, long Characters);
    readonly LinkedList<Entry> _entries = new();
    long _lines, _characters;

    public T? Find(string key) => _entries.FirstOrDefault(e => e.Key == key)?.Value;

    public void Remember(string key, T value, long lines, long characters)
    {
        if (lines <= 0 || lines > maxLines || characters < 0 || characters > maxCharacters) return;

        for (var node = _entries.First; node != null; node = node.Next)
        {
            if (node.Value.Key != key) continue;
            Remove(node);
            break;
        }

        while (_entries.First is { } oldest &&
               (_entries.Count >= maxTracks || _lines + lines > maxLines || _characters + characters > maxCharacters))
            Remove(oldest);
        _entries.AddLast(new Entry(key, value, lines, characters));
        _lines += lines;
        _characters += characters;
    }

    void Remove(LinkedListNode<Entry> node)
    {
        _lines -= node.Value.Lines;
        _characters -= node.Value.Characters;
        _entries.Remove(node);
    }

    public void Clear()
    {
        _entries.Clear();
        _lines = _characters = 0;
    }
}
