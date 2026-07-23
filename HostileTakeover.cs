using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Oxide.Core;
using UnityEngine;
using UnityEngine.AI;

namespace Oxide.Plugins
{
    [Info("Hostile Takeover", "FourEightZer0", "1.7.2")]
    [Description("Spawns hackable locked crates guarded by hostile NPCs and a boss at recorded monuments.")]
    public class HostileTakeover : RustPlugin
    {
        private const string AdminPermission = "hostiletakeover.admin";
        private const string LandScientistPrefab =
            "assets/rust.ai/agents/npcplayer/humannpc/scientist/scientistnpc_full_any.prefab";
        private const string TunnelDwellerPrefab =
            "assets/rust.ai/agents/npcplayer/humannpc/tunneldweller/npc_tunneldweller.prefab";
        private const string RemovedHeavyScientistPrefab =
            "assets/rust.ai/agents/npcplayer/humannpc/heavyscientist/heavyscientist.prefab";
        private const string LandHeavyScientistPrefab =
            "assets/rust.ai/agents/npcplayer/humannpc/scientist/scientistnpc_heavy.prefab";
        private const string Gen2ScientistPrefab =
            "assets/rust.ai/agents/npcplayer/humannpc/scientist/gen2/scientist2.prefab";
        private const string Gen2HeavyScientistPrefab =
            "assets/rust.ai/agents/npcplayer/humannpc/scientist/gen2/scientist2.heavy.prefab";

        private PluginConfig _config;
        private StoredData _storedData;
        private Timer _autoEventTimer;

        private readonly Dictionary<string, ActiveEvent> _activeEvents =
            new Dictionary<string, ActiveEvent>(StringComparer.OrdinalIgnoreCase);

        private class PluginConfig
        {
            [JsonProperty("Auto events enabled")]
            public bool AutoEventsEnabled = false;

            [JsonProperty("First auto event delay (minutes)")]
            public float FirstAutoEventDelayMinutes = 10f;

            [JsonProperty("Auto event interval (minutes)")]
            public float AutoEventIntervalMinutes = 45f;

            [JsonProperty("Maximum concurrent events")]
            public int MaximumConcurrentEvents = 1;

            [JsonProperty("Event lifetime (minutes)")]
            public float EventLifetimeMinutes = 30f;

            [JsonProperty("Crate hack time (seconds)")]
            public float CrateHackTimeSeconds = 120f;

            [JsonProperty("Require all scientists dead before hacking crate")]
            public bool RequireAllScientistsDead = true;

            [JsonProperty("Guard count")]
            public int GuardCount = 6;

            [JsonProperty("Guard spawn radius")]
            public float GuardSpawnRadius = 12f;

            [JsonProperty("Guard health")]
            public float GuardHealth = 250f;

            [JsonProperty("NPC NavMesh search radius")]
            public float NpcNavMeshSearchRadius = 12f;

            [JsonProperty("NPC spawn search attempts")]
            public int NpcSpawnSearchAttempts = 12;

            [JsonProperty("Use stationary NPCs when no NavMesh is available")]
            public bool UseStationaryNpcFallback = true;

            [JsonProperty("Broadcast event starts")]
            public bool BroadcastEventStarts = true;

            [JsonProperty("Event start message")]
            public string EventStartMessage =
                "A hostile takeover of {monument} at {grid} has begun. " +
                "Take it back to claim the loot!";

            [JsonProperty("Crate prefab")]
            public string CratePrefab =
                "assets/prefabs/deployable/chinooklockedcrate/codelockedhackablecrate.prefab";

            [JsonProperty("Scientist prefab")]
            public string ScientistPrefab = TunnelDwellerPrefab;

            [JsonProperty("Boss enabled")]
            public bool BossEnabled = true;

            [JsonProperty("Boss scientist prefab")]
            public string BossScientistPrefab = LandHeavyScientistPrefab;

            [JsonProperty("Boss health")]
            public float BossHealth = 1000f;

            [JsonProperty("Boss spawn radius")]
            public float BossSpawnRadius = 7f;

            [JsonProperty("Map marker enabled")]
            public bool MapMarkerEnabled = true;

            [JsonProperty("Map marker radius")]
            public float MapMarkerRadius = 0.4f;

            [JsonProperty("Map marker opacity")]
            public float MapMarkerOpacity = 0.85f;

