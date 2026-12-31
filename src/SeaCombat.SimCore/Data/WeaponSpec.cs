using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Data;

public sealed class WeaponPhaseSpec
{
    public string Name { get; set; } = "cruise";
    public double SpeedMps { get; set; }
    public double AltitudeM { get; set; }
    public double TriggerRangeM { get; set; }
}

public sealed class WeaponSpec
{
    public string Id { get; set; } = string.Empty;
    public List<string> Factions { get; set; } = new();
    public WeaponType Type { get; set; }
    public List<Domain> TargetDomains { get; set; } = new();
    public SeekerType SeekerType { get; set; }
    public bool IsBallistic { get; set; }
    public bool IsHypersonic { get; set; }
    public double MinRangeM { get; set; }
    public double MaxRangeM { get; set; }
    public double? AgileEnvelopeRangeM { get; set; }
    public double MinAltitudeM { get; set; } = -500;
    public double MaxAltitudeM { get; set; } = 25000;
    public double ReactionDelayS { get; set; } = 3.0;
    public double LaunchCadenceS { get; set; } = 2.0;
    public double MaxFlightTimeS { get; set; } = 1200.0;
    public double VlsSize { get; set; } = 1.0;
    public string MountClass { get; set; } = string.Empty;
    public double RcsM2 { get; set; } = 0.05;
    public double IrSignature { get; set; } = 1.0;
    public double WarheadKg { get; set; }
    public double ImpactMassKg { get; set; }
    public string WarheadType { get; set; } = "topside"; // topside | light_torp | heavy_torp | mine | kinetic
    public double BasePk { get; set; } = 0.75;
    public int EvasionRating { get; set; }
    public bool CanInterceptBallistic { get; set; }
    public bool CanInterceptHypersonic { get; set; }
    public bool SeaSkimCapable { get; set; } = true;
    public double AmmoCost { get; set; } = 10.0;
    public double DwellTimeS { get; set; }
    public double DwellRefRangeM { get; set; } = 3000.0;
    public double BurstPk { get; set; }
    public double BurstIntervalS { get; set; } = 2.0;
    public double DatalinkJamResistance { get; set; } = 0.90;
    public MidcourseGuidance MidcourseGuidance { get; set; } = MidcourseGuidance.Auto;
    public bool HomeOnJamCapable { get; set; }
    public bool HasPassiveEsmCueing { get; set; }
    public bool HasMmwTerminalBackup { get; set; }
    public double EccmResistance { get; set; } = 0.50;
    public string? PayloadWeaponId { get; set; }
    public double PayloadReleaseRangeM { get; set; } = 2500.0;

    // Physics, reliability & terminal trajectory realism
    public double Reliability { get; set; } = 0.95;
    public double PkUncertainty { get; set; } = 0.07;
    public double MaxGLoad { get; set; } = 15.0;
    public double BoostTimeS { get; set; } = 10.0;
    public double DragCoeff { get; set; } = 0.0;
    public string TerminalManeuver { get; set; } = "none"; // none | sea_skim_weave | popup_dive | high_g_jink | ballistic_dive
    public bool PlasmaAttenuation { get; set; }

    public List<WeaponPhaseSpec> Phases { get; set; } = new();
    public string? Notes { get; set; }

    public double CruiseSpeedMps => Phases.Count > 0 ? Phases[0].SpeedMps : 300.0;
    public double AverageSpeedMps
    {
        get
        {
            if (Phases.Count == 0) return 300.0;
            if (Phases.Count == 1) return Phases[0].SpeedMps;
            return Phases.Average(p => p.SpeedMps);
        }
    }
    public double MaxPhaseSpeedMps => Phases.Count > 0 ? Phases.Max(p => p.SpeedMps) : 300.0;
    public bool IsEnergyWeapon => Type is WeaponType.LaserHel or WeaponType.Hpm;
    public bool IsPointDefense => Type is WeaponType.Ciws or WeaponType.LaserHel or WeaponType.Hpm or WeaponType.Railgun;
    public bool IsSubsurfaceWeapon => Type == WeaponType.Torpedo;

    public MidcourseGuidance EffectiveMidcourseGuidance()
    {
        if (MidcourseGuidance != MidcourseGuidance.Auto)
            return MidcourseGuidance;
        if (IsSubsurfaceWeapon && MaxRangeM >= 25000.0)
            return MidcourseGuidance.WireGuided;
        if (SeekerType == SeekerType.Sarh)
            return MidcourseGuidance.SarhIllumination;
        if (SeekerType == SeekerType.Beam)
            return MidcourseGuidance.CommandBeam;
        if (SeekerType == SeekerType.DatalinkCec || IsHypersonic || IsBallistic || (Type == WeaponType.Aam && MaxRangeM >= 80000.0))
            return MidcourseGuidance.Datalink;
        return MidcourseGuidance.InsOnly;
    }
}
