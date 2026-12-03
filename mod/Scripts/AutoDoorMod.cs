using System.Collections.Generic;
using ECS.Components.Interaction;
using PugMod;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using Object = UnityEngine.Object;

// Auto Doors & Gates 1.3 - works with Core Keeper 1.3.1.
//
// How it works: doors and gates are opened/closed by the server (host), which replicates the
// new variation to every client (the same thing the vanilla "use door" interaction does).
// This has to run on the server: since 1.3.1 the client reverts any local change to
// ObjectDataCD on entities that have ChangeVariationTriggerCD (doors/gates) back to the server
// snapshot (RevertMispredictedStaticGhostsSystem), and prediction switching is owned by the
// game (ControlPredictionSwitchingSystem).
//
// This file intentionally uses plain EntityQuery/EntityManager code (no Entities.ForEach or
// SystemAPI), so it does not depend on Unity source-generated files and needs no rebuild in
// the Unity SDK when the game updates.

public class AutoDoorMod : IMod
{
    public const string MOD_NAME = "AutoDoors";
    public const string MOD_VERSION = "1.3";

    private World _registeredWorld;

    public void EarlyInit()
    {
        Debug.Log($"[{MOD_NAME}] Loading v{MOD_VERSION}");
        API.Server.OnWorldCreated += RegisterServerSystem;
        API.Server.OnWorldDestroyed += ForgetServerWorld;
    }

    public void Init()
    {
        AutoDoorConfig.Reload();
        Debug.Log($"[{MOD_NAME}] Loaded v{MOD_VERSION} (trigger distance squared = {AutoDoorConfig.TriggerDistanceSq})");
        // In case the mod is (re)loaded while a server world already exists.
        RegisterServerSystem();
    }

    public void Shutdown()
    {
        API.Server.OnWorldCreated -= RegisterServerSystem;
        API.Server.OnWorldDestroyed -= ForgetServerWorld;
        _registeredWorld = null;
    }

    // Runs for dedicated servers and for the local server used by single-player / hosting.
    private void RegisterServerSystem()
    {
        World world;
        try
        {
            world = API.Server.World;
        }
        catch (System.Exception)
        {
            return; // ECS manager not ready yet; OnWorldCreated will call us again.
        }
        if (world == null || !world.IsCreated || world == _registeredWorld)
        {
            return;
        }
        if (world.GetExistingSystemManaged<AutoDoorServerSystem>() == null)
        {
            AutoDoorServerSystem system = world.GetOrCreateSystemManaged<AutoDoorServerSystem>();
            API.Server.AddMainThreadSystem(system);
        }
        _registeredWorld = world;
        Debug.Log($"[{MOD_NAME}] Auto doors active on the server world.");
    }

    private void ForgetServerWorld()
    {
        _registeredWorld = null;
    }

    public void ModObjectLoaded(Object obj)
    {
    }

    public void Update()
    {
    }
}

public static class AutoDoorConfig
{
    private const string Section = "cfg";
    private const string DistanceKey = "dist";
    private const float DefaultDistanceSq = 0.95f;

    private static IConfigEntry<float> _distanceEntry;

    // Squared distance between player and door/gate center that opens it (same meaning and
    // same file as before: <game config>/mods/AutoDoors/cfg-dist.json, field "value").
    public static float TriggerDistanceSq { get; private set; } = DefaultDistanceSq;

    public static void Reload()
    {
        try
        {
            if (_distanceEntry == null)
            {
                _distanceEntry = API.Config.Register(AutoDoorMod.MOD_NAME, Section,
                    "Squared distance (in tiles) between a player and a door/gate that opens it. 0.95 = about one tile.",
                    DistanceKey, DefaultDistanceSq);
            }
            float value = _distanceEntry.Value;
            TriggerDistanceSq = value > 0f ? value : DefaultDistanceSq;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[{AutoDoorMod.MOD_NAME}] Could not read config, using default {DefaultDistanceSq}: {e.Message}");
            TriggerDistanceSq = DefaultDistanceSq;
        }
    }
}

