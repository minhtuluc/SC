using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Data;

public sealed class SubsystemsHpSpec
{
    public double Sensors { get; set; } = 100.0;
    public double Weapons { get; set; } = 100.0;
    public double Propulsion { get; set; } = 100.0;
    public double FlightDeck { get; set; } = 50.0;
}

public sealed class LaunchMountSpec
{
    public string MountId { get; set; } = string.Empty;
    public string MountClass { get; set; } = string.Empty;
    public double Cells { get; set; }
    public List<string> AllowedWeaponIds { get; set; } = new();
}

public sealed class DecoysEwSpec
{
    public int ChaffIrAmmo { get; set; }
    public int ActiveRfDecoyAmmo { get; set; }
    public int AcousticDecoyAmmo { get; set; }
    public double EwJamPower { get; set; }
    public double CooldownS { get; set; } = 12.0;
}

public sealed class BatteryAipSpec
{
    public SubmarinePowerType Type { get; set; } = SubmarinePowerType.DieselElectric;
    public double BatteryCapacityKwh { get; set; } = 8000.0;
    public double AipEnduranceS { get; set; }
    public double AipMaxSpeedMps { get; set; } = 3.1;
    public double SnorkelChargeRateKw { get; set; } = 2800.0;
    public double SnorkelThresholdPct { get; set; } = 15.0;
}

public sealed class HangarSpec
{
    public DeckType DeckType { get; set; } = DeckType.Helipad;
    public int MaxDeckSpots { get; set; } = 1;
    public double LaunchIntervalS { get; set; } = 45.0;
    public double RecoveryIntervalS { get; set; } = 60.0;
    public double RearmRefuelTimeS { get; set; } = 300.0;
    public double LaunchPayloadFactor { get; set; } = 1.0;
    public List<string> DefaultEmbarkedIds { get; set; } = new();
}

public sealed class PlatformSpec
{
    public string Id { get; set; } = string.Empty;
    public List<string> Factions { get; set; } = new();
    public Domain Domain { get; set; }
    public List<string> RoleTags { get; set; } = new();
    public double DisplacementTons { get; set; }
    public double DefaultAltitudeM { get; set; } // Surface = 20m (mast), Sub = -150m, Air = cruise alt
    public double MaxSpeedMps { get; set; }
    public double CruiseSpeedMps { get; set; }
    public double TurnRateRadS { get; set; } = 0.04;
    public double EnduranceS { get; set; } = 86400.0;
    public double RcsM2 { get; set; } = 100.0;
    public double IrSignature { get; set; } = 1.0;
    public double AcousticBaseDb { get; set; } = 130.0;
    public double CavitationSpeedKt { get; set; } = 15.0;
    public double TargetStrengthDb { get; set; } = 15.0;
    public double HullHp { get; set; } = 500.0;
    public SubsystemsHpSpec Subsystems { get; set; } = new();
    public double DamageControlRate { get; set; } = 2.0;
    public int CecTier { get; set; } = 2; // 1 = Full CEC, 2 = Fleet Datalink, 3 = Local/Hybrid
    public List<string> SensorIds { get; set; } = new();
    public List<LaunchMountSpec> LaunchMounts { get; set; } = new();
    public DecoysEwSpec DecoysEw { get; set; } = new();
    public BatteryAipSpec? BatteryAipSpec { get; set; }
    public HangarSpec? HangarSpec { get; set; }
    public int SonobuoyCapacity { get; set; }
    public bool CanMinesweep { get; set; }
    public Dictionary<string, Dictionary<string, Dictionary<string, int>>> LoadoutPresets { get; set; } = new();
    public string? Notes { get; set; }

    private int _roleMask = -1;
    private int RoleMask => _roleMask >= 0 ? _roleMask : ComputeRoleMask();

    private int ComputeRoleMask()
    {
        var mask = 0;
        foreach (var tag in RoleTags)
        {
            if (tag.Equals("ddg", StringComparison.OrdinalIgnoreCase) || tag.Equals("iamd", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 0;
            if (tag.Equals("carrier", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 1;
            if (tag.Equals("convoy", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 2;
            if (tag.Equals("frigate", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 3;
            if (tag.Equals("corvette", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 4;
            if (tag.Equals("usv", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 5;
            if (tag.Equals("asw", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 6;
            if (tag.Equals("stealth", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 7;
            if (tag.Equals("heli", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 8;
            if (tag.Equals("carrier_air", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 9;
            if (tag.Equals("aew", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 10;
            if (tag.Equals("ew", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 11;
            if (tag.Equals("fighter", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 12;
            if (tag.Equals("bomber", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 13;
            if (tag.Equals("mpa", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 14;
            if (tag.Equals("isr", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 15;
            if (tag.Equals("sead", StringComparison.OrdinalIgnoreCase)) mask |= 1 << 16;
        }
        _roleMask = mask;
        return mask;
    }

    public bool IsDdgOrIamd => (RoleMask & (1 << 0)) != 0;
    public bool IsCarrier => (RoleMask & (1 << 1)) != 0;
    public bool IsConvoy => (RoleMask & (1 << 2)) != 0;
    public bool IsFrigate => (RoleMask & (1 << 3)) != 0;
    public bool IsCorvette => (RoleMask & (1 << 4)) != 0;
    public bool IsUsv => (RoleMask & (1 << 5)) != 0;
    public bool IsAsw => (RoleMask & (1 << 6)) != 0;
    public bool IsStealth => (RoleMask & (1 << 7)) != 0;
    public bool IsHeli => (RoleMask & (1 << 8)) != 0;
    public bool IsCarrierAir => (RoleMask & (1 << 9)) != 0;
    public bool IsAew => (RoleMask & (1 << 10)) != 0;
    public bool IsEw => (RoleMask & (1 << 11)) != 0;
    public bool IsFighter => (RoleMask & (1 << 12)) != 0;
    public bool IsBomber => (RoleMask & (1 << 13)) != 0;
    public bool IsMpa => (RoleMask & (1 << 14)) != 0;
    public bool IsIsr => (RoleMask & (1 << 15)) != 0;
    public bool IsSead => (RoleMask & (1 << 16)) != 0;
}
