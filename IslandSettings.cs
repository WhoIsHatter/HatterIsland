using System.IO;
using System.Text.Json;

namespace Island;

internal sealed record SeasonProfile
{
    public string PrimaryColor { get; init; } = "";
    public string SecondaryColor { get; init; } = "";
    public int FillIntensity { get; init; } = 100;
    public bool SeasonMusicColors { get; init; }
    public int SeasonParticleDensity { get; init; } = 7;
    public int SeasonParticleSize { get; init; } = 100;
    public int SeasonParticleSpeed { get; init; } = 100;
    public int SeasonParticleOpacity { get; init; } = 60;
    public bool SeasonParticleBass { get; init; } = true;
    public bool GarlandEnabled { get; init; } = true;
    public int GarlandBrightness { get; init; } = 72;
    public int GarlandSpacing { get; init; } = 18;
    public bool WinterTreeEnabled { get; init; } = true;

    public SeasonProfile Normalize() => this with
    {
        PrimaryColor = IslandSettings.HexColor(PrimaryColor, ""),
        SecondaryColor = IslandSettings.HexColor(SecondaryColor, ""),
        FillIntensity = Math.Clamp(FillIntensity, 0, 200),
        SeasonParticleDensity = Math.Clamp(SeasonParticleDensity, 0, 14),
        SeasonParticleSize = Math.Clamp(SeasonParticleSize, 50, 180),
        SeasonParticleSpeed = Math.Clamp(SeasonParticleSpeed, 35, 220),
        SeasonParticleOpacity = Math.Clamp(SeasonParticleOpacity, 0, 100),
        GarlandBrightness = Math.Clamp(GarlandBrightness, 0, 100),
        GarlandSpacing = Math.Clamp(GarlandSpacing, 10, 36)
    };
}