            [JsonProperty("Map marker primary color")]
            public string MapMarkerPrimaryColor = "#D94B3D";

            [JsonProperty("Map marker outline color")]
            public string MapMarkerOutlineColor = "#000000";

            [JsonProperty("Map information marker enabled")]
            public bool MapInformationMarkerEnabled = true;

            [JsonProperty("Map information marker title")]
            public string MapInformationMarkerTitle = "HOSTILE TAKEOVER";
        }

        private class StoredData
        {
            public bool DefaultLocationsInstalled;

            public Dictionary<string, EventLocation> Locations =
                new Dictionary<string, EventLocation>(StringComparer.OrdinalIgnoreCase);
        }

        private class EventLocation
        {
            public string Name;
            public string MonumentPrefab;
            public string MonumentLabel;
            public SerializableVector3 LocalPosition;
            public float LocalYaw;
            public bool Enabled = true;
        }

        private class SerializableVector3
        {
            public float X;
            public float Y;
            public float Z;

            public SerializableVector3()
            {
            }

            public SerializableVector3(Vector3 value)
            {
                X = value.x;
                Y = value.y;
                Z = value.z;
            }

            public Vector3 ToVector3()
            {
                return new Vector3(X, Y, Z);
            }
        }

        private class ActiveEvent
        {
            public string Key;
            public string LocationName;
            public string MonumentLabel;
            public HackableLockedCrate Crate;
            public VendingMachineMapMarker InformationMarker;
            public readonly List<BaseEntity> Entities = new List<BaseEntity>();
            public readonly List<BaseCombatEntity> Scientists = new List<BaseCombatEntity>();
            public Timer ExpiryTimer;
        }

        protected override void LoadDefaultConfig()
        {
            _config = new PluginConfig();
            PrintWarning("Created a new configuration file.");
        }

        protected override void LoadConfig()
        {
            base.LoadConfig();

            try
            {
                _config = Config.ReadObject<PluginConfig>();
                if (_config == null)
                    throw new JsonException("Configuration was empty.");
            }
            catch (Exception exception)
            {
                PrintError("Could not read the configuration; using defaults: " + exception.Message);
                LoadDefaultConfig();
            }

            MigrateConfig();
            ValidateConfig();
            SaveConfig();
        }

        protected override void SaveConfig()
        {
            Config.WriteObject(_config, true);
        }

        private void ValidateConfig()
        {
            _config.FirstAutoEventDelayMinutes = Mathf.Max(0.1f, _config.FirstAutoEventDelayMinutes);
            _config.AutoEventIntervalMinutes = Mathf.Max(1f, _config.AutoEventIntervalMinutes);
            _config.MaximumConcurrentEvents = Mathf.Max(1, _config.MaximumConcurrentEvents);
            _config.EventLifetimeMinutes = Mathf.Max(1f, _config.EventLifetimeMinutes);
            _config.CrateHackTimeSeconds = Mathf.Max(1f, _config.CrateHackTimeSeconds);
            _config.GuardCount = Mathf.Clamp(_config.GuardCount, 0, 30);
            _config.GuardSpawnRadius = Mathf.Max(2f, _config.GuardSpawnRadius);
            _config.GuardHealth = Mathf.Max(1f, _config.GuardHealth);
            _config.NpcNavMeshSearchRadius = Mathf.Clamp(_config.NpcNavMeshSearchRadius, 2f, 30f);
            _config.NpcSpawnSearchAttempts = Mathf.Clamp(_config.NpcSpawnSearchAttempts, 1, 30);
            _config.BossHealth = Mathf.Max(1f, _config.BossHealth);
            _config.BossSpawnRadius = Mathf.Max(2f, _config.BossSpawnRadius);
            _config.MapMarkerRadius = Mathf.Clamp(_config.MapMarkerRadius, 0.05f, 5f);
            _config.MapMarkerOpacity = Mathf.Clamp01(_config.MapMarkerOpacity);
            if (string.IsNullOrWhiteSpace(_config.MapInformationMarkerTitle))
                _config.MapInformationMarkerTitle = "HOSTILE TAKEOVER";
            if (string.IsNullOrWhiteSpace(_config.EventStartMessage))
            {
                _config.EventStartMessage =
                    "A hostile takeover of {monument} at {grid} has begun. " +
                    "Take it back to claim the loot!";
            }
        }

