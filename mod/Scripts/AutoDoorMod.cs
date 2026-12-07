using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ECS.Components.Interaction;
using PugMod;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEngine;
using DoorKeeperOptions;
using Object = UnityEngine.Object;

// Door Keeper 1.5 (formerly Auto Doors & Gates) - works with Core Keeper 1.3.1.
// Hands-free doors and fence gates: they open as you walk up and close behind you.
//
// How it works: doors and gates are opened/closed by the server (host), which replicates the
// new variation to every client (the same thing the vanilla "use door" interaction does).
// This has to run on the server: since 1.3.1 the client reverts any local change to
// ObjectDataCD on entities that have ChangeVariationTriggerCD (doors/gates) back to the server
// snapshot (RevertMispredictedStaticGhostsSystem), and prediction switching is owned by the
// game (ControlPredictionSwitchingSystem).
//
// Network latency: a remote player only sees the door open after a round trip to the server.
// If the door opens too late, that player's client predicts a collision with the still-closed
// door, then gets corrected by the server (rubber-banding, extra re-simulation). Two things
// avoid that:
// - Server: the door opens ahead of the player. The trigger uses the player's current position
//   and the path it is about to walk (from its recent speed), and the door only closes once
//   every player is clearly further away (hysteresis, so it never flickers open/closed).
// - Client (players who also have the mod): doors around the local player are marked as
//   recently used, the same marker the game sets when you click a door. The game then keeps
//   those doors predicted, so the client applies the server's open/close as soon as it
//   arrives instead of after the usual interpolation delay. Door state stays server-owned.
//
// Manual use always wins: if a player opens or closes a door by hand, the mod leaves that door
// alone until everyone has walked away from it.
//
// Doors the mod is holding open are remembered per world (in the mod's config folder). If the
// game is closed while a player stands in a doorway, that door is closed again the next time
// the world is loaded, instead of staying open forever.
//
// This file intentionally uses plain EntityQuery/EntityManager code (no Entities.ForEach or
// SystemAPI), so it does not depend on Unity source-generated files and needs no rebuild in
// the Unity SDK when the game updates.

public class AutoDoorMod : IMod
{
    // Also the config folder name: <game config>/mods/DoorKeeper/.
    public const string MOD_NAME = "DoorKeeper";
    public const string MOD_VERSION = "1.6";

    private World _registeredWorld;
    private World _registeredClientWorld;

    public void EarlyInit()
    {
        Debug.Log($"[{MOD_NAME}] Loading v{MOD_VERSION}");
        API.Server.OnWorldCreated += RegisterServerSystem;
        API.Server.OnWorldDestroyed += ForgetServerWorld;
        API.Client.OnWorldCreated += RegisterClientSystem;
        API.Client.OnWorldDestroyed += ForgetClientWorld;
    }

    public void Init()
    {
        AutoDoorConfig.Reload();
        Debug.Log($"[{MOD_NAME}] Loaded v{MOD_VERSION} ({AutoDoorConfig.Describe()})");
        // Options > Interface > Door Keeper. Doors are opened by the host: its settings are the ones used.
        ModOptionsMenu.Register("Door Keeper", "Door Keeper", new[]
        {
            ModMenuOption.Toggle("Doors", "Portas", () => AutoDoorConfig.Doors, AutoDoorConfig.SetDoors),
            ModMenuOption.Toggle("Fence gates", "Porteiras", () => AutoDoorConfig.Gates, AutoDoorConfig.SetGates),
            ModMenuOption.Toggle("Only when walking in", "Só ao andar até a porta",
                () => AutoDoorConfig.OnlyWhenWalking, AutoDoorConfig.SetOnlyWhenWalking),
            ModMenuOption.Choice("Open distance", "Distância para abrir",
                new[] { 1f, 1.5f, 2f, 2.5f, 3f, 4f, 5f }, "{0} tiles", "{0} blocos",
                () => AutoDoorConfig.OpenDistance, AutoDoorConfig.SetOpenDistance),
            ModMenuOption.Choice("Close delay", "Tempo para fechar",
                new[] { 0f, 0.25f, 0.5f, 1f, 2f, 3f }, "{0} s", "{0} s",
                () => AutoDoorConfig.CloseDelay, AutoDoorConfig.SetCloseDelay),
        });
        // In case the mod is (re)loaded while the worlds already exist.
        RegisterServerSystem();
        RegisterClientSystem();
    }

