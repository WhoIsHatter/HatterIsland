using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Island;

internal static partial class ToolLookups
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    internal sealed record SongWord(string Text, TimeSpan Start, TimeSpan End);
    internal sealed record SongLine(TimeSpan Time, string Text, IReadOnlyList<SongWord>? Words = null);
    internal sealed record LyricsResult(IReadOnlyList<SongLine> Lines, IReadOnlyList<SongLine>? Plain = null,
        string? Source = null, bool Failed = false)
    {
        public bool HasLyrics => Lines.Count > 0 || Plain is { Count: > 0 };
    }

    static ToolLookups() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("FloatingIsland/1.0");

    public static async Task<LyricsResult> LyricsAsync(string title, string artist, TimeSpan? duration,
        CancellationToken cancellationToken, string album = "")
    {
        string track = Uri.EscapeDataString(title);
        string performer = Uri.EscapeDataString(artist);
        bool failed = false;
        async Task<T?> TrySource<T>(Func<CancellationToken, Task<T>> request) where T : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try { return await request(timeout.Token); }
            catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; }
            catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException ||
                (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                failed = true;
                return null;
            }
        }

        var primary = await TrySource(token => SearchLrclib(track, performer, title, artist, duration, token));
        if (primary is { HasLyrics: false } && artist.Length > 0)
            primary = await TrySource(token => SearchLrclib(track, "", title, artist, duration, token)) ?? primary;
        if (primary is { Lines.Count: > 0 })
            return primary;
        if (artist.Length > 0)
        {
            using var candidates = await TrySource(token => JsonAsync(
                $"https://api.lrc.cx/jsonapi?title={track}&artist={performer}", token));
            if (candidates is not null)
                foreach (var candidate in MatchingTracks(candidates.RootElement, "title", "artist", title, artist, duration))
                    if ((StringField(candidate, "lrc") ?? StringField(candidate, "lyrics")) is { } lrc &&
                        ParseLrc(lrc) is { Count: > 0 } timed)
                        return new(AddEstimatedWordTimings(timed, duration), Source: "LrcAPI");
        }
        if (artist.Length > 0)
        {
            var red = await TrySource(token => SearchLrcRed(track, performer, title, artist, duration, token));
            if (red is { Lines.Count: > 0 })
                return red;
            if (duration is { } length && album.Length > 0)
            {
                var better = await TrySource(token => SearchBetterLyrics(track, performer, album, length, token));
                if (better is { Lines.Count: > 0 })
                    return better;
            }
        }
        if (primary is { Plain.Count: > 0 })
            return primary with { Failed = failed };
        if (artist.Length > 0)
        {
            using var plain = await TrySource(token => JsonAsync(
                $"https://api.lyrics.ovh/v1/{performer}/{track}", token));
            if (plain is not null && StringField(plain.RootElement, "lyrics") is { } text &&
                PlainLines(text) is { Length: > 0 } rows)
                return new([], rows, "lyrics.ovh", Failed: failed);
        }
        return new([], Failed: failed);
    }

    private static async Task<LyricsResult> SearchLrcRed(string track, string performer, string title, string artist,
        TimeSpan? duration, CancellationToken token)
    {
        string query = $"track={track}&artist={performer}";
        if (duration is { } length)
            query += FormattableString.Invariant($"&duration={Math.Round(length.TotalSeconds)}");
        using var result = await JsonAsync("https://lrc.red/api/v1?" + query, token);
        if (result.RootElement.ValueKind != JsonValueKind.Object || !result.RootElement.TryGetProperty("results", out var matches))
            return new([]);
        foreach (var match in MatchingTracks(matches, "track_name", "artist_name", title, artist, duration).Take(3))
        {
            if (!Uri.TryCreate(StringField(match, "lyricsUrl"), UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Host != "lrc.red" || !uri.IsDefaultPort ||
                !uri.AbsolutePath.EndsWith(".ttml", StringComparison.OrdinalIgnoreCase))
                continue;
            string xml = await Http.GetStringAsync(uri, token);
            if (ParseTtml(xml, duration) is { Length: > 0 } lines)
                return new(lines, Source: "lrc.red");
        }
        return new([]);
    }

    private static async Task<LyricsResult> SearchBetterLyrics(string track, string performer, string album,
        TimeSpan duration, CancellationToken token)
    {
        string query = $"s={track}&a={performer}&al={Uri.EscapeDataString(album)}" +
            FormattableString.Invariant($"&d={Math.Round(duration.TotalSeconds)}");
        using var response = await Http.GetAsync("https://api.betterlyrics.org/getLyrics?" + query, token);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            return new([]);
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        bool accepted = result.RootElement.ValueKind == JsonValueKind.Object &&
            (result.RootElement.TryGetProperty("score", out var score)
                ? score.ValueKind == JsonValueKind.Number && score.TryGetDouble(out double confidence) && confidence >= .95
                : response.Headers.TryGetValues("X-Cache-Status", out var cache) && cache.Contains("HIT"));
        return accepted && StringField(result.RootElement, "ttml") is { } xml
            ? new(ParseTtml(xml, duration), Source: "Better Lyrics") : new([]);
    }

    private static SongLine[] ParseTtml(string xml, TimeSpan? duration)
    {
        const int maxLength = 300_000;
        if (xml.Length > maxLength)
            return [];
        try
        {
            using var text = new StringReader(xml);
            using var reader = XmlReader.Create(text, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = maxLength
            });
            var document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            var lines = new List<SongLine>();
            foreach (var paragraph in document.Descendants().Where(node => node.Name.LocalName == "p"))
            {
                if (!TryTtmlTime((string?)paragraph.Attribute("begin"), out var start))
                    continue;
                var words = new List<SongWord>();
                var content = new System.Text.StringBuilder();
                foreach (var node in paragraph.Nodes())
                {
                    if (node is XText literal)
                    {
                        content.Append(literal.Value);
                        if (words.Count > 0)
                            words[^1] = words[^1] with { Text = words[^1].Text + literal.Value };
                    }
                    else if (node is XElement span && span.Name.LocalName == "span" &&
                        !span.Attributes().Any(attribute => attribute.Name.LocalName == "role"))
                    {
                        content.Append(span.Value);
                        if (TryTtmlTime((string?)span.Attribute("begin"), out var wordStart) &&
                            TryTtmlTime((string?)span.Attribute("end"), out var end) && end > wordStart)
                            words.Add(new SongWord(span.Value, wordStart, end));
                    }
                }
                string caption = content.ToString().Trim();
                if (caption.Length == 0)
                    continue;
                if (words.Count > 0)
                {
                    words[0] = words[0] with { Text = words[0].Text.TrimStart() };
                    words[^1] = words[^1] with { Text = words[^1].Text.TrimEnd() };
                }
                lines.Add(new SongLine(start, caption,
                    string.Concat(words.Select(word => word.Text)) == caption ? words : null));
            }
            if (duration is { } length && lines.Any(line => line.Time > length + TimeSpan.FromSeconds(5)))
                return [];
            return AddEstimatedWordTimings(lines, duration);
        }
        catch (XmlException)
        {
            return [];
        }
    }

    private static bool TryTtmlTime(string? value, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrEmpty(value))
            return false;
        if (value.Contains(':') && TimeSpan.TryParse(value.Count(character => character == ':') == 1
                ? "0:" + value : value, CultureInfo.InvariantCulture, out time))
            return true;
        bool milliseconds = value.EndsWith("ms", StringComparison.Ordinal);
        int suffix = milliseconds ? 2 : value.EndsWith('s') ? 1 : 0;
        if (suffix == 0 || !double.TryParse(value[..^suffix], NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out double number) || number < 0 || number > (milliseconds ? 86_400_000 : 86_400))
            return false;
        time = milliseconds ? TimeSpan.FromMilliseconds(number) : TimeSpan.FromSeconds(number);
        return true;
    }

    private static async Task<LyricsResult> SearchLrclib(string encodedTitle, string encodedArtist, string title,
        string artist, TimeSpan? duration, CancellationToken cancellationToken)
    {
        using var result = await JsonAsync("https://lrclib.net/api/search?track_name=" + encodedTitle +
            "&artist_name=" + encodedArtist, cancellationToken);
        var matches = MatchingTracks(result.RootElement, "trackName", "artistName", title, artist, duration);
        SongLine[]? plain = null;
        foreach (var entry in matches)
        {
            if (plain is null && StringField(entry, "plainLyrics") is { } words && PlainLines(words) is { Length: > 0 } rows)
                plain = rows;
            if (HasWordTiming(entry) &&
                entry.TryGetProperty("lyricsfile", out var file) && file.ValueKind == JsonValueKind.String &&
                ParseLyricsFile(file.GetString()!) is { Count: > 0 } exact)
                return new(AddEstimatedWordTimings(exact, duration), Source: "LRCLIB");
            if (StringField(entry, "syncedLyrics") is { } lrc && ParseLrc(lrc) is { Count: > 0 } lines)
                return new(AddEstimatedWordTimings(lines, duration), Source: "LRCLIB");
        }
        return new([], plain, plain is null ? null : "LRCLIB");
    }

    private static string? StringField(JsonElement entry, string property) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static SongLine[] PlainLines(string text) => text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(row => new SongLine(TimeSpan.Zero, row)).ToArray();

    private static List<SongLine> ParseLrc(string lyrics)
    {
        var lines = new List<SongLine>();
        foreach (string row in lyrics.Split('\n'))
        {
            var match = LyricLine().Match(row.Trim());
            if (match.Success && int.TryParse(match.Groups[1].Value, out int minutes) &&
                double.TryParse(match.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds))
                lines.Add(new SongLine(TimeSpan.FromSeconds(minutes * 60d + seconds), match.Groups[3].Value.Trim()));
        }
        return lines.Any(line => line.Text.Length > 0) ? lines : [];
    }

    internal static IReadOnlyList<SongLine> ParseLyricsFile(string yaml)
    {
        if (yaml.Length > 300_000)
            return [];
        try
        {
            var stream = new YamlStream();
            using var reader = new StringReader(yaml);
            stream.Load(reader);
            if (stream.Documents.FirstOrDefault()?.RootNode is not YamlMappingNode root ||
                Field(root, "lines") is not YamlSequenceNode lines)
                return [];

            var result = new List<SongLine>();
            foreach (var item in lines.OfType<YamlMappingNode>())
            {
                if (!TryTime(item, "start_ms", out var start) || Field(item, "text") is not YamlScalarNode text)
                    continue;
                string caption = text.Value?.Trim() ?? "";
                var words = new List<SongWord>();
                if (Field(item, "words") is YamlSequenceNode source)
                {
                    foreach (var word in source.OfType<YamlMappingNode>())
                        if (Field(word, "text") is YamlScalarNode { Value: { Length: > 0 } value } &&
                            TryTime(word, "start_ms", out var wordStart) && TryTime(word, "end_ms", out var end) && end > wordStart)
                            words.Add(new SongWord(value, wordStart, end));
                }
                if (words.Count > 0)
                {
                    words[0] = words[0] with { Text = words[0].Text.TrimStart() };
                    words[^1] = words[^1] with { Text = words[^1].Text.TrimEnd() };
                }
                result.Add(new SongLine(start, caption, words.Count > 0 &&
                    string.Concat(words.Select(word => word.Text)) == caption ? words : null));
            }
            return result;
        }
        catch (YamlException)
        {
            return [];
        }
    }

    private static YamlNode? Field(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var node) ? node : null;

    private static bool TryTime(YamlMappingNode map, string key, out TimeSpan time)
    {
        time = default;
        if (Field(map, key) is not YamlScalarNode scalar ||
            !int.TryParse(scalar.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int milliseconds))
            return false;
        time = TimeSpan.FromMilliseconds(milliseconds);
        return true;
    }

    private static SongLine[] AddEstimatedWordTimings(IEnumerable<SongLine> source, TimeSpan? duration)
    {
        var lines = source.OrderBy(line => line.Time).ToArray();
        for (int index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Words is { Count: > 0 } || line.Text.Length == 0)
                continue;
            var words = LyricWord().Matches(line.Text);
            if (words.Count == 0)
                continue;
            double typicalSeconds = words.Count * .48 + .45;
            var nextLine = index + 1 < lines.Length ? lines[index + 1].Time : duration;
            double seconds = nextLine is { } next && next > line.Time
                ? Math.Min((next - line.Time).TotalSeconds, typicalSeconds) : typicalSeconds;
            double weight = words.Sum(word => Math.Sqrt(word.Value.TrimEnd().Length));
            double offset = 0;
            var estimated = new List<SongWord>(words.Count);
            foreach (Match word in words)
            {
                double length = seconds * Math.Sqrt(word.Value.TrimEnd().Length) / weight;
                estimated.Add(new SongWord(word.Value, line.Time + TimeSpan.FromSeconds(offset),
                    line.Time + TimeSpan.FromSeconds(offset + length)));
                offset += length;
            }
            lines[index] = line with { Words = estimated };
        }
        return lines;
    }

    private static IEnumerable<JsonElement> MatchingTracks(JsonElement response, string titleField, string artistField,
        string title, string artist, TimeSpan? duration)
    {
        if (response.ValueKind != JsonValueKind.Array)
            return [];

        string expectedTitle = NormalizeName(title);
        string expectedArtist = NormalizeArtist(artist);
        double tolerance = duration is { } length ? Math.Max(8, length.TotalSeconds * .05) : 0;
        return response.EnumerateArray()
            .Where(entry => StringField(entry, titleField) is { } candidateTitle &&
                NormalizeName(candidateTitle) == expectedTitle &&
                (expectedArtist.Length == 0 || (StringField(entry, artistField) is { } candidateArtist &&
                    NormalizeArtist(candidateArtist) == expectedArtist)))
            .Select(entry => (Entry: entry, Difference: DurationDifference(entry, duration)))
            .Where(match => (expectedArtist.Length > 0 && double.IsPositiveInfinity(match.Difference)) ||
                (match.Difference <= tolerance && (expectedArtist.Length > 0 || duration is not null)))
            .OrderBy(match => match.Difference)
            .ThenByDescending(match => HasWordTiming(match.Entry))
            .Select(match => match.Entry);
    }

    private static double DurationDifference(JsonElement entry, TimeSpan? duration) =>
        duration is not { } length ? 0 : entry.TryGetProperty("duration", out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double seconds) && seconds > 0
                ? Math.Abs(seconds - length.TotalSeconds) : double.PositiveInfinity;

    private static string NormalizeName(string text) =>
        string.Join(" ", text.Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    private static string NormalizeArtist(string text) =>
        string.Join(";",
            ArtistSeparator().Split(text).Select(NormalizeName).Where(part => part.Length > 0).Order(StringComparer.Ordinal));

    private static bool HasWordTiming(JsonElement entry) =>
        entry.TryGetProperty("hasWordSync", out var flag) && flag.ValueKind == JsonValueKind.True;

    public static async Task<string> WeatherAsync(string city)
    {
        using var places = await JsonAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&language=ru&name=" +
            Uri.EscapeDataString(city));
        if (!places.RootElement.TryGetProperty("results", out var matches) || matches.GetArrayLength() == 0)
            return "Город не найден";
        var place = matches[0];
        double lat = place.GetProperty("latitude").GetDouble();
        double lon = place.GetProperty("longitude").GetDouble();
        using var forecast = await JsonAsync(FormattableString.Invariant(
            $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,apparent_temperature,wind_speed_10m&daily=temperature_2m_max,temperature_2m_min&forecast_days=3&timezone=auto"));
        var current = forecast.RootElement.GetProperty("current");
        var daily = forecast.RootElement.GetProperty("daily");
        var lines = new List<string>
        {
            $"{place.GetProperty("name").GetString()} · {current.GetProperty("temperature_2m").GetDouble():0.#} °C",
            $"Ощущается {current.GetProperty("apparent_temperature").GetDouble():0.#} °C · ветер {current.GetProperty("wind_speed_10m").GetDouble():0.#} км/ч"
        };
        for (int i = 0; i < daily.GetProperty("time").GetArrayLength(); i++)
            lines.Add($"{daily.GetProperty("time")[i].GetString()}    {daily.GetProperty("temperature_2m_min")[i].GetDouble():0.#} / {daily.GetProperty("temperature_2m_max")[i].GetDouble():0.#} °C");
        return string.Join(Environment.NewLine, lines);
    }

    private static async Task<JsonDocument> JsonAsync(string address, CancellationToken cancellationToken = default)
    {
        var json = await Http.GetStringAsync(address, cancellationToken);
        return JsonDocument.Parse(json);
    }

    [GeneratedRegex(@"^\[(\d+):(\d{1,2}(?:\.\d+)?)\](.*)$")]
    private static partial Regex LyricLine();
    [GeneratedRegex(@"\S+\s*")]
    private static partial Regex LyricWord();
    [GeneratedRegex(@"[,;&]|\s+(?:feat\.?|ft\.?)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistSeparator();
}
