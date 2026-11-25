namespace Island;

internal sealed class RecentPlayback<T> where T : class
{
    private readonly Dictionary<T, bool> sessions = [];
    public bool Initialized { get; private set; }

    public IEnumerable<T> Sessions => sessions.Keys;
    public T? Selected { get; private set; }

    public void Initialize(T? current)
    {
        if (Initialized || sessions.Count == 0)
            return;
        Initialized = true;
        if (current is not null && sessions.ContainsKey(current))
        {
            Selected = current;
            return;
        }
        var playing = sessions.Where(entry => entry.Value).Select(entry => entry.Key).Take(2).ToArray();
        if (playing.Length == 1)
            Selected = playing[0];
    }

    public void Observe(T session, bool playing)
    {
        if (playing && Initialized && (!sessions.TryGetValue(session, out bool wasPlaying) || !wasPlaying))
            Selected = session;
        sessions[session] = playing;
    }

    public void Remove(T session)
    {
        sessions.Remove(session);
        if (EqualityComparer<T>.Default.Equals(Selected, session))
            Selected = null;
    }
}
