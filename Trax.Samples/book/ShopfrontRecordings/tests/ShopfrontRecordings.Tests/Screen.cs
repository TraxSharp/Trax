namespace ShopfrontRecordings;

// The checkout as one screen last heard it from its push.
internal sealed class Screen(string name)
{
    private readonly Lock _lock = new();

    public string Name { get; } = name;

    public long Revision { get; private set; }

    public string? State { get; private set; }

    // Takes a push; false when it is not newer than what the screen already shows.
    public bool Take(long revision, string? state)
    {
        lock (_lock)
        {
            if (revision <= Revision)
                return false;
            Revision = revision;
            State = state;
            return true;
        }
    }

    public bool Shows(string state)
    {
        lock (_lock)
            return string.Equals(State, state, StringComparison.Ordinal);
    }
}
