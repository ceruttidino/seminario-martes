using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// un solo sistema de rooms.
// Todo lo que sale en cada nivel se define en los DungeonFloorConfig de la lista "Floors".
// Se sacaron: las listas generales de rooms (start, normales, shop, bosses, boss final, challenges, buff),
// el filtro por 'level', maxFloor y la referencia al componente DungeonProgression.
public class DungeonManager : MonoBehaviour
{
    public static DungeonManager Instance;

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private Transform roomParent;
    [SerializeField] private ScreenFader screenFader;

    [Header("Niveles")]
    [Tooltip("Un FloorConfig por nivel, en orden (elemento 0 = nivel 1). La cantidad de elementos define cuántos niveles tiene el juego.")]
    [SerializeField] private List<DungeonFloorConfig> floors = new List<DungeonFloorConfig>();

    [Header("Transition")]
    [SerializeField] private float transitionDelay = 0.5f;

    [Header("UI")]
    [SerializeField] private MinimapUI minimapUI;

    private readonly DungeonProgression progression = new DungeonProgression();

    private DungeonLayout dungeonLayout;
    private RoomNode currentNode;
    private RoomInstance currentRoomInstance;
    private bool isTransitioning;
    private int currentFloor = 1;
    private bool challengeSpawned;
    private bool buffRoomSpawned;
    private RoomInformation currentFloorBoss;
    private RoomNode restoreEncounterNode;
    private bool restoringRunEntry;
    private RunSaveData pendingContinue;
    private bool isBuildingFloor; // NUEVO: mientras se arma el piso no se revisa si quedó trabado (todavía no terminó)

    private DoorDirection? lastEntryDirection;

    // Bosses que ya salieron en esta partida: no se repiten en los niveles siguientes (si hay alternativa)
    private readonly List<RoomInformation> usedBosses = new List<RoomInformation>();

    public int CurrentFloor => currentFloor;
    public int MaxFloor => Mathf.Max(1, floors != null ? floors.Count : 0);
    public bool IsFinalFloor => currentFloor >= MaxFloor;
    public RoomInstance CurrentRoom => currentRoomInstance;

