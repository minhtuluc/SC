using System.Text.Json.Serialization;

namespace SeaCombat.SimCore.Data;

public sealed class DoctrineSpec
{
    public string Faction { get; set; } = string.Empty;
    public double EmconAggressiveness { get; set; } = 0.5;
    public int SalvoSizeTarget { get; set; } = 6;
    public double UseShootShootLookBelowS { get; set; } = 40.0;
    public double RiskTolerance { get; set; } = 0.6;
    public double SwarmPriority { get; set; } = 0.5;
    public double AswCaution { get; set; } = 0.5;
    public double AmmoConservationRatio { get; set; } = 0.2;
    public double SatRevisitS { get; set; } = 240.0;
    public string SatMode { get; set; } = "sar_eo";
}

public sealed class UnitSpawnSpec
{
    public string Callsign { get; set; } = string.Empty;
    public string PlatformId { get; set; } = string.Empty;
    public string Loadout { get; set; } = "balanced";
    [JsonPropertyName("offset_x_m")]
    public double OffsetXM { get; set; }
    [JsonPropertyName("offset_y_m")]
    public double OffsetYM { get; set; }
    [JsonPropertyName("initial_z_m")]
    public double? InitialZM { get; set; }
}

public sealed class TeamSpawnSpec
{
    public string Name { get; set; } = string.Empty;
    public string Faction { get; set; } = string.Empty;
    [JsonPropertyName("anchor_x_m")]
    public double AnchorXM { get; set; }
    [JsonPropertyName("anchor_y_m")]
    public double AnchorYM { get; set; }
    public double HeadingDeg { get; set; }
    public List<UnitSpawnSpec> Units { get; set; } = new();
}

public sealed class ObjectiveZoneSpec
{
    public double X { get; set; }
    public double Y { get; set; }
    public double RadiusM { get; set; } = 25000.0;
    public double PointsPerS { get; set; } = 0.5;
}

public sealed class ScenarioSpec
{
    public string Id { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string MapBand { get; set; } = "regional_sea";
    public double WidthM { get; set; } = 450000.0;
    public double HeightM { get; set; } = 280000.0;
    public double WaterDepthM { get; set; } = 400.0;
    public double ThermoclineDepthM { get; set; } = -100.0;
    public double AmbientNoiseDb { get; set; } = 68.0;
    public int SeaState { get; set; } = 3;
    public string Weather { get; set; } = "clear"; // clear | overcast | storm
    public double MaxMatchDurationS { get; set; } = 5400.0;
    public ObjectiveZoneSpec? ObjectiveZone { get; set; }
    public TeamSpawnSpec TeamA { get; set; } = new();
    public TeamSpawnSpec TeamB { get; set; } = new();
}
