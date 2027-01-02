using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public static class IncidentSystem
{
    public static void Update(BattleWorld world)
    {
        // Deterministic spatial weather fronts & diurnal transitions (active even with --no-incidents)
        if (world.Scenario.WeatherFronts.Count > 0)
        {
            for (var i = 0; i < world.Scenario.WeatherFronts.Count; i++)
            {
                var wf = world.Scenario.WeatherFronts[i];
                var active = BattleWorld.TryGetWeatherFrontPos(wf, world.TimeS, out var wfPos);
                if (active && world.ActiveWeatherFrontIds.Add(wf.Id))
                {
                    world.LogEvent("weather_front_enter", null,
                        $"Weather front {wf.Name} ({wf.Weather}, +{wf.SeaStateAdd} SS, r={wf.RadiusM / 1000.0:F0}km) entered theater at ({wfPos.X / 1000.0:F0},{wfPos.Y / 1000.0:F0}) km");
                }
                else if (!active && world.ActiveWeatherFrontIds.Remove(wf.Id))
                {
                    world.LogEvent("weather_front_exit", null,
                        $"Weather front {wf.Name} exited theater");
                }
            }
        }
        if (world.Scenario.DiurnalCycle is { Enabled: true })
        {
            var phase = world.DiurnalPhase();
            if (!string.Equals(phase, world.LastDiurnalPhase, StringComparison.OrdinalIgnoreCase))
            {
                world.LastDiurnalPhase = phase;
                world.LogEvent("diurnal_phase", null,
                    $"Diurnal phase shifted to {phase.ToUpperInvariant()} (local {world.LocalHourOfDay():00.0}h)");
            }
        }
        if (world.Scenario.EnableSatIsr && world.Scenario.SatIsrDegradation is { Enabled: true })
        {
            var status = world.GetSatIsrStatus();
            if (!string.Equals(status, world.LastSatIsrTier, StringComparison.OrdinalIgnoreCase))
            {
                world.LastSatIsrTier = status;
                if (status == "denied")
                {
                    world.LogEvent("sat_offline", null,
                        "Counter-space attrition complete — orbital Sat-ISR DENIED; theater transitioned to Strict Organic FoW!");
                }
                else if (status is "degraded" or "severely_degraded")
                {
                    var h = world.GetSatIsrHealthFraction();
                    var revMin = world.GetEffectiveSatRevisitS(TeamId.TeamA) / 60.0;
                    var swathKm = (world.GetEffectiveSatSwathWidthM() ?? world.Scenario.WidthM) / 1000.0;
                    var pp = world.GetEffectiveSatPassProb() * 100.0;
                    world.LogEvent("sat_degraded", null,
                        $"Sat-ISR status -> {status.ToUpperInvariant()} (health={h * 100.0:F0}%, revisit={revMin:F0}m, swath={swathKm:F0}km, pass_prob={pp:F0}%)");
                }
            }
        }

        var inc = world.Db.Incidents;
        if (!inc.Enabled) return;

        // 1. Atmospheric evaporation ducting (extends sea-skim radar horizon!)
        if (!world.DuctingRolled && world.NextDuctingTriggerS >= 0 && world.TimeS >= world.NextDuctingTriggerS)
        {
            world.DuctingRolled = true;
            world.ActiveDuctingUntilS = world.TimeS + inc.EvaporationDuctDurationS;
            world.RecordIncident("evaporation_duct", null, $"Atmospheric ducting active ({inc.EvaporationDuctHorizonMult:F2}x horizon for {inc.EvaporationDuctDurationS:F0}s)");
        }

        // 2. Passing squall front (raises sea state, degrades IR/EO/Laser)
        if (!world.SquallRolled && world.NextSquallTriggerS >= 0 && world.TimeS >= world.NextSquallTriggerS)
        {
            world.SquallRolled = true;
            world.ActiveSquallUntilS = world.TimeS + inc.SquallDurationS;
            world.RecordIncident("squall_front", null, $"Squall front arrived (+{inc.SquallSeaStateAdd} sea state, reduced IR/laser for {inc.SquallDurationS:F0}s)");
        }

        // 3. Biologics / false sonar contact (spawns a ghost track near an active fleet)
        if (!world.BiologicsRolled && world.NextBiologicsTriggerS >= 0 && world.TimeS >= world.NextBiologicsTriggerS)
        {
            world.BiologicsRolled = true;
            var team = world.Rng.Chance(0.5) ? TeamId.TeamA : TeamId.TeamB;
            var ships = world.Units.Where(u => u.IsOperational && u.Team == team && u.Spec.Domain == Domain.Surface).ToList();
            if (ships.Count > 0)
            {
                var anchor = ships[0].Pos;
                var angle = world.Rng.NextRange(0, 2.0 * System.Math.PI);
                var dist = world.Rng.NextRange(15000.0, 42000.0);
                var pos = anchor + Vec2.FromAngle(angle, dist);
                var fc = new FalseSonarContact
                {
                    SyntheticId = 9000 + world.IncidentCounts.GetValueOrDefault("biologics_false_contact"),
                    Team = team,
                    Pos = pos,
                    ExpiresAtS = world.TimeS + inc.BiologicsDurationS
                };
                world.FalseContacts.Add(fc);
                world.Tracks[(int)team].UnitTracks[fc.SyntheticId] = new TrackEntry
                {
                    TargetUnitId = fc.SyntheticId,
                    Level = TrackLevel.Coarse,
                    EstimatedPos = pos,
                    EstimatedVel = Vec2.Zero,
                    EstimatedZ = -120.0,
                    Domain = Domain.Subsurface,
                    UncertaintyM = 2800.0,
                    LastUpdatedS = world.TimeS,
                    DetectedByUnitId = ships[0].Id
                };
                world.RecordIncident("biologics_false_contact", team, $"False sonar contact near {ships[0].Callsign} ({dist / 1000.0:F1} km)");
            }
        }

        // 4. Temporary satellite/CEC datalink blackout on one side
        if (!world.CecBlackoutRolled && world.NextCecBlackoutTriggerS >= 0 && world.TimeS >= world.NextCecBlackoutTriggerS)
        {
            world.CecBlackoutRolled = true;
            var team = world.Rng.Chance(0.5) ? TeamId.TeamA : TeamId.TeamB;
            if (team == TeamId.TeamA) world.CecBlackoutTeamAUntilS = world.TimeS + inc.CecBlackoutDurationS;
            else world.CecBlackoutTeamBUntilS = world.TimeS + inc.CecBlackoutDurationS;
            world.RecordIncident("cec_blackout", team, $"{team} suffered satellite/CEC datalink disruption ({inc.CecBlackoutDurationS:F0}s)");
        }

        // Refresh active false contacts so they persist for full BiologicsDurationS instead of expiring at TrackTtlS
        foreach (var fc in world.FalseContacts)
        {
            if (world.TimeS < fc.ExpiresAtS
                && world.Tracks[(int)fc.Team].UnitTracks.TryGetValue(fc.SyntheticId, out var tr))
            {
                tr.LastUpdatedS = world.TimeS;
            }
            else if (world.TimeS >= fc.ExpiresAtS)
            {
                world.Tracks[(int)fc.Team].UnitTracks.Remove(fc.SyntheticId);
            }
        }

        // Cleanup expired false contacts
        world.FalseContacts.RemoveAll(f => world.TimeS >= f.ExpiresAtS);

        // 5. Rare random active radar glitch on emitting warships
        var glitchProbTick = inc.RadarGlitchProbPerMin * (world.Dt / 60.0);
        if (glitchProbTick > 0.0)
        {
            foreach (var u in world.Units)
            {
                if (!u.IsOperational || u.Spec.Domain != Domain.Surface || !u.RadarActive) continue;
                if (world.TimeS < u.RadarGlitchUntilS) continue;
                if (world.Rng.Chance(glitchProbTick))
                {
                    u.RadarGlitchUntilS = world.TimeS + inc.RadarGlitchDurationS;
                    u.RadarActive = false;
                    world.RecordIncident("radar_glitch", u.Team, $"{u.Callsign} main radar tripped offline ({inc.RadarGlitchDurationS:F0}s)");
                }
            }
        }
    }
}