internal sealed record IslandSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FloatingIsland", "settings.json");

    public bool ShowClock { get; init; } = true;
    public bool ShowSeconds { get; init; }
    public bool Clock12Hour { get; init; }
    public bool ShowMedia { get; init; } = true;
    public string LyricsDisplay { get; init; } = "inline";
    public bool LyricsGlass { get; init; } = true;
    public bool LyricsNextLine { get; init; } = true;
    public bool LyricsWordGlow { get; init; } = true;
    public int LyricsCapsuleLifetime { get; init; } = 2;
    public int PuppetCapsuleLifetime { get; init; } = 2;
    public int PuppetFormationSpeed { get; init; } = 100;
    public bool PuppetBeatPulse { get; init; } = true;
    public string LyricsScatterPlacement { get; init; } = "random";
    public int LyricsCursorDistance { get; init; } = 240;
    public int LyricsTimingOffset { get; init; }
    public bool ShowWindowsNotifications { get; init; }
    public bool ShowNotificationBody { get; init; } = true;
    public bool SuppressWindowsBanners { get; init; } = true;
    public int NotificationSeconds { get; init; } = 6;
    public bool PlayNotificationSound { get; init; } = true;
    public bool PlayTimerSound { get; init; } = true;
    public int NotificationVolume { get; init; } = 45;
    public bool AlwaysOnTop { get; init; } = true;
    public bool LightTheme { get; init; }
    public bool CustomPalette { get; init; }
    public string SeasonalStyle { get; init; } = "none";
    public bool SeasonMusicColors { get; init; }
    public int SeasonParticleDensity { get; init; } = 7;
    public int SeasonParticleSize { get; init; } = 100;
    public int SeasonParticleSpeed { get; init; } = 100;
    public int SeasonParticleOpacity { get; init; } = 60;
    public bool SeasonParticleBass { get; init; } = true;
    public Dictionary<string, SeasonProfile> SeasonProfiles { get; init; } = new();
    public bool GameLyricsZoneEnabled { get; init; }
    public int GameZoneX { get; init; } = 65;
    public int GameZoneY { get; init; } = 58;
    public int GameZoneWidth { get; init; } = 32;
    public int GameZoneHeight { get; init; } = 35;
    public string SurfaceColor { get; init; } = "#101012";
    public string TextColor { get; init; } = "#F4F4F6";
    public string AccentColor { get; init; } = "#C5AEF6";
    public string WaveColor { get; init; } = "#A63F63";
    public int IslandOpacity { get; init; } = 100;
    public bool ShowShadow { get; init; } = true;
    public bool ShowCharacter { get; init; } = true;
    public bool CharacterBlink { get; init; } = true;
    public bool CharacterDance { get; init; } = true;
    public bool ShowTimerRing { get; init; } = true;
    public bool ShowDate { get; init; }
    public bool ShowBattery { get; init; }
    public bool ShowGrid { get; init; } = true;
    public bool SnapToGrid { get; init; } = true;
    public bool Animate { get; init; } = true;
    public bool ShowWaves { get; init; }
    public bool ShowMusicGlow { get; init; } = true;
    public bool MusicGlowBass { get; init; } = true;
    public int MusicGlowIntensity { get; init; } = 55;
    public bool ContourBreath { get; init; } = true;
    public bool ContourTwoTone { get; init; } = true;
    public bool LyricsAfterglow { get; init; } = true;
    public bool MusicNightMode { get; init; }
    public bool ContourSparks { get; init; } = true;
    public bool TrackCoverMotion { get; init; } = true;
    public bool LyricsBeatEntrance { get; init; } = true;
    public bool TrackFinale { get; init; } = true;
    public int WaveHeight { get; init; } = 100;
    public int AnimationSpeed { get; init; } = 100;
    public bool OptimizeFullscreen { get; init; } = true;
    public bool MinecraftOverlay { get; init; }
    public int GridSize { get; init; } = 64;
    public int CornerRoundness { get; init; } = 100;
    public int IslandSize { get; init; } = 100;
    public int HoverDelay { get; init; } = 85;
    public int CollapseDelay { get; init; } = 175;
    public int PanelWidth { get; init; } = 570;
    public int PanelHeight { get; init; } = 430;
    public int PanelOpacity { get; init; } = 100;
    public int PanelRadius { get; init; } = 22;
    public int MenuRadius { get; init; } = 15;
    public string MenuDensity { get; init; } = "comfortable";
    public string PanelNavigation { get; init; } = "sidebar";
    public string PanelStart { get; init; } = "search";
    public bool MenuIcons { get; init; } = true;
    public bool PanelAutoClose { get; init; }
    public string[] HiddenTools { get; init; } = [];
    public string[] QuickTools { get; init; } = ["clipboard", "notes", "timer", "search"];
    internal static readonly string[] ToolIds = ["search", "clipboard", "notes", "timer", "screen", "lyrics", "weather", "system"];
    public string[] ToolOrder { get; init; } = [.. ToolIds];
    internal bool IsToolVisible(string id) => !HiddenTools.Contains(id);
    public ScreenPoint? Position { get; init; }
    public ScreenPoint? AnchorPosition { get; init; }

    public static IslandSettings Load()
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            var settings = document.RootElement.Deserialize<IslandSettings>() ?? new();
            if (!document.RootElement.TryGetProperty(nameof(ShowWaves), out _) &&
                document.RootElement.TryGetProperty("ShowDrips", out var previousEffect) && previousEffect.ValueKind == JsonValueKind.True)
                settings = settings with { ShowWaves = true };
            if (!document.RootElement.TryGetProperty(nameof(WaveHeight), out _) &&
                document.RootElement.TryGetProperty("DripSize", out var previousSize) &&
                previousSize.ValueKind == JsonValueKind.Number && previousSize.TryGetInt32(out int height))
                settings = settings with { WaveHeight = height };
            return settings.Normalize();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public IslandSettings Normalize() => this with
    {
        AnimationSpeed = Math.Clamp(AnimationSpeed, 50, 175),
        GridSize = Math.Clamp(GridSize, 32, 120),
        CornerRoundness = Math.Clamp(CornerRoundness, 0, 100),
        IslandSize = Math.Clamp(IslandSize, 60, 150),
        WaveHeight = Math.Clamp(WaveHeight, 25, 200),
        MusicGlowIntensity = Math.Clamp(MusicGlowIntensity, 0, 100),
        IslandOpacity = Math.Clamp(IslandOpacity, 45, 100),
        HoverDelay = Math.Clamp(HoverDelay, 0, 500),
        NotificationSeconds = Math.Clamp(NotificationSeconds, 3, 12),
        NotificationVolume = Math.Clamp(NotificationVolume, 0, 100),
        LyricsDisplay = LyricsDisplay is "separate" or "scatter" or "puppet" or "off" ? LyricsDisplay : "inline",
        LyricsCapsuleLifetime = Math.Clamp(LyricsCapsuleLifetime, 1, 8),
        PuppetCapsuleLifetime = Math.Clamp(PuppetCapsuleLifetime, 1, 8),
        PuppetFormationSpeed = Math.Clamp(PuppetFormationSpeed, 50, 200),
        LyricsScatterPlacement = LyricsScatterPlacement == "cursor" ? "cursor" : "random",
        LyricsCursorDistance = Math.Clamp(LyricsCursorDistance, 80, 650),
        LyricsTimingOffset = Math.Clamp(LyricsTimingOffset, -1500, 1500),
        CollapseDelay = Math.Clamp(CollapseDelay, 60, 700),
        PanelWidth = Math.Clamp(PanelWidth, 460, 700),
        PanelHeight = Math.Clamp(PanelHeight, 360, 560),
        PanelOpacity = Math.Clamp(PanelOpacity, 65, 100),
        PanelRadius = Math.Clamp(PanelRadius, 0, 32),
        MenuRadius = Math.Clamp(MenuRadius, 0, 28),
        MenuDensity = MenuDensity is "compact" or "spacious" ? MenuDensity : "comfortable",
        PanelNavigation = PanelNavigation == "top" ? "top" : "sidebar",
        PanelStart = ToolIds.Contains(PanelStart) ? PanelStart : "search",
        SeasonalStyle = IsSeason(SeasonalStyle) ? SeasonalStyle : "none",
        SeasonProfiles = (SeasonProfiles ?? []).Where(entry => IsSeason(entry.Key) && entry.Value is not null)
            .ToDictionary(entry => entry.Key, entry => entry.Value.Normalize()),
        SeasonParticleDensity = Math.Clamp(SeasonParticleDensity, 0, 14),
        SeasonParticleSize = Math.Clamp(SeasonParticleSize, 50, 180),
        SeasonParticleSpeed = Math.Clamp(SeasonParticleSpeed, 35, 220),
        SeasonParticleOpacity = Math.Clamp(SeasonParticleOpacity, 0, 100),
        GameZoneX = Math.Clamp(GameZoneX, 0, 100 - Math.Clamp(GameZoneWidth, 18, 100)),
        GameZoneY = Math.Clamp(GameZoneY, 0, 100 - Math.Clamp(GameZoneHeight, 15, 100)),
        GameZoneWidth = Math.Clamp(GameZoneWidth, 18, 100),
        GameZoneHeight = Math.Clamp(GameZoneHeight, 15, 100),
        SurfaceColor = HexColor(SurfaceColor, "#101012"),
        TextColor = HexColor(TextColor, "#F4F4F6"),
        AccentColor = HexColor(AccentColor, "#C5AEF6"),
        WaveColor = HexColor(WaveColor, "#A63F63"),
        HiddenTools = (HiddenTools ?? []).Where(ToolIds.Contains).Distinct().ToArray(),
        QuickTools = (QuickTools ?? []).Where(ToolIds.Contains).Distinct().Take(4).ToArray(),
        ToolOrder = (ToolOrder ?? []).Where(ToolIds.Contains).Concat(ToolIds).Distinct().ToArray()
    };

    private static bool IsSeason(string? style) => style is "summer" or "autumn" or "winter" or "spring";

    internal SeasonProfile ActiveSeasonProfile => SeasonProfiles.GetValueOrDefault(SeasonalStyle) ?? new()
    {
        SeasonMusicColors = SeasonMusicColors,
        SeasonParticleDensity = SeasonParticleDensity,
        SeasonParticleSize = SeasonParticleSize,
        SeasonParticleSpeed = SeasonParticleSpeed,
        SeasonParticleOpacity = SeasonParticleOpacity,
        SeasonParticleBass = SeasonParticleBass
    };

    internal static string HexColor(string? color, string fallback) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit) ? color : fallback;

    public void Save()
    {
        string temporaryPath = SettingsPath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);
        }
    }
}
