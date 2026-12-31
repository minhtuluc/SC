using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Data;

public sealed class SensorSpec
{
    public string Id { get; set; } = string.Empty;
    public List<string> Factions { get; set; } = new();
    public SensorType Type { get; set; }
    public string Band { get; set; } = "s"; // vhf | uhf | l | s | c | x | dual_sx | ir | acoustic | esm
    public bool IsActive { get; set; }
    public double MaxRangeM { get; set; }
    public double RefRcsM2 { get; set; } = 1.0;
    public double RefTsDb { get; set; } = 10.0;
    public double Sensitivity { get; set; } = 1.0;
    public double ScanRateHz { get; set; } = 0.5;
    public double StealthBonusMult { get; set; } = 1.0;
    public int FireControlChannels { get; set; }
    public TrackLevel MaxTrackLevel { get; set; } = TrackLevel.FireControl;
    public bool IgnoresThermocline { get; set; }
    public double? TowedSpeedCapMps { get; set; }
    public double DeployTimeS { get; set; }
    public double LpiFactor { get; set; } = 1.0;
    public string? Notes { get; set; }

    private int _bandKind = -1;
    private int BandKind => _bandKind >= 0 ? _bandKind : ComputeBandKind();

    private int ComputeBandKind()
    {
        var b = Band.ToLowerInvariant();
        _bandKind = b switch
        {
            "vhf" or "uhf" => 1,
            "l" => 2,
            "x" => 3,
            "s" or "c" => 4,
            _ => 0
        };
        return _bandKind;
    }

    public bool IsVhfOrUhf => BandKind == 1;
    public bool IsLBand => BandKind == 2;
    public bool IsXBand => BandKind == 3;
    public bool IsSOrCBand => BandKind == 4;
}