    public DungeonFloorConfig CurrentFloorConfig =>
        floors != null && currentFloor >= 1 && currentFloor <= floors.Count ? floors[currentFloor - 1] : null;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        pendingContinue = RunSaveSystem.ConsumePendingContinue();
        if (pendingContinue == null)
        {
            RunSaveSystem.EnableSaving();
            BuffPool.Reset();
            ChallengeRunState.Reset();
        }
        DungeonNavMesh.Ensure();
    }

    private void Start()
    {
        if (pendingContinue != null)
            RestorePlayerRunState(pendingContinue);

        InitializeDungeon();
    }

    private void InitializeDungeon()
    {
        BuildNewDungeon();

        if (minimapUI != null)
            minimapUI.Initialize(this);
    }

    // ---------------- GENERACIÓN DEL NIVEL ----------------

    private void BuildNewDungeon()
    {
        bool restoring = pendingContinue != null;
        if (restoring)
        {
            currentFloor = pendingContinue.currentFloor;
            usedBosses.Clear();
            foreach (string usedBossID in pendingContinue.usedBossIDs)
            {
                RoomInformation usedBoss = ResolveRoomInformation(usedBossID);
                if (usedBoss != null && !usedBosses.Contains(usedBoss))
                    usedBosses.Add(usedBoss);
            }

            challengeSpawned = pendingContinue.challengeSpawned;
            buffRoomSpawned = pendingContinue.buffRoomSpawned;
            ChallengeRunState.RestoreState(pendingContinue.completedChallenges);
        }
        else
        {
            challengeSpawned = false;
            buffRoomSpawned = false;
            ChallengeRunState.Reset();
        }

        DungeonFloorConfig config = CurrentFloorConfig;
        if (config == null)
        {
            Debug.LogError($"[DungeonManager] Falta el FloorConfig del nivel {currentFloor} en la lista 'Floors'.", this);
            return;
        }

        if (!config.Validate(out string problems))
            Debug.LogError($"[DungeonManager] '{config.name}' tiene problemas:\n{problems}", config);

        if (config.startRoom == null)
            return;

        if (restoring)
            progression.RestoreState(pendingContinue.progression);
        else
            progression.Configure(config.roomsBeforeShop, config.roomsBeforeBoss, config.shopRoom != null, config.extraRoomsAfterBoss);

        RoomInformation boss = restoring
            ? ResolveRoomInformation(pendingContinue.selectedBossRoomID)
            : PickBoss(config);
        if (restoring && boss == null)
        {
            Debug.LogError($"[DungeonManager] No se pudo recuperar el boss guardado '{pendingContinue.selectedBossRoomID}'.", this);
            return;
        }
        currentFloorBoss = boss;

        dungeonLayout = new DungeonLayout();
        dungeonLayout.Build(config.startRoom, config.normalRooms, config.shopRoom, boss, config.challengeRooms, config.buffRoom);

        // rooms conectoras (sin enemigos). Se sortea cuántas salen en este nivel, entre el mínimo y el máximo.
        int connectorTarget = restoring ? pendingContinue.layout.connectorTarget : config.RollConnectorCount();
        dungeonLayout.SetConnectorRooms(config.connectorRooms, connectorTarget, config.minConnectorRooms, config.ExpectedNormalRooms);

        if (restoring && !dungeonLayout.RestoreState(pendingContinue.layout, ResolveRoomInformation))
        {
            Debug.LogError("[DungeonManager] No se pudo reconstruir el mapa de la partida guardada.", this);
            return;
        }

        currentNode = restoring
            ? FindNode(pendingContinue.currentNodeID)
            : dungeonLayout.StartNode;
        if (currentNode == null)
        {
            Debug.LogError($"[DungeonManager] No se encontró la habitación guardada '{pendingContinue.currentNodeID}'.", this);
            return;
        }

        if (restoring && pendingContinue.hasEntryDirection &&
            !System.Enum.IsDefined(typeof(DoorDirection), pendingContinue.entryDirection))
        {
            Debug.LogError("[DungeonManager] La dirección de entrada de la partida guardada no es válida.", this);
            return;
        }

        foreach (RoomNode node in dungeonLayout.GetAllRooms())
            node.isCurrentRoom = false;
        currentNode.isCurrentRoom = true;

        isBuildingFloor = true; // NUEVO
        try
        {
            if (restoring)
            {
                lastEntryDirection = pendingContinue.hasEntryDirection
                    ? (DoorDirection?)(DoorDirection)pendingContinue.entryDirection
                    : null;
                restoreEncounterNode = pendingContinue.restartCurrentRoomEncounter ? currentNode : null;
                restoringRunEntry = true;
                EnterRoomSafely(currentNode, lastEntryDirection);
                restoringRunEntry = false;
                currentNode.spawnedInstance?.ConfigureDoors(currentNode);
            }
            else
            {
                RoomNode firstRoom = CreateFirstRoom(config.startRoom);
                EnterRoomSafely(currentNode, null);

                // La primera room ya deja colgadas Shop, Boss, Challenge y Buff si hay puerta libre.
                if (firstRoom != null)
                    GenerateConnections(firstRoom);
            }
        }
        finally
        {
            isBuildingFloor = false; // NUEVO
        }

        // NUEVO: por si el piso nace sin lugar para crecer (o una partida guardada quedó trabada antes de este arreglo)
        EnsureLevelCanContinue();

        if (currentNode.spawnedInstance != null)
            currentNode.spawnedInstance.ConfigureDoors(currentNode);

        SaveCurrentRun();
        pendingContinue = null;
    }

    private void RestorePlayerRunState(RunSaveData save)
    {
        UpgradeRegistry.ResetRun();

        PlayerUpgradeManager upgradeManager = player != null
            ? player.GetComponent<PlayerUpgradeManager>()
            : FindFirstObjectByType<PlayerUpgradeManager>();
        if (upgradeManager != null)
        {
            List<UpgradeSO> upgrades = new List<UpgradeSO>();
            UpgradeSO[] loadedUpgrades = Resources.FindObjectsOfTypeAll<UpgradeSO>();
            foreach (string upgradeID in save.collectedUpgradeIDs)
            {
                UpgradeSO match = null;
                foreach (UpgradeSO upgrade in loadedUpgrades)
                {
                    if (upgrade != null && upgrade.name == upgradeID)
                    {
                        match = upgrade;
                        break;
                    }
                }

                if (match == null)
                    Debug.LogWarning($"[DungeonManager] No se encontró la mejora guardada '{upgradeID}'.", this);
                else
                    upgrades.Add(match);
            }
            upgradeManager.RestoreForContinue(upgrades);
        }
        else if (save.collectedUpgradeIDs.Count > 0)
        {
            Debug.LogError("[DungeonManager] La partida tiene mejoras guardadas, pero no se encontró PlayerUpgradeManager.", this);
        }

        PlayerHealth health = player != null
            ? player.GetComponent<PlayerHealth>()
            : FindFirstObjectByType<PlayerHealth>();
        if (health != null)
            health.RestoreForContinue(save.health, save.maxHealth);
        else
            Debug.LogError("[DungeonManager] No se encontró PlayerHealth para restaurar la partida.", this);

        PlayerScrap scrap = player != null ? player.GetComponent<PlayerScrap>() : FindFirstObjectByType<PlayerScrap>();
        scrap?.RestoreForContinue(save.scrap);

        PlayerKeys keys = player != null ? player.GetComponent<PlayerKeys>() : FindFirstObjectByType<PlayerKeys>();
        keys?.RestoreForContinue(save.keys);

        PlayerPoisonStatus poison = player != null
            ? player.GetComponent<PlayerPoisonStatus>()
            : FindFirstObjectByType<PlayerPoisonStatus>();
        poison?.RestoreForContinue(save.poisoned, save.poisonRoomsSinceTick);
    }

    private RoomInformation ResolveRoomInformation(string roomID)
    {
        if (string.IsNullOrEmpty(roomID) || floors == null)
            return null;

        foreach (DungeonFloorConfig floor in floors)
        {
            if (floor == null) continue;

            RoomInformation found = MatchRoom(floor.startRoom, roomID);
            if (found != null) return found;
            found = MatchRoom(floor.shopRoom, roomID);
            if (found != null) return found;
            found = MatchRoom(floor.buffRoom, roomID);
            if (found != null) return found;

            found = MatchRoomList(floor.normalRooms, roomID);
            if (found != null) return found;
            found = MatchRoomList(floor.bossRooms, roomID);
            if (found != null) return found;
            found = MatchRoomList(floor.challengeRooms, roomID);
            if (found != null) return found;
            found = MatchRoomList(floor.connectorRooms, roomID);
            if (found != null) return found;
        }

        return null;
    }

    private static RoomInformation MatchRoom(RoomInformation room, string roomID)
    {
        return room != null && room.SaveID == roomID ? room : null;
    }

    private static RoomInformation MatchRoomList(List<RoomInformation> rooms, string roomID)
    {
        if (rooms == null) return null;
        foreach (RoomInformation room in rooms)
        {
            RoomInformation match = MatchRoom(room, roomID);
            if (match != null) return match;
        }
        return null;
    }

    private RoomNode FindNode(string nodeID)
    {
        if (dungeonLayout == null) return null;
        foreach (RoomNode node in dungeonLayout.GetAllRooms())
            if (node.uniqueNodeID == nodeID) return node;
        return null;
    }

    // la tiene y si no, cualquier otra puerta de la start room.
    private RoomNode CreateFirstRoom(RoomInformation startRoom)
    {
        List<DoorDirection> order = new List<DoorDirection> { DoorDirection.Up };
        foreach (DoorDirection door in startRoom.Doors)
        {
            if (!order.Contains(door))
                order.Add(door);
        }

        foreach (DoorDirection dir in order)
        {
            if (!startRoom.HasDoor(dir))
                continue;

            RoomNode node = dungeonLayout.CreateNextRoom(currentNode, dir, RoomType.Normal, out bool createdNew);
            if (node == null)
                continue;

            if (createdNew)
                progression.RegisterGeneratedRoom(RoomType.Normal);

            return node;
        }

        Debug.LogError($"[DungeonManager] No se pudo conectar ninguna room normal a la start room '{startRoom.ID}'. ¿Las rooms normales tienen la puerta opuesta?", this);
        return null;
    }

    // un solo método para elegir boss (antes había boss por defecto, pool y boss final aparte).
    private RoomInformation PickBoss(DungeonFloorConfig config)
    {
        List<RoomInformation> pool = new List<RoomInformation>();
        foreach (RoomInformation info in config.bossRooms)
        {
            if (info != null && info.prefab != null && !pool.Contains(info))
                pool.Add(info);
        }

        if (pool.Count == 0)
            return null;

        List<RoomInformation> available = pool.FindAll(info => !usedBosses.Contains(info));
        if (available.Count == 0)
            available = pool;

        RoomInformation chosen = available[Random.Range(0, available.Count)];
        if (!usedBosses.Contains(chosen))
            usedBosses.Add(chosen);

        return chosen;
    }

    // BuffPool no se resetea: los power-ups ya usados no vuelven a salir en el piso siguiente.
    public void StartNextFloor()
    {
        if (IsFinalFloor)
            return;

        if (isTransitioning)
            return;

        StartCoroutine(NextFloorRoutine());
    }

    private IEnumerator NextFloorRoutine()
    {
        isTransitioning = true;

        if (GamePause.IsPaused)
            GamePause.SetPaused(false);

        if (screenFader != null)
            yield return StartCoroutine(screenFader.FadeOutOver(0.9f));

        try
        {
            DestroyCurrentDungeon();
            UpgradeRegistry.ClearReservations();

            currentFloor++;
            GameMetrics.NotifyFloorStarted();

            BuildNewDungeon();

            if (minimapUI != null)
                minimapUI.Initialize(this);
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception, this);
        }

        if (screenFader != null)
        {
            yield return StartCoroutine(screenFader.HoldBlack(0.7f));
            yield return StartCoroutine(screenFader.FadeInOver(0.95f));
        }

        isTransitioning = false;
    }

    private void DestroyCurrentDungeon()
    {
        if (dungeonLayout == null)
            return;

        foreach (RoomNode node in dungeonLayout.GetAllRooms())
        {
            if (node.spawnedInstance != null)
                Destroy(node.spawnedInstance.gameObject);
        }

        currentRoomInstance = null;
        currentNode = null;
    }

    // ---------------- MOVERSE ENTRE ROOMS ----------------

    public void TryMoveToNextRoom(DoorDirection exitDirection)
    {
        if (isTransitioning || dungeonLayout == null)
            return;

        StartCoroutine(TransitionToRoomCoroutine(exitDirection));
    }

    private IEnumerator TransitionToRoomCoroutine(DoorDirection exitDirection)
    {
        isTransitioning = true;

        try
        {
            RoomType nextRoomType = progression.GetNextRoomType();

            bool alreadyLinked = currentNode != null && currentNode.HasNeighbor(exitDirection);
            RoomNode nextNode = TryCreateRoom(exitDirection, nextRoomType, out RoomType finalType);

            if (nextNode == null)
                yield break;

            // Solo se cuenta una room la primera vez que se crea. Volver por la misma puerta
            // no tiene que adelantar la Shop/Boss.
            if (!alreadyLinked)
                progression.RegisterGeneratedRoom(finalType);

            if (screenFader != null)
                yield return StartCoroutine(screenFader.FadeOut());

            DoorDirection entryDirection = DungeonLayout.GetOppositeDirection(exitDirection);

            if (currentRoomInstance != null)
                currentRoomInstance.gameObject.SetActive(false);

            yield return new WaitForSecondsRealtime(transitionDelay);

            RoomNode previousNode = currentNode;

            if (previousNode != null)
                previousNode.isCurrentRoom = false;

            currentNode = nextNode;
            currentNode.isCurrentRoom = true;

            EnterRoomSafely(currentNode, entryDirection);

            if (previousNode != null && previousNode.spawnedInstance != null)
                previousNode.spawnedInstance.ConfigureDoors(previousNode);

            RefreshMinimap();
            SaveCurrentRun(showFeedback: true);

            if (screenFader != null)
                yield return StartCoroutine(screenFader.FadeIn());
        }
        finally
        {
            isTransitioning = false;
        }
    }

    /// <summary>
    /// Solo crea/usa la room que está DETRÁS de la puerta cruzada. Nunca se cambia de dirección:
    /// eso era lo que dejaba al jugador en el medio sin la puerta de vuelta.
    /// </summary>
    private RoomNode TryCreateRoom(DoorDirection exitDirection, RoomType requestedType, out RoomType finalType)
    {
        finalType = requestedType;

        RoomNode node = dungeonLayout.CreateNextRoom(currentNode, exitDirection, requestedType);
        if (node != null)
            return node;

        if (requestedType != RoomType.Normal)
        {
            node = dungeonLayout.CreateNextRoom(currentNode, exitDirection, RoomType.Normal);
            if (node != null)
            {
                finalType = RoomType.Normal;
                return node;
            }
        }

        return null;
    }

    private void EnterRoomSafely(RoomNode node, DoorDirection? entryDirection)
    {
        try
        {
            EnterRoom(node, entryDirection);
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void EnterRoom(RoomNode node, DoorDirection? entryDirection)
    {
        if (node == null || node.information == null || node.information.prefab == null)
            return;

        lastEntryDirection = entryDirection;

        if (node.spawnedInstance == null)
        {
            node.spawnedInstance = Instantiate(node.information.prefab, Vector3.zero, Quaternion.identity, roomParent);
            node.spawnedInstance.ConfigureDoors(node, entryDirection);
        }
        else
        {
            node.spawnedInstance.gameObject.SetActive(true);
        }

        currentRoomInstance = node.spawnedInstance;
        bool restoringCurrentEncounter = node == restoreEncounterNode;
        bool restoringSavedRoom = restoringRunEntry && node == currentNode;

        MovePlayerToCorrectSpawn(entryDirection);

        PlayerHealth playerHealth = player != null ? player.GetComponent<PlayerHealth>() : null;
        if (playerHealth == null)
            playerHealth = FindFirstObjectByType<PlayerHealth>();
        if (!restoringSavedRoom)
            playerHealth?.GetComponent<PlayerPoisonStatus>()?.NotifyRoomEntered();

        bool firstVisit = !node.hasBeenVisited || restoringCurrentEncounter;

        if (firstVisit)
        {
            if (node.information.type != RoomType.Challenge)
                currentRoomInstance.SpawnEnemies();

            if (node.information.type == RoomType.Boss)
                currentRoomInstance.LockDoors();

            if (node.information.type == RoomType.Shop)
                currentRoomInstance.UnlockDoorsInstant();

            if (node.information.type == RoomType.Challenge)
            {
                ChallengeRoomController challengeController = currentRoomInstance.GetComponent<ChallengeRoomController>();
                if (challengeController != null)
                    challengeController.Prepare();

                ChallengeRoomBase challenge = currentRoomInstance.GetComponentInChildren<ChallengeRoomBase>();
                if (challenge != null)
                    challenge.Prepare();
            }

            node.hasBeenVisited = true;

            if (node.uniqueNodeID != "Start" && !restoringCurrentEncounter)
                GenerateConnections(node);
        }
        else
        {
            currentRoomInstance.UnlockDoorsInstant();
        }

        // NUEVO: si ya no queda ninguna room sin visitar desde la que el nivel pueda crecer y el boss
        // todavía no salió, se fuerza ahora (antes el jugador quedaba con la Shop cerrada como única salida).
        EnsureLevelCanContinue();

        AudioManager.PlayMusicForRoom(node.information.type, currentRoomInstance);

        if (currentRoomInstance != null && currentRoomInstance.IsInCombat)
            TabMenuUI.CloseCurrent();

        DungeonNavMesh.Ensure().RequestBake(currentRoomInstance);
        GameMetrics.RoomEntered(node, currentRoomInstance != null && currentRoomInstance.IsInCombat);

        if (restoringCurrentEncounter)
            restoreEncounterNode = null;
    }

    private void MovePlayerToCorrectSpawn(DoorDirection? entryDirection)
    {
        if (player == null || currentRoomInstance == null)
            return;

        Transform spawnPoint = entryDirection.HasValue
            ? currentRoomInstance.GetSpawnPointFromEntry(entryDirection.Value)
            : currentRoomInstance.DefaultSpawnPoint;

        if (spawnPoint != null)
        {
            player.position = spawnPoint.position;
            player.GetComponent<PlayerWalkableClamp>()?.ResetTo(spawnPoint.position);
            Physics2D.SyncTransforms();
        }
    }

    private void RefreshMinimap()
    {
        if (minimapUI == null)
            return;

        minimapUI.BuildMap();
        minimapUI.RefreshMap();
    }

    // ---------------- CONEXIONES Y ROOMS OBLIGATORIAS ----------------

    private void GenerateConnections(RoomNode node)
    {
        if (IsDeadEnd(node))
            return;

        int maxNewRooms = Random.Range(1, 3);
        int created = 0;

        dungeonLayout.SetPreferSpareDoors(MissingEssentialRoom());

        foreach (DoorDirection dir in ShuffledDirections())
        {
            if (created >= maxNewRooms)
                break;

            if (node.HasNeighbor(dir) || !node.information.HasDoor(dir))
                continue;

            RoomType type = progression.GetNextRoomType();

            // si el nivel ya llegó a su tope, no se crean más rooms normales (esa puerta queda cerrada)
            if (type == RoomType.Normal && !progression.CanCreateNormalRoom)
                continue;

            RoomNode newNode = dungeonLayout.CreateNextRoom(node, dir, type, out bool createdNew);

            if (newNode == null && progression.CanCreateNormalRoom)
                newNode = dungeonLayout.CreateNextRoom(node, dir, RoomType.Normal, out createdNew);

            if (newNode != null && createdNew)
            {
                progression.RegisterGeneratedRoom(newNode.information.type);
                created++;
            }
        }

        dungeonLayout.SetPreferSpareDoors(false);
        EnsureEssentialRooms();
    }

    private bool MissingEssentialRoom()
    {
        DungeonFloorConfig config = CurrentFloorConfig;

        bool shopMissing = !progression.HasSpawnedShop();
        bool bossMissing = !progression.HasSpawnedBoss();
        bool challengeMissing = HasPendingChallenges() && !challengeSpawned;
        bool buffMissing = config != null && config.buffRoom != null && !buffRoomSpawned;
        bool connectorMissing = dungeonLayout != null && dungeonLayout.ConnectorsBelowMinimum;

        return shopMissing || bossMissing || challengeMissing || buffMissing || connectorMissing;
    }

    /// <summary>
    /// Shop, Boss, Challenge y Buff Room (las que tenga el nivel) tienen que existir. Se cuelgan de una
    /// puerta libre (la del prefab, nunca una inventada) y se reintenta en cada room nueva hasta que entren.
    /// </summary>
    private void EnsureEssentialRooms()
    {
        if (!buffRoomSpawned)
            TryForceBuffRoom();

        if (!progression.HasSpawnedShop())
            TryAttachEssential(RoomType.Shop, farthestFirst: true);

        if (!challengeSpawned)
            TryForceChallengeRoom();

        // si el nivel ya llegó a su largo (toca el boss) y todavía no salió el mínimo de conectoras, se fuerzan.
        // Antes de eso no se fuerzan: así salen repartidas por el nivel y no todas pegadas al principio.
        if (dungeonLayout.ConnectorsBelowMinimum && (progression.IsBossDue || progression.HasSpawnedBoss()))
            TryForceConnectorRooms();

        if (progression.IsBossDue)
            TryAttachEssential(RoomType.Boss, farthestFirst: true);
    }

    private bool TryForceBuffRoom()
    {
        DungeonFloorConfig config = CurrentFloorConfig;
        if (buffRoomSpawned || config == null || config.buffRoom == null)
            return false;

        foreach (RoomNode host in HostsForEssentials(farthestFirst: false))
        {
            foreach (DoorDirection dir in ShuffledDirections())
            {
                if (host.HasNeighbor(dir))
                    continue;

                RoomNode buffNode = dungeonLayout.CreateBuffRoom(host, dir, out bool createdNew);
                if (!createdNew || buffNode == null)
                    continue;

                buffRoomSpawned = true;
                progression.RegisterGeneratedRoom(RoomType.Normal);
                RefreshDoors(host);
                return true;
            }
        }

        return false;
    }

    // cuelga conectoras de puertas libres hasta llegar al mínimo del nivel
    private void TryForceConnectorRooms()
    {
        foreach (RoomNode host in HostsForEssentials(farthestFirst: false))
        {
            foreach (DoorDirection dir in ShuffledDirections())
            {
                if (!dungeonLayout.ConnectorsBelowMinimum)
                    return;

                if (host.HasNeighbor(dir))
                    continue;

                RoomNode connectorNode = dungeonLayout.CreateConnectorRoom(host, dir, out bool createdNew);
                if (!createdNew || connectorNode == null)
                    continue;

                progression.RegisterGeneratedRoom(RoomType.Normal);
                RefreshDoors(host);
            }
        }

        if (dungeonLayout.ConnectorsBelowMinimum)
            Debug.LogWarning($"[DungeonManager] No hubo lugar para todas las rooms conectoras mínimas " +
                             $"({dungeonLayout.ConnectorsGenerated} salieron). Se reintenta en la próxima room nueva.", this);
    }

    private bool TryAttachEssential(RoomType type, bool farthestFirst)
    {
        foreach (RoomNode host in HostsForEssentials(farthestFirst))
        {
            foreach (DoorDirection dir in ShuffledDirections())
            {
                if (host.HasNeighbor(dir))
                    continue;

                RoomNode createdNode = dungeonLayout.CreateNextRoom(host, dir, type, out bool createdNew);
                if (!createdNew || createdNode == null || createdNode.information == null || createdNode.information.type != type)
                    continue;

                progression.RegisterGeneratedRoom(type);
                RefreshDoors(host);
                return true;
            }
        }

        return false;
    }

    private bool TryForceChallengeRoom()
    {
        if (!HasPendingChallenges() || challengeSpawned)
            return false;

        List<RoomNode> candidates = new List<RoomNode>();
        foreach (RoomNode node in dungeonLayout.GetAllRooms())
        {
            if (node == null || node.information == null || node.uniqueNodeID == "Start")
                continue;

            if (node.information.type == RoomType.Normal)
                candidates.Add(node);
        }

        Shuffle(candidates);

        foreach (RoomNode node in candidates)
        {
            foreach (DoorDirection dir in ShuffledDirections())
            {
                if (node.HasNeighbor(dir))
                    continue;

                RoomNode challengeNode = dungeonLayout.CreateNextRoom(node, dir, RoomType.Challenge, out bool createdNew);
                if (createdNew && challengeNode != null && challengeNode.information.type == RoomType.Challenge)
                {
                    challengeSpawned = true;
                    RefreshDoors(node);
                    return true;
                }
            }
        }

        return false;
    }

    private bool HasPendingChallenges()
    {
        DungeonFloorConfig config = CurrentFloorConfig;
        if (config == null || config.challengeRooms == null)
            return false;

        foreach (RoomInformation info in config.challengeRooms)
        {
            if (info == null || info.prefab == null)
                continue;

            if (!ChallengeRunState.WasCompleted(info.challengeId))
                return true;
        }

        return false;
    }

    private List<RoomNode> HostsForEssentials(bool farthestFirst)
    {
        List<RoomNode> hosts = new List<RoomNode>();

        foreach (RoomNode node in dungeonLayout.GetAllRooms())
        {
            if (node != null && node.information != null && !IsDeadEnd(node))
                hosts.Add(node);
        }

        if (farthestFirst)
            hosts.Sort((a, b) => b.gridPosition.sqrMagnitude.CompareTo(a.gridPosition.sqrMagnitude));
        else
            Shuffle(hosts);

        return hosts;
    }

    // ---------------- ANTI-TRABA (NUEVO) ----------------

    /// <summary>
    /// El boss espera a que se generen 'Rooms Before Boss' rooms normales después de la Shop, y las rooms nuevas solo
    /// nacen al entrar por primera vez a una room con puertas libres. Si las últimas rooms no tienen puertas libres
    /// (pasillos, puertas que dan contra otras rooms), el nivel deja de crecer, la cuenta nunca llega y el boss no sale:
    /// el jugador queda con la Shop (callejón sin salida) como única puerta. Acá se detecta eso y se fuerza el boss.
    /// </summary>
    private void EnsureLevelCanContinue()
    {
        if (isBuildingFloor || dungeonLayout == null || progression.HasSpawnedBoss())
            return;

        if (LevelCanStillGrow())
            return;

        DungeonFloorConfig config = CurrentFloorConfig;
        string floorName = config != null ? config.floorName : $"Nivel {currentFloor}";
        Debug.LogWarning($"[DungeonManager] {floorName}: el nivel ya no puede crecer y el boss no salió. " +
                         "Se fuerza el boss ahora para que no quede trabado.", this);

        // Primero se intenta la Shop (si falta); si no entra, ForceBossDue la saltea.
        if (!progression.HasSpawnedShop())
            TryAttachEssential(RoomType.Shop, farthestFirst: true);

        progression.ForceBossDue();

        if (TryAttachEssential(RoomType.Boss, farthestFirst: true))
        {
            RefreshMinimap();
            return;
        }

        Debug.LogError($"[DungeonManager] {floorName}: no hay NINGUNA puerta libre donde colgar el boss. " +
                       "Revisá que la Boss Room tenga puertas en los 4 lados y que haya rooms normales con 3 o 4 puertas.", this);
    }

    /// <summary>
    /// True si queda alguna room sin visitar (que no sea Shop/Boss/Challenge) con una puerta libre hacia un lugar vacío:
    /// al entrar ahí se van a poder crear rooms nuevas. Las rooms ya visitadas no generan más.
    /// </summary>
    private bool LevelCanStillGrow()
    {
        foreach (RoomNode node in dungeonLayout.GetAllRooms())
        {
            if (node == null || node.information == null)
                continue;

            if (node.hasBeenVisited || node.isSealed || IsDeadEnd(node))
                continue;

            if (dungeonLayout.HasFreeDoorSpot(node))
                return true;
        }

        return false;
    }

    // ---------------- HELPERS ----------------

    private static bool IsDeadEnd(RoomNode node)
    {
        RoomType type = node.information.type;
        return type == RoomType.Shop || type == RoomType.Boss || type == RoomType.Challenge;
    }

    private static void RefreshDoors(RoomNode node)
    {
        if (node != null && node.spawnedInstance != null)
            node.spawnedInstance.ConfigureDoors(node);
    }

    private static List<DoorDirection> ShuffledDirections()
    {
        List<DoorDirection> directions = new List<DoorDirection>
        {
            DoorDirection.Up,
            DoorDirection.Down,
            DoorDirection.Left,
            DoorDirection.Right
        };

        Shuffle(directions);
        return directions;
    }

    private static void Shuffle<T>(List<T> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            int swap = Random.Range(i, list.Count);
            (list[i], list[swap]) = (list[swap], list[i]);
        }
    }

    // ---------------- EXPULSAR (challenge "Steal the Item") ----------------

    public void ExpelFromCurrentRoom(bool sealRoom = true)
    {
        if (isTransitioning || currentNode == null)
            return;

        DoorDirection? exit = null;

        if (lastEntryDirection.HasValue && currentNode.HasNeighbor(lastEntryDirection.Value))
            exit = lastEntryDirection;

        if (!exit.HasValue)
        {
            foreach (DoorDirection dir in System.Enum.GetValues(typeof(DoorDirection)))
            {
                if (currentNode.HasNeighbor(dir))
                {
                    exit = dir;
                    break;
                }
            }
        }

        if (!exit.HasValue)
            return;

        StartCoroutine(ExpelRoutine(exit.Value, sealRoom));
    }

    private IEnumerator ExpelRoutine(DoorDirection exitDirection, bool sealRoom)
    {
        isTransitioning = true;

        try
        {
            RoomNode targetNode = currentNode.GetNeighbor(exitDirection);
            if (targetNode == null)
                yield break;

            if (screenFader != null)
                yield return StartCoroutine(screenFader.FadeOut());

            DoorDirection entryDirection = DungeonLayout.GetOppositeDirection(exitDirection);

            if (currentRoomInstance != null)
                currentRoomInstance.gameObject.SetActive(false);

            yield return new WaitForSecondsRealtime(transitionDelay);

            RoomNode previousNode = currentNode;
            previousNode.isCurrentRoom = false;

            if (sealRoom)
                previousNode.isSealed = true;

            currentNode = targetNode;
            currentNode.isCurrentRoom = true;

            EnterRoomSafely(currentNode, entryDirection);
            RefreshDoors(currentNode);
            RefreshMinimap();
            SaveCurrentRun(showFeedback: true);

            if (screenFader != null)
                yield return StartCoroutine(screenFader.FadeIn());
        }
        finally
        {
            isTransitioning = false;
        }
    }

    public List<RoomNode> GetAllRooms()
    {
        if (dungeonLayout == null)
            return new List<RoomNode>();

        return dungeonLayout.GetAllRooms();
    }

    public bool SaveCurrentRun(bool showFeedback = false)
    {
        if (dungeonLayout == null || currentNode == null || currentNode.information == null ||
            currentRoomInstance == null || currentNode.spawnedInstance != currentRoomInstance)
            return false;

        PlayerHealth health = player != null
            ? player.GetComponent<PlayerHealth>()
            : FindFirstObjectByType<PlayerHealth>();
        if (health == null)
        {
            Debug.LogError("[DungeonManager] No se encontró PlayerHealth para guardar la partida.", this);
            return false;
        }

        PlayerScrap scrap = player != null ? player.GetComponent<PlayerScrap>() : FindFirstObjectByType<PlayerScrap>();
        PlayerKeys keys = player != null ? player.GetComponent<PlayerKeys>() : FindFirstObjectByType<PlayerKeys>();
        PlayerPoisonStatus poison = player != null
            ? player.GetComponent<PlayerPoisonStatus>()
            : FindFirstObjectByType<PlayerPoisonStatus>();
        PlayerUpgradeManager upgrades = player != null
            ? player.GetComponent<PlayerUpgradeManager>()
            : FindFirstObjectByType<PlayerUpgradeManager>();

        RunSaveData save = new RunSaveData
        {
            currentFloor = currentFloor,
            currentNodeID = currentNode.uniqueNodeID,
            hasEntryDirection = lastEntryDirection.HasValue,
            entryDirection = lastEntryDirection.HasValue ? (int)lastEntryDirection.Value : 0,
            selectedBossRoomID = currentFloorBoss != null ? currentFloorBoss.SaveID : string.Empty,
            challengeSpawned = challengeSpawned,
            buffRoomSpawned = buffRoomSpawned,
            restartCurrentRoomEncounter = currentRoomInstance.IsInCombat,
            health = health.CurrentHealth,
            maxHealth = health.MaxHealth,
            scrap = scrap != null ? scrap.CurrentScrap : 0,
            keys = keys != null ? keys.CurrentKeys : 0,
            poisoned = poison != null && poison.IsPoisoned,
            poisonRoomsSinceTick = poison != null ? poison.RoomsSinceTick : 0,
            progression = progression.CaptureState(),
            layout = dungeonLayout.CaptureState(),
            usedBossIDs = new List<string>(),
            completedChallenges = ChallengeRunState.CaptureState(),
            collectedUpgradeIDs = new List<string>()
        };

        foreach (RoomInformation usedBoss in usedBosses)
            if (usedBoss != null) save.usedBossIDs.Add(usedBoss.SaveID);

        if (upgrades != null)
        {
            foreach (UpgradeSO upgrade in upgrades.GetCollectedUpgrades())
                if (upgrade != null) save.collectedUpgradeIDs.Add(upgrade.name);
        }

        bool saved = RunSaveSystem.Save(save);
        if (saved && showFeedback && TabMenuUI.Instance != null)
            TabMenuUI.Instance.ShowPickup(null, "Game saved");

        return saved;
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused)
            SaveCurrentRun();
    }

    private void OnApplicationQuit()
    {
        SaveCurrentRun();
    }
}
