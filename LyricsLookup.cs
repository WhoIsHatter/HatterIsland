using System.Net.Http;
using System.Text.Json;

namespace Island;

internal sealed class LyricsLookup : IDisposable
{
    internal readonly record struct Track(string Title, string Artist, string Album = "");
    private readonly Dictionary<Track, (ToolLookups.LyricsResult Result, DateTimeOffset RetryAt)> cache = [];
    private readonly CancellationTokenSource lifetime = new();
    private (Track Track, Task<ToolLookups.LyricsResult> Work)? pending;
    private DateTimeOffset nextLookup;
    private bool disposed;

    public ToolLookups.LyricsResult? Get(Track track) => cache.TryGetValue(track, out var entry) ? entry.Result : null;
    public bool IsSearching(Track track) => pending is { } request && request.Track == track;

    public async Task<ToolLookups.LyricsResult?> SearchAsync(Track track, TimeSpan? duration, bool manual = false)
    {
        if (disposed)
            return null;
        if (pending is { } request)
        {
            if (request.Track == track)
                return await request.Work;
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        if (cache.TryGetValue(track, out var entry) &&
            (entry.Result.HasLyrics && !entry.Result.Failed || (!manual && now < entry.RetryAt)))
            return entry.Result;
        if (now < nextLookup)
            return null;

        var work = FetchAsync(track, duration, lifetime.Token);
        pending = (track, work);
        try
        {
            var result = await work;
            if (!disposed)
            {
                if (cache.Count >= 32 && !cache.ContainsKey(track))
                    cache.Remove(cache.Keys.First());
                cache[track] = (result, result.Failed
                    ? DateTimeOffset.UtcNow.AddMinutes(2) : DateTimeOffset.UtcNow.AddMinutes(15));
            }
            return result;
        }
        finally
        {
            nextLookup = DateTimeOffset.UtcNow.AddMilliseconds(500);
            pending = null;
        }
    }

    private static async Task<ToolLookups.LyricsResult> FetchAsync(Track track, TimeSpan? duration, CancellationToken cancellationToken)
    {
        try
        {
            return await ToolLookups.LyricsAsync(track.Title, track.Artist, duration, cancellationToken, track.Album);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return new([], Failed: true);
        }
    }

    public void Dispose()
    {
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