    public void Shutdown()
    {
        API.Server.OnWorldCreated -= RegisterServerSystem;
        API.Server.OnWorldDestroyed -= ForgetServerWorld;
        API.Client.OnWorldCreated -= RegisterClientSystem;
        API.Client.OnWorldDestroyed -= ForgetClientWorld;
        _registeredWorld = null;
        _registeredClientWorld = null;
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
        Debug.Log($"[{MOD_NAME}] Hands-free doors active on the server world.");
    }

    private void ForgetServerWorld()
    {
        _registeredWorld = null;
    }

    // Runs in the client world of every player that has the mod (host included).
    private void RegisterClientSystem()
    {
        World world;
        try
        {
            world = API.Client.World;
        }
        catch (System.Exception)
        {
            return; // ECS manager not ready yet; OnWorldCreated will call us again.
        }
        if (world == null || !world.IsCreated || world == _registeredClientWorld)
        {
            return;
        }
        if (world.GetExistingSystemManaged<AutoDoorClientSystem>() == null)
        {
            AutoDoorClientSystem system = world.GetOrCreateSystemManaged<AutoDoorClientSystem>();
            API.Client.AddMainThreadSystem(system);
        }
        _registeredClientWorld = world;
        Debug.Log($"[{MOD_NAME}] Fast door sync active on the client world.");
    }

    private void ForgetClientWorld()
    {
        _registeredClientWorld = null;
    }

    public void ModObjectLoaded(Object obj)
    {
    }

    public void Update()
    {
        ModOptionsMenu.Update();
    }
}

// One file per setting: <game config>/mods/DoorKeeper/cfg-<setting>.json; edit its "value".
// The files are re-read every few seconds, so changes apply without restarting the game.
// A missing or invalid setting falls back to its default.
// (One file per setting because the game's config API serializes "value" with JsonUtility, which
// cannot write or read a mod-defined class there: 1.4 kept everything in cfg-settings.json and
// every edit to it was silently ignored.)
public class AutoDoorSettings
{
    // Distance in tiles between a player and a door/gate center that opens it.
    public float openDistance = 1.5f;
    // Seconds a door waits, once everyone has left, before it closes.
    public float closeDelay = 0.25f;
    // Whether doors and fence gates open automatically.
    public bool doors = true;
    public bool gates = true;
    // When true, a door only opens for players walking into it, not for players standing next to it.
    public bool onlyWhenWalking = false;
}

public static class AutoDoorConfig
{
    private const string Section = "cfg";
    private const float DefaultOpenDistance = 1.5f;
    private const float DefaultCloseDelay = 0.25f;

    private static IConfigEntry<float> _openDistanceEntry;
    private static IConfigEntry<float> _closeDelayEntry;
    private static IConfigEntry<bool> _doorsEntry;
    private static IConfigEntry<bool> _gatesEntry;
    private static IConfigEntry<bool> _onlyWhenWalkingEntry;

    public static float OpenDistance { get; private set; } = DefaultOpenDistance;
    public static float CloseDelay { get; private set; } = DefaultCloseDelay;
    public static bool Doors { get; private set; } = true;
    public static bool Gates { get; private set; } = true;
    public static bool OnlyWhenWalking { get; private set; }

    public static void Reload()
    {
        AutoDoorSettings d = new AutoDoorSettings();
        AutoDoorSettings settings = new AutoDoorSettings
        {
            openDistance = Read(ref _openDistanceEntry, "openDistance", d.openDistance,
                "Tiles between a player and a door that open it (default 1.5, 0.5 to 10)."),
            closeDelay = Read(ref _closeDelayEntry, "closeDelay", d.closeDelay,
                "Seconds a door waits, once everyone has left, before it closes (default 0.25)."),
            doors = Read(ref _doorsEntry, "doors", d.doors, "Open doors automatically (default true)."),
            gates = Read(ref _gatesEntry, "gates", d.gates, "Open fence gates automatically (default true)."),
            onlyWhenWalking = Read(ref _onlyWhenWalkingEntry, "onlyWhenWalking", d.onlyWhenWalking,
                "Only open for players walking into the door, not standing next to it (default false)."),
        };
        Apply(settings);
    }

    private static T Read<T>(ref IConfigEntry<T> entry, string key, T defaultValue, string description)
    {
        try
        {
            if (entry == null)
            {
                entry = API.Config.Register(AutoDoorMod.MOD_NAME, Section, description, key, defaultValue);
            }
            return entry.Value;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[{AutoDoorMod.MOD_NAME}] Could not read cfg-{key}.json, using the default: {e.Message}");
            return defaultValue;
        }
    }