// Created explicitly in the server world by AutoDoorMod (see RegisterServerSystem).
[DisableAutoCreation]
[WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
public class AutoDoorServerSystem : SystemBase
{
    private const double ConfigRefreshInterval = 5.0;

    private EntityQuery _doorQuery;
    private EntityQuery _playerQuery;

    // Doors/gates this mod is currently holding open; they get closed when nobody is near.
    private readonly HashSet<Entity> _heldOpen = new HashSet<Entity>();
    private readonly HashSet<Entity> _seen = new HashSet<Entity>();
    private readonly List<Entity> _stale = new List<Entity>();
    private readonly List<float3> _playerPositions = new List<float3>();
    private double _nextConfigRefresh;

    protected override void OnCreate()
    {
        base.OnCreate();

        _doorQuery = GetEntityQuery(new EntityQueryDesc
        {
            Any = new[]
            {
                ComponentType.ReadOnly<DoorCD>(),
                ComponentType.ReadOnly<GateCD>(),
            },
            All = new[]
            {
                // Only things the player can open/close by hand (vanilla toggle marker).
                ComponentType.ReadOnly<ChangeVariationTriggerCD>(),
                ComponentType.ReadWrite<ObjectDataCD>(),
                ComponentType.ReadOnly<LocalTransform>(),
            },
            None = new[]
            {
                ComponentType.ReadOnly<ActivatedByElectricityStateCD>(),        // electrical doors/gates
                ComponentType.ReadOnly<ChangeVariationWhenContainingObjectCD>(), // key / locked doors
                ComponentType.ReadOnly<BlockInteractionCD>(),
                ComponentType.ReadOnly<EntityDestroyedCD>(),
            },
        });

        _playerQuery = GetEntityQuery(new EntityQueryDesc
        {
            All = new[]
            {
                ComponentType.ReadOnly<PlayerGhost>(),
                ComponentType.ReadOnly<LocalTransform>(),
            },
            None = new[]
            {
                ComponentType.ReadOnly<EntityDestroyedCD>(),
            },
        });

        RequireForUpdate(_doorQuery);
    }

    protected override void OnUpdate()
    {
        double now = World.Time.ElapsedTime;
        if (now >= _nextConfigRefresh)
        {
            _nextConfigRefresh = now + ConfigRefreshInterval;
            AutoDoorConfig.Reload();
        }
        float triggerDistanceSq = AutoDoorConfig.TriggerDistanceSq;

        _playerPositions.Clear();
        using (NativeArray<Entity> players = _playerQuery.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity player in players)
            {
                if (EntityManager.HasComponent<HealthCD>(player) && EntityManager.GetComponentData<HealthCD>(player).health <= 0)
                {
                    continue;
                }
                _playerPositions.Add(EntityManager.GetComponentData<LocalTransform>(player).Position);
            }
        }

        _seen.Clear();
        using (NativeArray<Entity> doors = _doorQuery.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity door in doors)
            {
                ObjectDataCD objectData = EntityManager.GetComponentData<ObjectDataCD>(door);
                int variation = objectData.variation;
                if (!IsSupportedVariation(variation))
                {
                    continue;
                }
                _seen.Add(door);

                float3 doorPosition = EntityManager.GetComponentData<LocalTransform>(door).Position;
                bool playerNearby = false;
                foreach (float3 playerPosition in _playerPositions)
                {
                    if (math.distancesq(doorPosition, playerPosition) <= triggerDistanceSq)
                    {
                        playerNearby = true;
                        break;
                    }
                }

                if (playerNearby)
                {
                    if (!IsOpen(variation))
                    {
                        objectData.variation = variation + 1; // 0 -> 1, 2 -> 3
                        EntityManager.SetComponentData(door, objectData);
                    }
                    _heldOpen.Add(door);
                }
                else if (_heldOpen.Remove(door) && IsOpen(variation))
                {
                    objectData.variation = variation - 1; // 1 -> 0, 3 -> 2
                    EntityManager.SetComponentData(door, objectData);
                }
            }
        }

        // Forget doors that were unloaded or destroyed.
        if (_heldOpen.Count > 0)
        {
            _stale.Clear();
            foreach (Entity door in _heldOpen)
            {
                if (!_seen.Contains(door))
                {
                    _stale.Add(door);
                }
            }
            foreach (Entity door in _stale)
            {
                _heldOpen.Remove(door);
            }
        }
    }

    protected override void OnDestroy()
    {
        _heldOpen.Clear();
        base.OnDestroy();
    }

    // Doors and gates use 0/1 (horizontal closed/open) and 2/3 (vertical closed/open).
    private static bool IsSupportedVariation(int variation) => variation >= 0 && variation <= 3;

    private static bool IsOpen(int variation) => (variation & 1) != 0;
}