        private void MigrateConfig()
        {
            bool migrated = false;

            if (string.IsNullOrEmpty(_config.ScientistPrefab) ||
                string.Equals(
                    _config.ScientistPrefab,
                    Gen2ScientistPrefab,
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    _config.ScientistPrefab,
                    LandScientistPrefab,
                    StringComparison.OrdinalIgnoreCase))
            {
                _config.ScientistPrefab = TunnelDwellerPrefab;
                migrated = true;
            }

            if (string.IsNullOrEmpty(_config.BossScientistPrefab) ||
                string.Equals(
                    _config.BossScientistPrefab,
                    RemovedHeavyScientistPrefab,
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    _config.BossScientistPrefab,
                    Gen2HeavyScientistPrefab,
                    StringComparison.OrdinalIgnoreCase))
            {
                _config.BossScientistPrefab = LandHeavyScientistPrefab;
                migrated = true;
            }

            if (migrated)
                PrintWarning("Migrated NPC prefab paths to the current Hostile Takeover defaults.");
        }

        private void Init()
        {
            permission.RegisterPermission(AdminPermission, this);
            LoadData();
        }

        private void OnServerInitialized()
        {
            if (_config.AutoEventsEnabled)
            {
                _autoEventTimer = timer.Once(
                    _config.FirstAutoEventDelayMinutes * 60f,
                    StartAutoEventLoop);
            }
        }

        private void Unload()
        {
            if (_autoEventTimer != null && !_autoEventTimer.Destroyed)
                _autoEventTimer.Destroy();

            foreach (string key in _activeEvents.Keys.ToList())
                StopEvent(key, false);
        }