    private static void Apply(AutoDoorSettings settings)
    {
        OpenDistance = settings.openDistance > 0f && !float.IsNaN(settings.openDistance)
            ? math.clamp(settings.openDistance, 0.5f, 10f)
            : DefaultOpenDistance;
        CloseDelay = settings.closeDelay >= 0f && !float.IsNaN(settings.closeDelay)
            ? math.min(settings.closeDelay, 30f)
            : DefaultCloseDelay;
        Doors = settings.doors;
        Gates = settings.gates;
        OnlyWhenWalking = settings.onlyWhenWalking;
    }

    // Used by the in-game menu: write the setting's file, then apply it right away.
    public static void SetOpenDistance(float value) => Write(_openDistanceEntry, value);
    public static void SetCloseDelay(float value) => Write(_closeDelayEntry, value);
    public static void SetDoors(bool value) => Write(_doorsEntry, value);
    public static void SetGates(bool value) => Write(_gatesEntry, value);
    public static void SetOnlyWhenWalking(bool value) => Write(_onlyWhenWalkingEntry, value);

    private static void Write<T>(IConfigEntry<T> entry, T value)
    {
        if (entry == null)
        {
            return;
        }
        entry.Value = value;
        Reload();
    }

    public static string Describe()
    {
        return string.Format(CultureInfo.InvariantCulture,
            "openDistance={0} closeDelay={1} doors={2} gates={3} onlyWhenWalking={4}",
            OpenDistance, CloseDelay, Doors, Gates, OnlyWhenWalking);
    }
}

