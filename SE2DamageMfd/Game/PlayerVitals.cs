using Keen.Game2.Simulation.GameSystems.Antennas;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Stats;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.Weapons;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;

namespace SE2DamageMfd.Game;

internal static partial class Hooks
{
    // Vanilla suit stat IDs. Missing or replaced definitions stay unavailable.
    private static readonly Guid OxygenStat=new("c162f32f-75ab-4d17-8a49-696dc6caf1ff"),
        EnergyStat=new("675206d7-7a7a-445c-946c-e0a74bbcd862"), HydrogenStat=new("fec470a5-43de-4c0d-a712-1bcffd731373"),
        LightStat=new("b4de981d-1ed7-4603-95c8-e76f6281a928");
    private static PlayerVitals? SuitReadings(Entity? character,CubeBlockComponent? seat)
    {
        try
        {
            character??=seat?.Entity.TryGet<SeatComponent>()?.Pilot;
            double? speed=null,gravity=null;
            var data=seat?.Grid.Data??character?.Data;
            if(data is { } context && context.TryGet<RigidBodyData>(out var body))
            {
                double v=new Vector3D(body.LinearVelocity).Length();
                if(double.IsFinite(v)) speed=v;
            }
            if(data is { } point && point.TryGet<GravityEffectData>(out var effect))
            {
                double g=new Vector3D(effect.GravitySum).Length()/9.81;
                if(double.IsFinite(g)) gravity=g;
            }
            string? dampeners=character==null?null:character.Data.Has<RelativeDampeningClientData>() || character.Data.Has<RelativeDampeningData>()
                ? "Relative" : character.Data.Has<DampeningData>() ? "On" : "Off";
            double? health=null,oxygen=null,hydrogen=null,energy=null;
            bool? light=null;
            if(character?.TryGet<CharacterLifeComponent>() is { MaxHealth:>0 } life)
                health=Math.Clamp((double)life.Health/life.MaxHealth,0,1);
            if(character?.TryGet<StatCollectionComponent>() is { } stats)
            {
                foreach (var def in DefinitionManager.Instance.GetDefinitionsOfType<StatDefinition>())
                {
                    if(def.Guid!=OxygenStat && def.Guid!=HydrogenStat && def.Guid!=EnergyStat && def.Guid!=LightStat) continue;
                    if(stats.TryGetStat(def) is not { } reading || !float.IsFinite(reading.Ratio)) continue;
                    var ratio=Math.Clamp(reading.Ratio,0,1);
                    if(def.Guid==OxygenStat) oxygen=ratio;
                    else if(def.Guid==HydrogenStat) hydrogen=ratio;
                    else if(def.Guid==EnergyStat) energy=ratio;
                    else light=ratio>0;
                }
            }
            bool? jetpack=character?.TryGet<CharacterStatusProviderComponent>()?.IsJetpackEnabled;
            var antenna=character?.TryGet<AntennaComponent>();
            double? range=antenna?.Definition.MaxBroadcastRange;
            bool? radio=antenna==null?null:!antenna.Data.Has<DisabledTag>();
            var tools=character?.TryGet<ToolsComponent>();
            string? equipment=null;
            int? ammo=null,capacity=null;
            bool? unlimited=null,reloading=null;
            if(seat==null && tools is { IsEquipInProgress:false,CurrentTool:{ } equipped })
            {
                equipment=tools.CurrentToolItem?.DisplayName.EvaluateText();
                if(equipped.TryGet<ProjectileWeaponBaseComponent>() is { } weapon)
                {
                    equipment=string.IsNullOrWhiteSpace(equipment)?"Weapon":equipment;
                    reloading=weapon.IsReloading;
                    capacity=weapon.LoadedAmmoType?.Capacity;
                    if(weapon.Data.TryGet<ProjectileWeaponBaseComponent.ProjectileWeaponData>(out var current))
                    {
                        unlimited=current.HasUnlimitedAmmo;
                        if(!current.HasUnlimitedAmmo) ammo=Math.Max(0,current.Ammo);
                    }
                }
            }
            return new(health,oxygen,hydrogen,energy,jetpack,light,range,equipment,ammo,capacity,unlimited,reloading,speed,radio,dampeners,gravity);
        }
        catch (Exception) { return null; } // Optional HUD data must never interrupt grid or navigation telemetry.
    }
}
