namespace SeaCombat.SimCore.State;

public enum Domain
{
    Surface,
    Subsurface,
    Air
}

public enum TeamId
{
    TeamA = 0,
    TeamB = 1
}

public enum TrackLevel
{
    Undetected = 0,
    BearingOnly = 1,
    Coarse = 2,
    FireControl = 3
}

public enum WeaponType
{
    Ashm,
    Sam,
    Torpedo,
    Asroc,
    OwaUav,
    Ciws,
    LaserHel,
    Hpm,
    Railgun,
    MainGun,
    Arm,
    Aam,
    LightMissile
}

public enum SeekerType
{
    Arh,
    Sarh,
    Iir,
    Dual,
    Arm,
    PassiveRf,
    Acoustic,
    Supercavitating,
    DatalinkCec,
    Beam,
    Ballistic
}

public enum MidcourseGuidance
{
    Auto,
    InsOnly,
    Datalink,
    SarhIllumination,
    CommandBeam,
    WireGuided
}

public enum SensorType
{
    ActiveRadar,
    PassiveEsm,
    EoIr,
    HullSonar,
    TowedSonar,
    DippingSonar,
    Sonobuoy
}

public enum WeatherType
{
    Clear,
    Overcast,
    Storm
}

public enum SubmarinePowerType
{
    Nuclear,
    DieselElectric,
    Aip,
    LiIon
}

public enum DeckType
{
    None,
    Helipad,
    Stovl,
    Stobar,
    Catobar,
    Emals
}

public enum BattleWinner
{
    None,
    TeamA,
    TeamB,
    Draw
}

public enum AirMissionState
{
    Airborne,
    Rtb,
    Rearming,
    Orphaned
}

public enum TeamPosture
{
    Auto,
    FleetClash,
    ExpeditionaryStrike,
    BastionHold,
    ConvoyEscort,
    RaiderStrike,
    StraitBreakout,
    LittoralAmbush,
    BarrierDefense,
    StealthBreakout
}

public enum TaskGroupRole
{
    Auto,
    CarrierStrike,
    VanguardSag,
    AmphibiousConvoy,
    UnrepLogistics,
    SubBarrier,
    IslandDefense
}