// Created explicitly in the server world by AutoDoorMod (see RegisterServerSystem).
[DisableAutoCreation]
[WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
public class AutoDoorServerSystem : SystemBase
{
    private const double ConfigRefreshInterval = 5.0;
    // Doors are checked 20 times a second, not every frame.
    private const double ScanInterval = 0.05;

    // Player speed is measured over this interval (robust to frames without a server tick).
    private const double VelocitySampleInterval = 0.1;
    // How far ahead (in seconds) to look along the player's movement. Covers typical
    // round-trip time plus the client's interpolation delay.
    private const float LookAheadSeconds = 0.5f;
    private const float MaxLookAheadDistance = 4f;
    // Below this look-ahead length (tiles) the player counts as standing still.
    private const float MinWalkingLookAhead = 0.2f;
    // A door on the player's path opens if it is this close to the path line, in tiles.
    // Narrow on purpose, so walking past a row of doors does not open all of them.
    private const float PathRadius = 0.75f;
    // Ignore jumps faster than this (teleports, respawn) when measuring speed, in tiles/s.
    private const float MaxPlausibleSpeed = 30f;

    // An open door stays open while a player is within open distance + this margin (hysteresis).
    // Gates use a small margin so they close right behind you (animals escape less).
    private const float DoorCloseMargin = 1.0f;
    private const float GateCloseMargin = 0.25f;

    // Doors are indexed in a grid of this cell size (tiles); only cells near players are checked.
    private const float CellSize = 8f;

    // Held-open doors are written to the per-world config at most this often.
    private const double PersistInterval = 1.0;
    private const string WorldsSection = "worlds";

    private struct PlayerTrack
    {
        public float2 SamplePosition;
        public double SampleTime;
        public float2 Velocity;
    }

    private struct PlayerState
    {
        public float2 Position;
        public float2 LookAheadPosition;
        public bool Walking;
    }

    private struct DoorEntry
    {
        public Entity Entity;
        public float2 Position;
        public bool IsGate;
    }

    private struct DoorTrack
    {
        // Variation and update count the last time we saw (or wrote) the door.
        public int Variation;
        public int UpdateCount;
        // True while the mod controls the door; false after a manual change (hands off).
        public bool Owned;
        // Time to close the door at, or -1 while someone is near.
        public double CloseAt;
        public float2 Position;
        public bool IsGate;
    }

    private EntityQuery _doorQuery;
    private EntityQuery _playerQuery;
    private EntityQuery _serverGuidQuery;

    // Door index: rebuilt only when doors/gates are placed, removed, or streamed in/out.
    private readonly Dictionary<long, List<DoorEntry>> _cells = new Dictionary<long, List<DoorEntry>>();
    private readonly Dictionary<int2, DoorEntry> _doorsByTile = new Dictionary<int2, DoorEntry>();
    private int _doorOrderVersion = -1;
    private int _gateOrderVersion = -1;

    private readonly Dictionary<Entity, DoorTrack> _tracks = new Dictionary<Entity, DoorTrack>();
    private readonly HashSet<Entity> _seen = new HashSet<Entity>();
    private readonly List<Entity> _stale = new List<Entity>();
    private readonly Dictionary<Entity, PlayerTrack> _playerTracks = new Dictionary<Entity, PlayerTrack>();
    private readonly HashSet<Entity> _seenPlayers = new HashSet<Entity>();
    private readonly List<PlayerState> _players = new List<PlayerState>();

    // Per-world memory of doors held open (see header comment).
    private IConfigEntry<string> _worldEntry;
    private bool _worldEntryResolved;
    private readonly HashSet<int2> _pendingRestore = new HashSet<int2>();
    private bool _persistDirty;
    private double _nextPersist;
    private string _lastPersisted;

    private double _nextConfigRefresh;
    private double _nextScan;
    private bool _failed;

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

        _serverGuidQuery = GetEntityQuery(ComponentType.ReadOnly<ServerGuidCD>());

        RequireForUpdate(_doorQuery);
    }

    protected override void OnUpdate()
    {
        if (_failed)
        {
            return;
        }
        double now = World.Time.ElapsedTime;
        if (now < _nextScan)
        {
            return;
        }
        _nextScan = now + ScanInterval;

        try
        {
            Scan(now);
        }
        catch (System.Exception e)
        {
            // Never break the game over this: doors simply stop opening by themselves.
            _failed = true;
            Debug.LogError($"[{AutoDoorMod.MOD_NAME}] Automatic doors stopped: {e}");
        }
    }

    private void Scan(double now)
    {
        if (now >= _nextConfigRefresh)
        {
            _nextConfigRefresh = now + ConfigRefreshInterval;
            AutoDoorConfig.Reload();
        }

        CollectPlayers(now);
        bool indexRebuilt = RebuildIndexIfNeeded();
        ResolveWorldEntry();
        if (indexRebuilt && _pendingRestore.Count > 0)
        {
            RestoreDoorsLeftOpen();
        }

        float openDistance = AutoDoorConfig.OpenDistance;
        float reach = math.max(openDistance + DoorCloseMargin, MaxLookAheadDistance + PathRadius) + 1f;

        _seen.Clear();
        foreach (PlayerState player in _players)
        {
            int minX = (int)math.floor((player.Position.x - reach) / CellSize);
            int maxX = (int)math.floor((player.Position.x + reach) / CellSize);
            int minY = (int)math.floor((player.Position.y - reach) / CellSize);
            int maxY = (int)math.floor((player.Position.y + reach) / CellSize);
            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    if (!_cells.TryGetValue(CellKey(x, y), out List<DoorEntry> list))
                    {
                        continue;
                    }
                    foreach (DoorEntry door in list)
                    {
                        if (_seen.Add(door.Entity))
                        {
                            Evaluate(door.Entity, door.Position, door.IsGate, now);
                        }
                    }
                }
            }
        }

        // Doors we track but no player is near any more: let them close or be released.
        if (_tracks.Count > 0)
        {
            _stale.Clear();
            foreach (KeyValuePair<Entity, DoorTrack> pair in _tracks)
            {
                if (!_seen.Contains(pair.Key))
                {
                    _stale.Add(pair.Key);
                }
            }
            foreach (Entity door in _stale)
            {
                DoorTrack track = _tracks[door];
                Evaluate(door, track.Position, track.IsGate, now);
            }
        }

        PersistIfNeeded(now);
    }

    private void Evaluate(Entity door, float2 position, bool isGate, double now)
    {
        _tracks.TryGetValue(door, out DoorTrack track);
        bool tracked = _tracks.ContainsKey(door);

        if (!IsUsableDoor(door))
        {
            if (tracked)
            {
                ForgetTrack(door, track);
            }
            return;
        }

        ObjectDataCD data = EntityManager.GetComponentData<ObjectDataCD>(door);
        if (!IsSupportedVariation(data.variation))
        {
            if (tracked)
            {
                ForgetTrack(door, track);
            }
            return;
        }

        bool enabled = isGate ? AutoDoorConfig.Gates : AutoDoorConfig.Doors;
        float openDistance = AutoDoorConfig.OpenDistance;
        float closeDistance = openDistance + (isGate ? GateCloseMargin : DoorCloseMargin);

        if (tracked)
        {
            // Any change we did not make (a player clicked the door) hands the door back to them.
            if (data.variation != track.Variation || data.variationUpdateCount != track.UpdateCount)
            {
                track.Owned = false;
                track.Variation = data.variation;
                track.UpdateCount = data.variationUpdateCount;
                _persistDirty = true;
            }

            bool keepNear = AnyPlayerNear(position, closeDistance, true);
            if (!track.Owned)
            {
                if (keepNear)
                {
                    _tracks[door] = track;
                }
                else
                {
                    _tracks.Remove(door);
                }
                return;
            }

            if (!enabled)
            {
                // Turned off in the config while we held it open: close it and let go.
                if (IsOpen(data.variation))
                {
                    SetVariation(door, ref data, data.variation - 1);
                }
                ForgetTrack(door, track);
                return;
            }

            if (keepNear)
            {
                track.CloseAt = -1;
                if (!IsOpen(data.variation))
                {
                    SetVariation(door, ref data, data.variation + 1);
                    track.Variation = data.variation;
                    track.UpdateCount = data.variationUpdateCount;
                }
                _tracks[door] = track;
                return;
            }

            if (track.CloseAt < 0)
            {
                track.CloseAt = now + AutoDoorConfig.CloseDelay;
            }
            if (now >= track.CloseAt)
            {
                if (IsOpen(data.variation))
                {
                    SetVariation(door, ref data, data.variation - 1); // 1 -> 0, 3 -> 2
                }
                ForgetTrack(door, track);
                return;
            }
            _tracks[door] = track;
            return;
        }

        if (!enabled || !ShouldOpen(position, openDistance))
        {
            return;
        }

        if (IsOpen(data.variation))
        {
            // Someone opened it by hand: not ours, leave it alone until everyone leaves.
            _tracks[door] = new DoorTrack
            {
                Variation = data.variation,
                UpdateCount = data.variationUpdateCount,
                Owned = false,
                CloseAt = -1,
                Position = position,
                IsGate = isGate,
            };
            return;
        }

        SetVariation(door, ref data, data.variation + 1); // 0 -> 1, 2 -> 3
        _tracks[door] = new DoorTrack
        {
            Variation = data.variation,
            UpdateCount = data.variationUpdateCount,
            Owned = true,
            CloseAt = -1,
            Position = position,
            IsGate = isGate,
        };
        _persistDirty = true;
    }

    private void ForgetTrack(Entity door, DoorTrack track)
    {
        _tracks.Remove(door);
        if (track.Owned)
        {
            _persistDirty = true;
        }
    }

    private bool IsUsableDoor(Entity door)
    {
        return EntityManager.Exists(door) &&
               EntityManager.HasComponent<ObjectDataCD>(door) &&
               EntityManager.HasComponent<ChangeVariationTriggerCD>(door) &&
               !EntityManager.HasComponent<ActivatedByElectricityStateCD>(door) &&
               !EntityManager.HasComponent<ChangeVariationWhenContainingObjectCD>(door) &&
               !EntityManager.HasComponent<BlockInteractionCD>(door) &&
               !(EntityManager.HasComponent<EntityDestroyedCD>(door) && EntityManager.IsComponentEnabled<EntityDestroyedCD>(door));
    }

    // A closed door opens when a player is within the open distance (unless onlyWhenWalking),
    // or the door lies on the path a walking player is about to take.
    private bool ShouldOpen(float2 doorPosition, float openDistance)
    {
        float openDistanceSq = openDistance * openDistance;
        bool onlyWhenWalking = AutoDoorConfig.OnlyWhenWalking;
        foreach (PlayerState player in _players)
        {
            if (!onlyWhenWalking && math.distancesq(doorPosition, player.Position) <= openDistanceSq)
            {
                return true;
            }
            if (player.Walking &&
                DistanceSqToSegment(doorPosition, player.Position, player.LookAheadPosition) <= PathRadius * PathRadius)
            {
                return true;
            }
        }
        return false;
    }

    // Someone is within the distance, or walking into the door.
    private bool AnyPlayerNear(float2 doorPosition, float distance, bool includePath)
    {
        float distanceSq = distance * distance;
        foreach (PlayerState player in _players)
        {
            if (math.distancesq(doorPosition, player.Position) <= distanceSq)
            {
                return true;
            }
            if (includePath && player.Walking &&
                DistanceSqToSegment(doorPosition, player.Position, player.LookAheadPosition) <= PathRadius * PathRadius)
            {
                return true;
            }
        }
        return false;
    }

    private void CollectPlayers(double now)
    {
        _players.Clear();
        _seenPlayers.Clear();
        using (NativeArray<Entity> players = _playerQuery.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity player in players)
            {
                if (EntityManager.HasComponent<HealthCD>(player) && EntityManager.GetComponentData<HealthCD>(player).health <= 0)
                {
                    continue;
                }
                // Players that disconnected must not keep doors open.
                Entity connection = EntityManager.GetComponentData<PlayerGhost>(player).connection;
                if (!EntityManager.Exists(connection) || !EntityManager.HasComponent<NetworkStreamInGame>(connection) ||
                    EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection))
                {
                    continue;
                }
                _seenPlayers.Add(player);
                float2 position = EntityManager.GetComponentData<LocalTransform>(player).Position.xz;

                if (!_playerTracks.TryGetValue(player, out PlayerTrack track))
                {
                    track = new PlayerTrack { SamplePosition = position, SampleTime = now, Velocity = float2.zero };
                }
                else if (now - track.SampleTime >= VelocitySampleInterval)
                {
                    float2 velocity = (position - track.SamplePosition) / (float)(now - track.SampleTime);
                    track.Velocity = math.lengthsq(velocity) <= MaxPlausibleSpeed * MaxPlausibleSpeed ? velocity : float2.zero;
                    track.SamplePosition = position;
                    track.SampleTime = now;
                }
                _playerTracks[player] = track;

                float2 lookAhead = track.Velocity * LookAheadSeconds;
                float lookAheadLength = math.length(lookAhead);
                if (lookAheadLength > MaxLookAheadDistance)
                {
                    lookAhead *= MaxLookAheadDistance / lookAheadLength;
                    lookAheadLength = MaxLookAheadDistance;
                }
                _players.Add(new PlayerState
                {
                    Position = position,
                    LookAheadPosition = position + lookAhead,
                    Walking = lookAheadLength >= MinWalkingLookAhead,
                });
            }
        }

        // Forget players that left or died.
        if (_playerTracks.Count > _seenPlayers.Count)
        {
            _stale.Clear();
            foreach (Entity player in _playerTracks.Keys)
            {
                if (!_seenPlayers.Contains(player))
                {
                    _stale.Add(player);
                }
            }
            foreach (Entity player in _stale)
            {
                _playerTracks.Remove(player);
            }
        }
    }

    // Doors never move, so their positions are collected once and bucketed by area. They are
    // collected again only when a door or gate is placed, removed or streamed in/out.
    private bool RebuildIndexIfNeeded()
    {
        int doorVersion = EntityManager.GetComponentOrderVersion<DoorCD>();
        int gateVersion = EntityManager.GetComponentOrderVersion<GateCD>();
        if (doorVersion == _doorOrderVersion && gateVersion == _gateOrderVersion)
        {
            return false;
        }
        _doorOrderVersion = doorVersion;
        _gateOrderVersion = gateVersion;

        foreach (List<DoorEntry> list in _cells.Values)
        {
            list.Clear();
        }
        _doorsByTile.Clear();
        using (NativeArray<Entity> doors = _doorQuery.ToEntityArray(Allocator.Temp))
        {
            foreach (Entity door in doors)
            {
                float2 position = EntityManager.GetComponentData<LocalTransform>(door).Position.xz;
                DoorEntry entry = new DoorEntry
                {
                    Entity = door,
                    Position = position,
                    IsGate = EntityManager.HasComponent<GateCD>(door),
                };
                long key = CellKey((int)math.floor(position.x / CellSize), (int)math.floor(position.y / CellSize));
                if (!_cells.TryGetValue(key, out List<DoorEntry> list))
                {
                    list = new List<DoorEntry>();
                    _cells[key] = list;
                }
                list.Add(entry);
                _doorsByTile[Tile(position)] = entry;
            }
        }
        return true;
    }

    // ---- Per-world memory of held-open doors ------------------------------------------------

    private void ResolveWorldEntry()
    {
        if (_worldEntryResolved)
        {
            return;
        }
        if (!_serverGuidQuery.TryGetSingleton(out ServerGuidCD serverGuid) || !serverGuid.Value.IsValid)
        {
            return; // World not fully set up yet; try again next scan.
        }
        _worldEntryResolved = true;
        try
        {
            _worldEntry = API.Config.Register(AutoDoorMod.MOD_NAME, WorldsSection,
                "Doors and gates Door Keeper was holding open in this world when it was last running. They are closed again when the world loads. Safe to delete.",
                serverGuid.Value.ToString(), "");
            _lastPersisted = _worldEntry.Value ?? "";
            ParseTiles(_lastPersisted, _pendingRestore);
            if (_pendingRestore.Count > 0)
            {
                RestoreDoorsLeftOpen();
            }
        }
        catch (System.Exception e)
        {
            _worldEntry = null;
            Debug.LogWarning($"[{AutoDoorMod.MOD_NAME}] Could not read held-open doors for this world: {e.Message}");
        }
    }

    // Closes doors this mod was holding open when the game last stopped, if nobody is near them.
    private void RestoreDoorsLeftOpen()
    {
        int closed = 0;
        List<int2> resolved = new List<int2>();
        foreach (int2 tile in _pendingRestore)
        {
            if (!_doorsByTile.TryGetValue(tile, out DoorEntry entry))
            {
                continue; // Not loaded yet (or removed); retried when the door index changes.
            }
            resolved.Add(tile);
            if (!IsUsableDoor(entry.Entity) || _tracks.ContainsKey(entry.Entity))
            {
                continue;
            }
            ObjectDataCD data = EntityManager.GetComponentData<ObjectDataCD>(entry.Entity);
            if (!IsSupportedVariation(data.variation) || !IsOpen(data.variation))
            {
                continue;
            }
            float closeDistance = AutoDoorConfig.OpenDistance + (entry.IsGate ? GateCloseMargin : DoorCloseMargin);
            if (AnyPlayerNear(entry.Position, closeDistance, false))
            {
                // Someone is standing in it: take it over again; it closes once they leave.
                _tracks[entry.Entity] = new DoorTrack
                {
                    Variation = data.variation,
                    UpdateCount = data.variationUpdateCount,
                    Owned = true,
                    CloseAt = -1,
                    Position = entry.Position,
                    IsGate = entry.IsGate,
                };
                continue;
            }
            SetVariation(entry.Entity, ref data, data.variation - 1);
            closed++;
        }
        foreach (int2 tile in resolved)
        {
            _pendingRestore.Remove(tile);
        }
        if (resolved.Count > 0)
        {
            _persistDirty = true;
        }
        if (closed > 0)
        {
            Debug.Log($"[{AutoDoorMod.MOD_NAME}] Closed {closed} door(s) left open when the game last stopped.");
        }
    }

    private void PersistIfNeeded(double now)
    {
        if (!_persistDirty || _worldEntry == null || now < _nextPersist)
        {
            return;
        }
        _persistDirty = false;
        _nextPersist = now + PersistInterval;

        StringBuilder text = new StringBuilder();
        foreach (DoorTrack track in _tracks.Values)
        {
            if (track.Owned)
            {
                AppendTile(text, Tile(track.Position));
            }
        }
        foreach (int2 tile in _pendingRestore)
        {
            AppendTile(text, tile);
        }
        string value = text.ToString();
        if (value == _lastPersisted)
        {
            return;
        }
        try
        {
            _worldEntry.Value = value;
            _lastPersisted = value;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[{AutoDoorMod.MOD_NAME}] Could not save held-open doors: {e.Message}");
        }
    }

    private static void AppendTile(StringBuilder text, int2 tile)
    {
        if (text.Length > 0)
        {
            text.Append(';');
        }
        text.Append(tile.x.ToString(CultureInfo.InvariantCulture));
        text.Append(',');
        text.Append(tile.y.ToString(CultureInfo.InvariantCulture));
    }

    private static void ParseTiles(string text, HashSet<int2> into)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }
        foreach (string part in text.Split(';'))
        {
            string[] xy = part.Split(',');
            if (xy.Length == 2 &&
                int.TryParse(xy[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) &&
                int.TryParse(xy[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
            {
                into.Add(new int2(x, y));
            }
        }
    }

    // ---- Helpers ------------------------------------------------------------------------------

    protected override void OnDestroy()
    {
        _tracks.Clear();
        _playerTracks.Clear();
        _cells.Clear();
        _doorsByTile.Clear();
        base.OnDestroy();
    }

    // Writes a new variation and bumps variationUpdateCount, like the game's SetVariation path
    // does: a client showing a locally overridden variation only accepts a newer update count.
    private void SetVariation(Entity door, ref ObjectDataCD objectData, int variation)
    {
        objectData.variation = variation;
        unchecked
        {
            objectData.variationUpdateCount++;
        }
        EntityManager.SetComponentData(door, objectData);
    }

    private static long CellKey(int x, int y) => ((long)x << 32) ^ (uint)y;

    private static int2 Tile(float2 position) => new int2((int)math.round(position.x), (int)math.round(position.y));

    // Squared distance from point p to the segment a-b.
    private static float DistanceSqToSegment(float2 p, float2 a, float2 b)
    {
        float2 ab = b - a;
        float lengthSq = math.lengthsq(ab);
        if (lengthSq < 1e-6f)
        {
            return math.distancesq(p, a);
        }
        float t = math.saturate(math.dot(p - a, ab) / lengthSq);
        return math.distancesq(p, a + ab * t);
    }

    // Doors and gates use 0/1 (horizontal closed/open) and 2/3 (vertical closed/open).
    private static bool IsSupportedVariation(int variation) => variation >= 0 && variation <= 3;

    private static bool IsOpen(int variation) => (variation & 1) != 0;
}

// Created explicitly in the client world by AutoDoorMod (see RegisterClientSystem).
// Only touches a client-local marker; never changes door state.
[DisableAutoCreation]
[WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
public class AutoDoorClientSystem : SystemBase
{
    // The game keeps the "recently used" marker for about a second; refresh it 10 times a second.
    private const double ScanInterval = 0.1;
    // Mark doors this close to the local player (in tiles). Covers the server's open distance
    // plus its look-ahead along the player's path.
    private const float MarkDistance = 6f;

    private EntityQuery _doorQuery;
    private EntityQuery _localPlayerQuery;
    private EntityQuery _connectionQuery;
    private EntityQuery _networkTimeQuery;
    private readonly List<float2> _localPositions = new List<float2>();
    private double _nextScan;
    private bool _failed;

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
                ComponentType.ReadOnly<ChangeVariationTriggerCD>(),
                ComponentType.ReadOnly<ObjectDataCD>(),
                ComponentType.ReadOnly<LocalTransform>(),
                ComponentType.ReadOnly<GhostInstance>(),
                ComponentType.ReadWrite<MoveToPredictedByCombatOrInventoryInteractionCD>(),
            },
            None = new[]
            {
                ComponentType.ReadOnly<ActivatedByElectricityStateCD>(),
                ComponentType.ReadOnly<ChangeVariationWhenContainingObjectCD>(),
                ComponentType.ReadOnly<BlockInteractionCD>(),
                ComponentType.ReadOnly<EntityDestroyedCD>(),
            },
        });

        _localPlayerQuery = GetEntityQuery(
            ComponentType.ReadOnly<PlayerGhost>(),
            ComponentType.ReadOnly<GhostOwnerIsLocal>(),
            ComponentType.ReadOnly<LocalTransform>());

        _connectionQuery = GetEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<NetworkStreamInGame>() },
            None = new[] { ComponentType.ReadOnly<NetworkStreamRequestDisconnect>() },
        });

        _networkTimeQuery = GetEntityQuery(ComponentType.ReadOnly<NetworkTime>());
    }

    protected override void OnUpdate()
    {
        if (_failed || _connectionQuery.IsEmptyIgnoreFilter)
        {
            return;
        }
        double now = World.Time.ElapsedTime;
        if (now < _nextScan)
        {
            return;
        }
        _nextScan = now + ScanInterval;

        if (!_networkTimeQuery.TryGetSingleton(out NetworkTime networkTime) || !networkTime.ServerTick.IsValid)
        {
            return;
        }

        try
        {
            _localPositions.Clear();
            using (NativeArray<Entity> players = _localPlayerQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity player in players)
                {
                    _localPositions.Add(EntityManager.GetComponentData<LocalTransform>(player).Position.xz);
                }
            }
            if (_localPositions.Count == 0)
            {
                return;
            }

            float markDistanceSq = MarkDistance * MarkDistance;
            using (NativeArray<Entity> doors = _doorQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity door in doors)
                {
                    float2 doorPosition = EntityManager.GetComponentData<LocalTransform>(door).Position.xz;
                    bool near = false;
                    foreach (float2 local in _localPositions)
                    {
                        if (math.distancesq(doorPosition, local) <= markDistanceSq)
                        {
                            near = true;
                            break;
                        }
                    }
                    if (!near || EntityManager.GetComponentData<GhostInstance>(door).ghostType < 0)
                    {
                        continue;
                    }
                    MoveToPredictedByCombatOrInventoryInteractionCD marker =
                        EntityManager.GetComponentData<MoveToPredictedByCombatOrInventoryInteractionCD>(door);
                    marker.SetLastInteractionTick(networkTime.ServerTick);
                    EntityManager.SetComponentData(door, marker);
                }
            }
        }
        catch (System.Exception e)
        {
            // Never break the game over this: doors still work, just with the normal delay.
            _failed = true;
            Debug.LogWarning($"[{AutoDoorMod.MOD_NAME}] Fast door sync stopped: {e.Message}");
        }
    }
}
