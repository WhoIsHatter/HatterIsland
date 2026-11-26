using System.IO;
using System.Net;
using System.Text.Json;
using System.Windows.Threading;

namespace Island;

internal sealed class SettingsSite : IDisposable
{
    private sealed record SettingsUpdate(
        bool? ShowClock, bool? ShowSeconds, bool? ShowMedia, bool? ShowDate, bool? ShowBattery,
        bool? AlwaysOnTop, bool? ShowGrid, bool? SnapToGrid, bool? Animate, int? AnimationSpeed, int? GridSize,
        int? CornerRoundness, int? IslandSize, int? WaveHeight, bool? LightTheme,
        bool? CustomPalette, string? SurfaceColor, string? TextColor, string? AccentColor,
        string? WaveColor, int? IslandOpacity, bool? ShowShadow, bool? ShowWaves, bool? ShowCharacter,
        string[]? HiddenTools, string[]? QuickTools, string[]? ToolOrder, bool? Clock12Hour,
        bool? CharacterBlink, bool? CharacterDance, int? HoverDelay, int? CollapseDelay,
        int? PanelWidth, int? PanelHeight, int? PanelOpacity, int? PanelRadius, int? MenuRadius, string? MenuDensity,
        string? PanelNavigation, string? PanelStart, bool? MenuIcons, bool? PanelAutoClose,
        bool? ShowNotificationBody, int? NotificationSeconds, bool? SuppressWindowsBanners,
        bool? PlayNotificationSound, int? NotificationVolume, bool? ShowTimerRing, bool? PlayTimerSound,
        string? LyricsDisplay, int? LyricsCapsuleLifetime, int? LyricsTimingOffset, bool? LyricsGlass, bool? LyricsNextLine,
        bool? LyricsWordGlow, int? PuppetCapsuleLifetime, int? PuppetFormationSpeed, bool? PuppetBeatPulse,
        string? LyricsScatterPlacement, int? LyricsCursorDistance, bool? OptimizeFullscreen, bool? MinecraftOverlay,
        bool? ShowMusicGlow, bool? MusicGlowBass, int? MusicGlowIntensity,
        bool? ContourBreath, bool? ContourTwoTone, bool? LyricsAfterglow, bool? MusicNightMode,
        bool? ContourSparks, bool? TrackCoverMotion, bool? LyricsBeatEntrance, bool? TrackFinale,
        string? SeasonalStyle, bool? SeasonMusicColors, int? SeasonParticleDensity, int? SeasonParticleSize, int? SeasonParticleSpeed,
        int? SeasonParticleOpacity, bool? SeasonParticleBass, bool? GameLyricsZoneEnabled, int? GameZoneX,
        int? GameZoneY, int? GameZoneWidth, int? GameZoneHeight, Dictionary<string, SeasonProfile?>? SeasonProfiles)
    {
        public IslandSettings Merge(IslandSettings settings) => settings with
        {
            ShowClock = ShowClock ?? settings.ShowClock,
            ShowSeconds = ShowSeconds ?? settings.ShowSeconds,
            ShowMedia = ShowMedia ?? settings.ShowMedia,
            ShowDate = ShowDate ?? settings.ShowDate,
            ShowBattery = ShowBattery ?? settings.ShowBattery,
            AlwaysOnTop = AlwaysOnTop ?? settings.AlwaysOnTop,
            LightTheme = LightTheme ?? settings.LightTheme,
            CustomPalette = CustomPalette ?? settings.CustomPalette,
            SeasonalStyle = SeasonalStyle ?? settings.SeasonalStyle,
            SeasonMusicColors = SeasonMusicColors ?? settings.SeasonMusicColors,
            SeasonParticleDensity = SeasonParticleDensity ?? settings.SeasonParticleDensity,
            SeasonParticleSize = SeasonParticleSize ?? settings.SeasonParticleSize,
            SeasonParticleSpeed = SeasonParticleSpeed ?? settings.SeasonParticleSpeed,
            SeasonParticleOpacity = SeasonParticleOpacity ?? settings.SeasonParticleOpacity,
            SeasonParticleBass = SeasonParticleBass ?? settings.SeasonParticleBass,
            SeasonProfiles = MergeSeasonProfiles(settings.SeasonProfiles),
            GameLyricsZoneEnabled = GameLyricsZoneEnabled ?? settings.GameLyricsZoneEnabled,
            GameZoneX = GameZoneX ?? settings.GameZoneX,
            GameZoneY = GameZoneY ?? settings.GameZoneY,
            GameZoneWidth = GameZoneWidth ?? settings.GameZoneWidth,
            GameZoneHeight = GameZoneHeight ?? settings.GameZoneHeight,
            SurfaceColor = SurfaceColor ?? settings.SurfaceColor,
            TextColor = TextColor ?? settings.TextColor,
            AccentColor = AccentColor ?? settings.AccentColor,
            WaveColor = WaveColor ?? settings.WaveColor,
            IslandOpacity = IslandOpacity ?? settings.IslandOpacity,
            ShowShadow = ShowShadow ?? settings.ShowShadow,
            ShowCharacter = ShowCharacter ?? settings.ShowCharacter,
            ShowGrid = ShowGrid ?? settings.ShowGrid,
            SnapToGrid = SnapToGrid ?? settings.SnapToGrid,
            Animate = Animate ?? settings.Animate,
            ShowWaves = ShowWaves ?? settings.ShowWaves,
            ShowMusicGlow = ShowMusicGlow ?? settings.ShowMusicGlow,
            MusicGlowBass = MusicGlowBass ?? settings.MusicGlowBass,
            MusicGlowIntensity = MusicGlowIntensity ?? settings.MusicGlowIntensity,
            ContourBreath = ContourBreath ?? settings.ContourBreath,
            ContourTwoTone = ContourTwoTone ?? settings.ContourTwoTone,
            LyricsAfterglow = LyricsAfterglow ?? settings.LyricsAfterglow,
            MusicNightMode = MusicNightMode ?? settings.MusicNightMode,
            ContourSparks = ContourSparks ?? settings.ContourSparks,
            TrackCoverMotion = TrackCoverMotion ?? settings.TrackCoverMotion,
            LyricsBeatEntrance = LyricsBeatEntrance ?? settings.LyricsBeatEntrance,
            TrackFinale = TrackFinale ?? settings.TrackFinale,
            WaveHeight = WaveHeight ?? settings.WaveHeight,
            AnimationSpeed = AnimationSpeed ?? settings.AnimationSpeed,
            OptimizeFullscreen = OptimizeFullscreen ?? settings.OptimizeFullscreen,
            MinecraftOverlay = MinecraftOverlay ?? settings.MinecraftOverlay,
            GridSize = GridSize ?? settings.GridSize,
            CornerRoundness = CornerRoundness ?? settings.CornerRoundness,
            IslandSize = IslandSize ?? settings.IslandSize,
            HiddenTools = HiddenTools ?? settings.HiddenTools,
            QuickTools = QuickTools ?? settings.QuickTools,
            ToolOrder = ToolOrder ?? settings.ToolOrder,
            Clock12Hour = Clock12Hour ?? settings.Clock12Hour,
            CharacterBlink = CharacterBlink ?? settings.CharacterBlink,
            CharacterDance = CharacterDance ?? settings.CharacterDance,
            HoverDelay = HoverDelay ?? settings.HoverDelay,
            CollapseDelay = CollapseDelay ?? settings.CollapseDelay,
            PanelWidth = PanelWidth ?? settings.PanelWidth,
            PanelHeight = PanelHeight ?? settings.PanelHeight,
            PanelOpacity = PanelOpacity ?? settings.PanelOpacity,
            PanelRadius = PanelRadius ?? settings.PanelRadius,
            MenuRadius = MenuRadius ?? settings.MenuRadius,
            MenuDensity = MenuDensity ?? settings.MenuDensity,
            PanelNavigation = PanelNavigation ?? settings.PanelNavigation,
            PanelStart = PanelStart ?? settings.PanelStart,
            MenuIcons = MenuIcons ?? settings.MenuIcons,
            PanelAutoClose = PanelAutoClose ?? settings.PanelAutoClose,
            ShowNotificationBody = ShowNotificationBody ?? settings.ShowNotificationBody,
            NotificationSeconds = NotificationSeconds ?? settings.NotificationSeconds,
            SuppressWindowsBanners = SuppressWindowsBanners ?? settings.SuppressWindowsBanners,
            PlayNotificationSound = PlayNotificationSound ?? settings.PlayNotificationSound,
            NotificationVolume = NotificationVolume ?? settings.NotificationVolume,
            ShowTimerRing = ShowTimerRing ?? settings.ShowTimerRing,
            PlayTimerSound = PlayTimerSound ?? settings.PlayTimerSound,
            LyricsDisplay = LyricsDisplay ?? settings.LyricsDisplay,
            LyricsGlass = LyricsGlass ?? settings.LyricsGlass,
            LyricsNextLine = LyricsNextLine ?? settings.LyricsNextLine,
            LyricsWordGlow = LyricsWordGlow ?? settings.LyricsWordGlow,
            LyricsCapsuleLifetime = LyricsCapsuleLifetime ?? settings.LyricsCapsuleLifetime,
            PuppetCapsuleLifetime = PuppetCapsuleLifetime ?? settings.PuppetCapsuleLifetime,
            PuppetFormationSpeed = PuppetFormationSpeed ?? settings.PuppetFormationSpeed,
            PuppetBeatPulse = PuppetBeatPulse ?? settings.PuppetBeatPulse,
            LyricsTimingOffset = LyricsTimingOffset ?? settings.LyricsTimingOffset,
            LyricsScatterPlacement = LyricsScatterPlacement ?? settings.LyricsScatterPlacement,
            LyricsCursorDistance = LyricsCursorDistance ?? settings.LyricsCursorDistance
        };

        private Dictionary<string, SeasonProfile> MergeSeasonProfiles(Dictionary<string, SeasonProfile> current)
        {
            if (SeasonProfiles is null)
                return current;
            var profiles = new Dictionary<string, SeasonProfile>(current);
            foreach (var (style, profile) in SeasonProfiles)
            {
                if (profile is null)
                    profiles.Remove(style);
                else
                    profiles[style] = profile;
            }
            return profiles;
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpListener listener;
    private readonly Dispatcher dispatcher;
    private readonly Func<IslandSettings> read;
    private readonly Func<IslandSettings, IslandSettings> apply;
    private readonly byte[] page;
    public string Address { get; }

    private SettingsSite(HttpListener listener, string address, Dispatcher dispatcher,
        Func<IslandSettings> read, Func<IslandSettings, IslandSettings> apply)
    {
        this.listener = listener;
        this.dispatcher = dispatcher;
        this.read = read;
        this.apply = apply;
        Address = address;
        using var resource = typeof(SettingsSite).Assembly.GetManifestResourceStream("Island.settings.html")!;
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        page = buffer.ToArray();
        _ = Task.Run(ServeAsync);
    }

    public static SettingsSite? Start(Dispatcher dispatcher, Func<IslandSettings> read,
        Func<IslandSettings, IslandSettings> apply)
    {
        for (int port = 47618; port < 47626; port++)
        {
            string address = $"http://localhost:{port}";
            var server = new HttpListener();
            try
            {
                server.Prefixes.Add(address + "/");
                server.Start();
                return new SettingsSite(server, address, dispatcher, read, apply);
            }
            catch (HttpListenerException error)
            {
                server.Close();
                System.Diagnostics.Trace.TraceWarning(error.Message);
            }
        }
        return null;
    }

    private async Task ServeAsync()
    {
        while (listener.IsListening)
        {
            try
            {
                var context = await listener.GetContextAsync();
                _ = RespondAsync(context);
            }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task RespondAsync(HttpListenerContext context)
    {
        using var response = context.Response;
        var request = context.Request;
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Content-Security-Policy"] =
            "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'";
        try
        {
            if (request.RemoteEndPoint is not { Address: var remote } || !IPAddress.IsLoopback(remote) ||
                !string.Equals(request.Url?.Authority, Address["http://".Length..], StringComparison.OrdinalIgnoreCase))
            {
                response.StatusCode = (int)HttpStatusCode.Forbidden;
                return;
            }

            if (request.HttpMethod == "GET" && request.Url?.AbsolutePath == "/")
            {
                response.ContentType = "text/html; charset=utf-8";
                response.ContentLength64 = page.Length;
                await response.OutputStream.WriteAsync(page);
                return;
            }

            if (request.Url?.AbsolutePath != "/api/settings")
            {
                response.StatusCode = (int)HttpStatusCode.NotFound;
                return;
            }

            IslandSettings settings;
            if (request.HttpMethod == "GET")
            {
                settings = await dispatcher.InvokeAsync(read);
            }
            else if (request.HttpMethod == "PUT" && request.Headers["Origin"] == Address &&
                request.Headers["X-Island-Settings"] == "1")
            {
                if (request.ContentLength64 is <= 0 or > 4096 ||
                    request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
                {
                    response.StatusCode = (int)HttpStatusCode.BadRequest;
                    return;
                }
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                var update = await JsonSerializer.DeserializeAsync<SettingsUpdate>(request.InputStream, Json, timeout.Token);
                if (update is null)
                {
                    response.StatusCode = (int)HttpStatusCode.BadRequest;
                    return;
                }
                settings = await dispatcher.InvokeAsync(() => apply(update.Merge(read())));
            }
            else
            {
                response.StatusCode = (int)HttpStatusCode.Forbidden;
                return;
            }

            response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(response.OutputStream, settings, Json);
        }
        catch (JsonException)
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
        }
        catch (Exception error) when (error is IOException or HttpListenerException or OperationCanceledException or ObjectDisposedException)
        {
            System.Diagnostics.Trace.TraceWarning(error.Message);
        }
    }

    public void Dispose() => listener.Close();
}