        private void LoadData()
        {
            try
            {
                _storedData = Interface.Oxide.DataFileSystem.ReadObject<StoredData>(Name);
            }
            catch (Exception exception)
            {
                PrintError("Could not read saved locations; starting empty: " + exception.Message);
                _storedData = new StoredData();
            }

            if (_storedData == null)
                _storedData = new StoredData();

            if (_storedData.Locations == null)
            {
                _storedData.Locations =
                    new Dictionary<string, EventLocation>(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                _storedData.Locations = new Dictionary<string, EventLocation>(
                    _storedData.Locations,
                    StringComparer.OrdinalIgnoreCase);
            }

            InstallDefaultLocations();
        }

        private void InstallDefaultLocations()
        {
            if (_storedData.DefaultLocationsInstalled)
                return;

            if (_storedData.Locations.Count == 0)
            {
                _storedData.Locations["supermarket"] = new EventLocation
                {
                    Name = "supermarket",
                    MonumentPrefab =
                        "assets/bundled/prefabs/autospawn/monument/roadside/supermarket_1.prefab",
                    MonumentLabel = "Abandoned Supermarket",
                    LocalPosition = new SerializableVector3
                    {
                        X = -4.20754671f,
                        Y = 0.0250000954f,
                        Z = 2.008959f
                    },
                    LocalYaw = 135.145416f,
                    Enabled = true
                };

                Puts("Installed the default Abandoned Supermarket event location.");
            }

            _storedData.DefaultLocationsInstalled = true;
            SaveData();
        }

        private void SaveData()
        {
            Interface.Oxide.DataFileSystem.WriteObject(Name, _storedData);
        }

        private void StartAutoEventLoop()
        {
            TryStartRandomEvent();
            _autoEventTimer = timer.Every(
                _config.AutoEventIntervalMinutes * 60f,
                TryStartRandomEvent);
        }

        private void TryStartRandomEvent()
        {
            RemoveDeadEvents();

            if (_activeEvents.Count >= _config.MaximumConcurrentEvents)
                return;

            List<EventLocation> candidates = _storedData.Locations.Values
                .Where(location => location.Enabled && FindAvailableMonuments(location).Count > 0)
                .ToList();

            if (candidates.Count == 0)
            {
                PrintWarning("No enabled, available monument event locations have been recorded.");
                return;
            }

            EventLocation selected = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            string error;
            if (!TryStartEvent(selected, out error))
                PrintWarning("Automatic event could not start: " + error);
        }

        private bool TryStartEvent(EventLocation location, out string error)
        {
            error = null;
            List<MonumentInfo> available = FindAvailableMonuments(location);

            if (available.Count == 0)
            {
                error = "No unused instance of that monument exists on this map.";
                return false;
            }

            MonumentInfo monument = available[UnityEngine.Random.Range(0, available.Count)];
            Vector3 cratePosition = monument.transform.TransformPoint(location.LocalPosition.ToVector3());
            Quaternion crateRotation = Quaternion.Euler(
                0f,
                monument.transform.eulerAngles.y + location.LocalYaw,
                0f);

            BaseEntity crateEntity = GameManager.server.CreateEntity(
                _config.CratePrefab,
                cratePosition,
                crateRotation,
                true);

            HackableLockedCrate crate = crateEntity as HackableLockedCrate;
            if (crate == null)
            {
                if (crateEntity != null)
                    crateEntity.Kill();

                error = "The configured crate prefab is invalid or is not a hackable locked crate.";
                return false;
            }

            crate.enableSaving = false;
            crate.Spawn();
            crate.hackSeconds = Mathf.Max(
                0f,
                HackableLockedCrate.requiredHackSeconds - _config.CrateHackTimeSeconds);

            string key = MakeEventKey(location.Name, monument);
            ActiveEvent activeEvent = new ActiveEvent
            {
                Key = key,
                LocationName = location.Name,
                MonumentLabel = location.MonumentLabel,
                Crate = crate
            };
            activeEvent.Entities.Add(crate);
            _activeEvents[key] = activeEvent;

            if (_config.MapMarkerEnabled)
                TrySpawnMapMarker(cratePosition, activeEvent);

            for (int index = 0; index < _config.GuardCount; index++)
            {
                float angle = (360f / Mathf.Max(1, _config.GuardCount)) * index;
                angle += UnityEngine.Random.Range(-15f, 15f);
                float radius = UnityEngine.Random.Range(
                    _config.GuardSpawnRadius * 0.65f,
                    _config.GuardSpawnRadius);
                Vector3 offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
                TrySpawnScientist(
                    _config.ScientistPrefab,
                    _config.GuardHealth,
                    cratePosition + offset,
                    cratePosition,
                    "guard",
                    activeEvent);
            }

            if (_config.BossEnabled)
            {
                float bossAngle = UnityEngine.Random.Range(0f, 360f);
                Vector3 bossOffset = Quaternion.Euler(0f, bossAngle, 0f) *
                    Vector3.forward * _config.BossSpawnRadius;

                TrySpawnScientist(
                    _config.BossScientistPrefab,
                    _config.BossHealth,
                    cratePosition + bossOffset,
                    cratePosition,
                    "boss",
                    activeEvent);
            }

            if (_config.MapInformationMarkerEnabled)
                TrySpawnInformationMarker(cratePosition, activeEvent);

            activeEvent.ExpiryTimer = timer.Once(
                _config.EventLifetimeMinutes * 60f,
                delegate { StopEvent(key, true); });

            if (_config.BroadcastEventStarts)
            {
                string startMessage = _config.EventStartMessage
                    .Replace("{monument}", location.MonumentLabel)
                    .Replace("{grid}", GetMapGrid(cratePosition));
                PrintToChat(
                    "<color=#d6a448>[Hostile Takeover]</color> " + startMessage);
            }

            Puts("Started event '" + location.Name + "' at " + location.MonumentLabel + ".");
            return true;
        }

        private string GetMapGrid(Vector3 position)
        {
            float worldSize = ConVar.Server.worldsize;
            int gridCount = Mathf.Max(1, Mathf.FloorToInt(worldSize * 7f / 1024f));
            float gridSize = worldSize / gridCount;
            float halfWorldSize = worldSize * 0.5f;

            int column = Mathf.Clamp(
                Mathf.FloorToInt((position.x + halfWorldSize) / gridSize),
                0,
                gridCount - 1);
            int row = Mathf.Clamp(
                Mathf.FloorToInt((halfWorldSize - position.z) / gridSize),
                0,
                gridCount - 1);

            return GetGridColumnName(column) + row;
        }

        private string GetGridColumnName(int column)
        {
            string name = string.Empty;
            do
            {
                name = (char)('A' + column % 26) + name;
                column = column / 26 - 1;
            }
            while (column >= 0);

            return name;
        }

        private bool TrySpawnMapMarker(Vector3 position, ActiveEvent activeEvent)
        {
            const string markerPrefab = "assets/prefabs/tools/map/genericradiusmarker.prefab";
            MapMarkerGenericRadius marker = GameManager.server.CreateEntity(
                markerPrefab,
                position,
                Quaternion.identity,
                true) as MapMarkerGenericRadius;

            if (marker == null)
            {
                PrintWarning("The Hostile Takeover map marker could not be spawned.");
                return false;
            }

            Color primaryColor;
            if (!ColorUtility.TryParseHtmlString(_config.MapMarkerPrimaryColor, out primaryColor))
            {
                primaryColor = new Color(0.85f, 0.29f, 0.24f);
                PrintWarning("Invalid map marker primary color; using the default red-orange.");
            }

            Color outlineColor;
            if (!ColorUtility.TryParseHtmlString(_config.MapMarkerOutlineColor, out outlineColor))
            {
                outlineColor = Color.black;
                PrintWarning("Invalid map marker outline color; using black.");
            }

            marker.enableSaving = false;
            marker.alpha = _config.MapMarkerOpacity;
            marker.radius = _config.MapMarkerRadius;
            marker.color1 = primaryColor;
            marker.color2 = outlineColor;
            marker.Spawn();
            marker.SendUpdate();
            activeEvent.Entities.Add(marker);
            return true;
        }

        private bool TrySpawnInformationMarker(Vector3 position, ActiveEvent activeEvent)
        {
            const string markerPrefab =
                "assets/prefabs/deployable/vendingmachine/vending_mapmarker.prefab";
            VendingMachineMapMarker marker = GameManager.server.CreateEntity(
                markerPrefab,
                position,
                Quaternion.identity,
                true) as VendingMachineMapMarker;

            if (marker == null)
            {
                PrintWarning("The Hostile Takeover information marker could not be spawned.");
                return false;
            }

            marker.enableSaving = false;
            marker.markerShopName = BuildInformationMarkerText(activeEvent);
            marker.Spawn();
            marker.SendNetworkUpdate();
            activeEvent.InformationMarker = marker;
            activeEvent.Entities.Add(marker);
            return true;
        }

        private int CountAliveEnemies(ActiveEvent activeEvent)
        {
            return activeEvent.Scientists.Count(scientist =>
                scientist != null &&
                !scientist.IsDestroyed &&
                scientist.health > 0f);
        }

        private string BuildInformationMarkerText(ActiveEvent activeEvent)
        {
            int aliveEnemies = CountAliveEnemies(activeEvent);
            string status = aliveEnemies == 0
                ? "CRATE READY"
                : aliveEnemies + (aliveEnemies == 1 ? " ENEMY" : " ENEMIES");

            return _config.MapInformationMarkerTitle + " - " + activeEvent.MonumentLabel +
                " | " + status + " | " +
                Mathf.RoundToInt(_config.CrateHackTimeSeconds) + "s HACK";
        }

        private void UpdateInformationMarker(ActiveEvent activeEvent)
        {
            VendingMachineMapMarker marker = activeEvent.InformationMarker;
            if (marker == null || marker.IsDestroyed)
                return;

            marker.markerShopName = BuildInformationMarkerText(activeEvent);
            marker.SendNetworkUpdate();
        }

        private bool TrySpawnScientist(
            string prefab,
            float health,
            Vector3 desiredPosition,
            Vector3 lookAtPosition,
            string role,
            ActiveEvent activeEvent)
        {
            Vector3 spawnPosition;
            bool useNavMesh = TryFindNpcSpawnPosition(desiredPosition, out spawnPosition);

            if (!useNavMesh)
            {
                if (!_config.UseStationaryNpcFallback ||
                    !TryFindGround(desiredPosition, out spawnPosition))
                {
                    PrintWarning(
                        "Skipped a " + role +
                        " because no nearby NavMesh or safe ground position was found.");
                    return false;
                }
            }

            Vector3 lookDirection = lookAtPosition - spawnPosition;
            lookDirection.y = 0f;
            Quaternion rotation = lookDirection.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(lookDirection)
                : Quaternion.identity;

            BaseEntity scientist = GameManager.server.CreateEntity(
                prefab,
                spawnPosition,
                rotation,
                true);

            if (scientist == null)
            {
                PrintWarning("The configured " + role + " scientist prefab could not be spawned: " + prefab);
                return false;
            }

            BasePlayer npcPlayer = scientist as BasePlayer;
            if (npcPlayer == null)
            {
                UnityEngine.Object.DestroyImmediate(scientist.gameObject);
                PrintWarning(
                    "Rejected the configured " + role +
                    " prefab because it is not a supported NPC player: " + prefab);
                return false;
            }

            int walkableArea = NavMesh.GetAreaFromName("Walkable");
            int walkableMask = walkableArea >= 0
                ? 1 << walkableArea
                : NavMesh.AllAreas;

            BaseNavigator navigator = npcPlayer.GetComponent<BaseNavigator>();
            NavMeshAgent navAgent = npcPlayer.GetComponent<NavMeshAgent>();
            if (navigator != null)
            {
                navigator.DefaultArea = "Walkable";
                if (!useNavMesh)
                    navigator.CanUseNavMesh = false;
            }

            if (navAgent != null)
                navAgent.areaMask = walkableMask;

            scientist.enableSaving = false;
            scientist.Spawn();

            if (useNavMesh &&
                (navAgent == null || !navAgent.isOnNavMesh))
            {
                if (_config.UseStationaryNpcFallback && navigator != null)
                {
                    navigator.CanUseNavMesh = false;
                    useNavMesh = false;
                }
                else
                {
                    scientist.Kill();
                    PrintWarning(
                        "Skipped a " + role +
                        " because its ScientistNPC agent could not bind to the Walkable NavMesh.");
                    return false;
                }
            }

            BaseCombatEntity combatScientist = scientist as BaseCombatEntity;
            if (combatScientist != null)
            {
                combatScientist.InitializeHealth(health, health);
                combatScientist.SendNetworkUpdateImmediate();
                activeEvent.Scientists.Add(combatScientist);
            }

            activeEvent.Entities.Add(scientist);

            if (!useNavMesh)
                Puts("Spawned a stationary " + role + " because no nearby NavMesh was available.");

            return true;
        }

        private bool TryFindNpcSpawnPosition(Vector3 desiredPosition, out Vector3 spawnPosition)
        {
            int walkableArea = NavMesh.GetAreaFromName("Walkable");
            int walkableMask = walkableArea >= 0
                ? 1 << walkableArea
                : NavMesh.AllAreas;

            for (int attempt = 0; attempt < _config.NpcSpawnSearchAttempts; attempt++)
            {
                Vector3 candidate = desiredPosition;

                if (attempt > 0)
                {
                    Vector2 randomOffset = UnityEngine.Random.insideUnitCircle *
                        _config.NpcNavMeshSearchRadius;
                    candidate += new Vector3(randomOffset.x, 0f, randomOffset.y);
                }

                Vector3 groundPosition;
                if (!TryFindGround(candidate, out groundPosition))
                    continue;

                NavMeshHit navMeshHit;
                if (!NavMesh.SamplePosition(
                    groundPosition,
                    out navMeshHit,
                    2f,
                    walkableMask))
                {
                    continue;
                }

                if (Mathf.Abs(navMeshHit.position.y - groundPosition.y) > 2f)
                    continue;

                spawnPosition = navMeshHit.position + Vector3.up * 0.1f;
                return true;
            }

            spawnPosition = desiredPosition;
            return false;
        }

        private List<MonumentInfo> FindAvailableMonuments(EventLocation location)
        {
            if (TerrainMeta.Path == null || TerrainMeta.Path.Monuments == null)
                return new List<MonumentInfo>();

            return TerrainMeta.Path.Monuments
                .Where(monument => monument != null &&
                    string.Equals(monument.name, location.MonumentPrefab, StringComparison.OrdinalIgnoreCase) &&
                    !_activeEvents.ContainsKey(MakeEventKey(location.Name, monument)))
                .ToList();
        }

        private string MakeEventKey(string locationName, MonumentInfo monument)
        {
            Vector3 position = monument.transform.position;
            return string.Format(
                "{0}:{1:0.0}:{2:0.0}:{3:0.0}",
                locationName,
                position.x,
                position.y,
                position.z);
        }

        private bool TryFindGround(Vector3 nearPosition, out Vector3 groundPosition)
        {
            RaycastHit hit;
            int mask = LayerMask.GetMask("Terrain", "World", "Construction", "Default");

            if (Physics.Raycast(
                nearPosition + Vector3.up * 20f,
                Vector3.down,
                out hit,
                60f,
                mask,
                QueryTriggerInteraction.Ignore))
            {
                groundPosition = hit.point + Vector3.up * 0.1f;
                return true;
            }

            groundPosition = nearPosition;
            return false;
        }

        private void StopEvent(string key, bool announce)
        {
            ActiveEvent activeEvent;
            if (!_activeEvents.TryGetValue(key, out activeEvent))
                return;

            if (activeEvent.ExpiryTimer != null && !activeEvent.ExpiryTimer.Destroyed)
                activeEvent.ExpiryTimer.Destroy();

            foreach (BaseEntity entity in activeEvent.Entities)
            {
                if (entity != null && !entity.IsDestroyed)
                    entity.Kill();
            }

            _activeEvents.Remove(key);

            if (announce)
            {
                PrintToChat(
                    "<color=#d6a448>[Hostile Takeover]</color> The event at " +
                    activeEvent.MonumentLabel + " has ended.");
            }
        }

        private void RemoveDeadEvents()
        {
            foreach (KeyValuePair<string, ActiveEvent> pair in _activeEvents.ToList())
            {
                if (pair.Value.Crate == null || pair.Value.Crate.IsDestroyed)
                    StopEvent(pair.Key, false);
            }
        }

        private void OnEntityKill(BaseNetworkable entity)
        {
            HackableLockedCrate crate = entity as HackableLockedCrate;
            if (crate == null)
                return;

            KeyValuePair<string, ActiveEvent> match = _activeEvents.FirstOrDefault(
                pair => pair.Value.Crate == crate);

            if (!string.IsNullOrEmpty(match.Key))
                NextTick(delegate { StopEvent(match.Key, false); });
        }

        private void OnEntityDeath(BaseCombatEntity entity, HitInfo info)
        {
            ActiveEvent activeEvent = _activeEvents.Values.FirstOrDefault(
                currentEvent => currentEvent.Scientists.Contains(entity));

            if (activeEvent == null)
                return;

            NextTick(delegate { UpdateInformationMarker(activeEvent); });
        }

        private object CanHackCrate(BasePlayer player, HackableLockedCrate crate)
        {
            if (!_config.RequireAllScientistsDead || player == null || crate == null)
                return null;

            ActiveEvent activeEvent = _activeEvents.Values.FirstOrDefault(
                currentEvent => currentEvent.Crate == crate);

            if (activeEvent == null)
                return null;

            int aliveScientists = CountAliveEnemies(activeEvent);

            if (aliveScientists == 0)
                return null;

            Reply(
                player,
                "The crate is secured. Kill the remaining " + aliveScientists +
                (aliveScientists == 1 ? " enemy" : " enemies") + " first.");
            return false;
        }

        [ChatCommand("takeover")]
        private void MonumentEventCommand(BasePlayer player, string command, string[] args)
        {
            if (!IsAdmin(player))
            {
                Reply(player, "You do not have permission to use this command.");
                return;
            }

            if (args.Length == 0)
            {
                ShowHelp(player);
                return;
            }

            string subCommand = args[0].ToLowerInvariant();

            if (subCommand == "add")
            {
                if (args.Length < 2)
                {
                    Reply(player, "Usage: /takeover add <location-name>");
                    return;
                }

                AddLocation(player, args[1]);
                return;
            }

            if (subCommand == "remove")
            {
                if (args.Length < 2)
                {
                    Reply(player, "Usage: /takeover remove <location-name>");
                    return;
                }

                if (_storedData.Locations.Remove(args[1]))
                {
                    SaveData();
                    Reply(player, "Removed location '" + args[1] + "'.");
                }
                else
                {
                    Reply(player, "No saved location named '" + args[1] + "' exists.");
                }
                return;
            }

            if (subCommand == "list")
            {
                ShowLocations(player);
                return;
            }

            if (subCommand == "nearby")
            {
                MonumentInfo nearest = FindNearestMonument(player.transform.position);
                if (nearest == null)
                    Reply(player, "No monument was found on this map.");
                else
                    Reply(player, "Nearest monument: " + GetMonumentLabel(nearest) +
                        " (" + Vector3.Distance(player.transform.position, nearest.transform.position).ToString("0") +
                        "m from its origin)");
                return;
            }

            if (subCommand == "start")
            {
                if (args.Length < 2)
                {
                    Reply(player, "Usage: /takeover start <location-name>");
                    return;
                }

                EventLocation location;
                if (!_storedData.Locations.TryGetValue(args[1], out location))
                {
                    Reply(player, "No saved location named '" + args[1] + "' exists.");
                    return;
                }

                string error;
                if (TryStartEvent(location, out error))
                    Reply(player, "Started event '" + location.Name + "'.");
                else
                    Reply(player, "Could not start the event: " + error);
                return;
            }

            if (subCommand == "stop")
            {
                if (args.Length < 2)
                {
                    Reply(player, "Usage: /takeover stop <location-name|all>");
                    return;
                }

                int stopped = StopEventsByName(args[1]);
                Reply(player, "Stopped " + stopped + " event(s).");
                return;
            }

            ShowHelp(player);
        }

        private void AddLocation(BasePlayer player, string locationName)
        {
            MonumentInfo monument = FindNearestMonument(player.transform.position);
            if (monument == null)
            {
                Reply(player, "No monument was found on this map.");
                return;
            }

            float distance = Vector3.Distance(player.transform.position, monument.transform.position);
            if (distance > 350f)
            {
                Reply(player, "The nearest monument origin is " + distance.ToString("0") +
                    "m away. Move closer before recording this location.");
                return;
            }

            Vector3 localPosition = monument.transform.InverseTransformPoint(player.transform.position);
            float localYaw = Mathf.DeltaAngle(
                monument.transform.eulerAngles.y,
                player.eyes.rotation.eulerAngles.y);

            EventLocation location = new EventLocation
            {
                Name = locationName,
                MonumentPrefab = monument.name,
                MonumentLabel = GetMonumentLabel(monument),
                LocalPosition = new SerializableVector3(localPosition),
                LocalYaw = localYaw,
                Enabled = true
            };

            _storedData.Locations[locationName] = location;
            SaveData();

            Reply(player, "Saved '" + locationName + "' at " + location.MonumentLabel +
                ". The crate will use your current position and facing direction.");
        }

        private MonumentInfo FindNearestMonument(Vector3 position)
        {
            if (TerrainMeta.Path == null || TerrainMeta.Path.Monuments == null)
                return null;

            return TerrainMeta.Path.Monuments
                .Where(monument => monument != null)
                .OrderBy(monument => Vector3.SqrMagnitude(monument.transform.position - position))
                .FirstOrDefault();
        }

        private string GetMonumentLabel(MonumentInfo monument)
        {
            if (monument.displayPhrase != null &&
                !string.IsNullOrEmpty(monument.displayPhrase.english))
            {
                return monument.displayPhrase.english;
            }

            return Path.GetFileNameWithoutExtension(monument.name).Replace('_', ' ');
        }

        private int StopEventsByName(string locationName)
        {
            List<string> keys = string.Equals(locationName, "all", StringComparison.OrdinalIgnoreCase)
                ? _activeEvents.Keys.ToList()
                : _activeEvents
                    .Where(pair => string.Equals(
                        pair.Value.LocationName,
                        locationName,
                        StringComparison.OrdinalIgnoreCase))
                    .Select(pair => pair.Key)
                    .ToList();

            foreach (string key in keys)
                StopEvent(key, false);

            return keys.Count;
        }

        private void ShowLocations(BasePlayer player)
        {
            if (_storedData.Locations.Count == 0)
            {
                Reply(player, "No event locations are saved yet.");
                return;
            }

            string locations = string.Join(
                "\n",
                _storedData.Locations.Values
                    .OrderBy(location => location.Name)
                    .Select(location => "- " + location.Name + " at " + location.MonumentLabel));

            Reply(player, "Saved event locations:\n" + locations);
        }

        private void ShowHelp(BasePlayer player)
        {
            Reply(player,
                "Hostile Takeover commands:\n" +
                "/takeover add <name> - record your position at the nearest monument\n" +
                "/takeover remove <name> - delete a recorded location\n" +
                "/takeover list - show recorded locations\n" +
                "/takeover nearby - show the nearest monument\n" +
                "/takeover start <name> - start an event now\n" +
                "/takeover stop <name|all> - clean up active events");
        }

        private bool IsAdmin(BasePlayer player)
        {
            return player.IsAdmin || permission.UserHasPermission(player.UserIDString, AdminPermission);
        }

        private void Reply(BasePlayer player, string message)
        {
            SendReply(player, "<color=#d6a448>[Hostile Takeover]</color> " + message);
        }
    }
}
