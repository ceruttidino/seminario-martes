using System.Collections;
using System.Collections.Generic;
using UnityEngine; // CAMBIADO: se sacó el using de Regex que no se usaba

public class RoomInstance : MonoBehaviour
{
    [Header("Spawn Points")]
    [SerializeField] private Transform defaultSpawnPoint;
    [SerializeField] private List<DoorSpawnPoint> doorSpawnPoints = new List<DoorSpawnPoint>();

    [Header("Doors")]
    [SerializeField] private List<RoomDoor> roomDoors = new List<RoomDoor>();

    [Header("Digging Spots (TESTEANDO)")]
    [SerializeField] private Transform[] diggingSpotLocations;
    [SerializeField] private GameObject diggingSpotPrefab;
    [SerializeField][Range(0f, 100f)] private float chanceToHaveDiggingSpots = 30f;
    private bool diggingSpotsGenerated = false;

    [Header("Enemies")] // CAMBIADO
    [Tooltip("Grupos de enemigos de esta room. Cada grupo: qué enemigo, cuántos y en qué spawn points.")]
    [SerializeField] private List<EnemySpawnGroup> enemyGroups = new List<EnemySpawnGroup>(); // NUEVO
    [Tooltip("Si hay más enemigos que spawn points, los que se repiten aparecen en un círculo de este radio alrededor del punto.")]
    [SerializeField] private float spawnSpread = 0.45f; // NUEVO
    [Tooltip("Opcional: capas sólidas (paredes, rocas). Si se asignan, los enemigos repartidos evitan aparecer encima de ellas.")]
    [SerializeField] private LayerMask spawnBlockingLayers; // NUEVO

    [Header("Enemies (Legacy: un solo tipo)")] // CAMBIADO: se mantiene para no romper las rooms viejas
    [Tooltip("Solo se usa si la lista 'Enemy Groups' de arriba está vacía.")]
    [SerializeField] private GameObject enemyPrefab;
    [SerializeField] private Transform[] enemySpawnPoints;

    [Header("Room Clear Reward")]
    [Tooltip("Si está asignada, reemplaza los valores locales de abajo.")]
    [SerializeField] private RoomRewardTable rewardTable;
    [SerializeField] private Transform rewardSpawnPoint;
    [SerializeField] private List<RoomReward> possibleRewards = new List<RoomReward>();
    [SerializeField][Range(0f, 100f)] private float chanceToSpawnReward = 40f;
    [Tooltip("Opcional: si el prefab elegido tiene UpgradePickup, se le asigna un buff random de esta lista.")]
    [SerializeField] private List<ObjectBuffSO> possibleRewardBuffs = new List<ObjectBuffSO>();

    private bool rewardSpawned = false;

    // valores efectivos (tabla compartida si está asignada, si no los locales de la room)
    private float RewardChance => rewardTable != null ? rewardTable.chanceToSpawnReward : chanceToSpawnReward;
    private List<RoomReward> Rewards => rewardTable != null ? rewardTable.rewards : possibleRewards;
    private List<ObjectBuffSO> RewardBuffs => rewardTable != null ? rewardTable.possibleBuffs : possibleRewardBuffs;

    private bool enemiesSpawned = false; // CAMBIADO: se sacó 'currentEnemies', que no se usaba
    private bool combatActive = false;
    private bool checkingCombatClear = false;
    private bool awaitingEnemySpawn = false;

    // NUEVO: un enemigo a spawnear (qué prefab y en qué posición exacta)
    private struct EnemySpawnEntry
    {
        public GameObject prefab;
        public Vector3 position;
    }

    private static readonly Collider2D[] spawnCheckBuffer = new Collider2D[1]; // NUEVO

    private Dictionary<DoorDirection, Transform> spawnPointLookup = new Dictionary<DoorDirection, Transform>();
    private Dictionary<DoorDirection, RoomDoor> doorLookup = new Dictionary<DoorDirection, RoomDoor>();

    public bool IsBossRoom =>
        currentNode != null && currentNode.information != null && currentNode.information.type == RoomType.Boss;

    public Transform DefaultSpawnPoint => defaultSpawnPoint;
    public bool IsInCombat => combatActive || awaitingEnemySpawn || HasLivingEnemies();

    // NUEVO: direcciones de las RoomDoor que tiene el prefab. RoomInformation las usa para
    // saber qué puertas tiene la room sin que haya que cargarlas a mano en el asset.
    public IEnumerable<DoorDirection> PrefabDoorDirections
    {
        get
        {
            if (roomDoors == null) yield break;

            foreach (RoomDoor door in roomDoors)
            {
                if (door != null)
                    yield return door.Direction;
            }
        }
    }

    // NUEVO: true si la room tiene enemigos configurados (grupos, legacy o enemigos puestos a mano en el prefab).
    // Lo usa DungeonFloorConfig para avisar si pusiste una room con enemigos en "Connector Rooms".
    public bool HasEnemySetup
    {
        get
        {
            if (enemyGroups != null)
            {
                foreach (EnemySpawnGroup group in enemyGroups)
                {
                    if (group != null && group.enemyPrefab != null && Mathf.Max(group.minCount, group.maxCount) > 0)
                        return true;
                }
            }

            if (enemyPrefab != null && enemySpawnPoints != null)
            {
                foreach (Transform point in enemySpawnPoints)
                    if (point != null) return true;
            }

            return GetComponentInChildren<EnemyHealth>(true) != null;
        }
    }

    private RoomNode currentNode;
    private DoorDirection? entryDirection;

    private void Awake()
    {
        BuildLookups();

        if (GetComponent<RoomPathGrid>() == null)
            gameObject.AddComponent<RoomPathGrid>();
    }

    // NUEVO: mantiene los grupos coherentes (máx >= mín) y les pone un título legible en el Inspector
    private void OnValidate()
    {
        if (enemyGroups == null) return;

        foreach (EnemySpawnGroup group in enemyGroups)
            group?.Validate();
    }

    private void BuildLookups()
    {
        foreach (DoorSpawnPoint point in doorSpawnPoints)
        {
            if (point != null && point.spawnPoint != null)
            {
                spawnPointLookup.Add(point.direction, point.spawnPoint);
            }
        }
        foreach (RoomDoor door in roomDoors)
        {
            if (door != null && !doorLookup.ContainsKey(door.Direction))
            {
                doorLookup.Add(door.Direction, door);
            }
        }
    }

    public Transform GetSpawnPointFromEntry(DoorDirection entryDirection)
    {
        if (spawnPointLookup.TryGetValue(entryDirection, out Transform spawn))
        {
            return spawn;
        }
        return defaultSpawnPoint;
    }

    public void ConfigureDoors(RoomNode node, DoorDirection? forcedDoor = null)
    {
        currentNode = node;
        if (forcedDoor.HasValue)
            entryDirection = forcedDoor;

        foreach (var pair in doorLookup)
        {
            DoorDirection direction = pair.Key;
            RoomDoor door = pair.Value;

            // Solo se muestra una puerta si hay una room vecina real. Forzar la de entrada sin vecino
            // era lo que dejaba puertas fantasma o escondía la de vuelta.
            bool shouldBeActive = node.HasNeighbor(direction);

            door.gameObject.SetActive(shouldBeActive);

            if (shouldBeActive)
            {
                door.Initialize(node, direction);

                RoomNode neighbor = node.GetNeighbor(direction);

                if (node.information.type == RoomType.Boss)
                {
                    door.SetDoorType(RoomType.Boss, neighbor != null ? neighbor : node);
                    door.SetLocked(true);
                }
                else if (neighbor != null)
                {
                    door.SetDoorType(neighbor.information.type, neighbor);
                }

                if (node.information.type == RoomType.Shop)
                {
                    door.SetLocked(false);
                }
                else if (node.isShopUnlocked)
                {
                    door.SetLocked(false);
                }
            }
        }

        if (combatActive || HasLivingEnemies())
        {
            combatActive = true;
            LockDoors(instant: true);
        }

        if (node.information != null && node.information.type == RoomType.Boss)
            EnsureBossExitDoor();

        // Los pozos son decoracion: si algo falla al crearlos se avisa en la consola pero NUNCA se corta la entrada a la room.
        try
        {
            GenerateDiggingSpots();
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    public bool AnyDoorAnimating()
    {
        foreach (RoomDoor door in roomDoors)
        {
            if (door != null && door.IsAnimating)
                return true;
        }

        return false;
    }

    public Vector3 GetDoorWorldPosition(DoorDirection direction)
    {
        if (doorLookup.TryGetValue(direction, out RoomDoor door) && door != null)
            return door.transform.position;

        switch (direction)
        {
            case DoorDirection.Up: return transform.position + Vector3.up * 4.6f;
            case DoorDirection.Down: return transform.position + Vector3.down * 4.6f;
            case DoorDirection.Left: return transform.position + Vector3.left * 8.4f;
            default: return transform.position + Vector3.right * 8.4f;
        }
    }

    public DoorDirection GetBossExitDirection()
    {
        if (entryDirection.HasValue)
            return entryDirection.Value.Opposite();

        if (currentNode != null)
        {
            foreach (var pair in doorLookup)
            {
                if (currentNode.HasNeighbor(pair.Key))
                    return pair.Key.Opposite();
            }
        }

        return DoorDirection.Up;
    }

    private void EnsureBossExitDoor()
    {
        BossBase boss = GetComponentInChildren<BossBase>(true);
        if (boss != null)
        {
            boss.EnsureExitDoor(GetBossExitDirection());
            return;
        }

        BossExitDoor existing = GetComponentInChildren<BossExitDoor>(true);
        if (existing == null)
        {
            GameObject go = new GameObject("BossExitDoor");
            go.transform.SetParent(transform, false);
            existing = go.AddComponent<BossExitDoor>();
        }

        existing.Place(GetDoorWorldPosition(GetBossExitDirection()), GetBossExitDirection(), transform.position);
        existing.SetOpenedImmediate();
    }

    private void GenerateDiggingSpots()
    {
        if (diggingSpotsGenerated) return;
        diggingSpotsGenerated = true;

        if (diggingSpotLocations == null || diggingSpotLocations.Length == 0 || diggingSpotPrefab == null)
            return;

        // Algunas rooms (ej: los pasillos verticales 8V) traen la lista con huecos vacios, sin Transform asignado. Antes, al
        // sortear uno de esos huecos, tiraba una excepcion que cortaba la entrada a la room (el jugador quedaba donde estaba,
        // sin pasar por su spawn). Ahora los huecos se ignoran.
        List<Transform> availableLocations = new List<Transform>();
        foreach (Transform location in diggingSpotLocations)
        {
            if (location != null)
                availableLocations.Add(location);
        }

        if (availableLocations.Count == 0)
            return;

        if (Random.value * 100f <= chanceToHaveDiggingSpots)
        {
            int maxPossibleSpawns = Mathf.Min(2, availableLocations.Count);
            int numToSpawn = Random.Range(1, maxPossibleSpawns + 1);

            for (int i = 0; i < numToSpawn; i++)
            {
                int index = Random.Range(0, availableLocations.Count);
                Transform spawnLoc = availableLocations[index];

                Instantiate(diggingSpotPrefab, spawnLoc.position, Quaternion.identity, transform);
                GameMetrics.DigSpotSpawned();

                availableLocations.RemoveAt(index);
            }
        }
    }

    public void SpawnEnemies()
    {
        if (enemiesSpawned) return;
        enemiesSpawned = true;

        foreach (EnemyHealth existing in GetComponentsInChildren<EnemyHealth>(true))
            RegisterEnemy(existing);

        // CAMBIADO: antes se chequeaba solo enemyPrefab + enemySpawnPoints.
        // Ahora se arma el plan completo (todos los grupos) y se decide con eso.
        List<EnemySpawnEntry> plan = BuildSpawnPlan();

        if (plan.Count == 0)
        {
            if (HasLivingEnemies())
            {
                combatActive = true;
                LockDoors();
            }
            return;
        }

        combatActive = true;
        awaitingEnemySpawn = true;
        LockDoors();
        StartCoroutine(SpawnEnemiesDelayed(plan)); // CAMBIADO: recibe el plan
    }

    // CAMBIADO: antes recorría enemySpawnPoints con un solo prefab. Ahora recibe el plan con todos los grupos.
    private IEnumerator SpawnEnemiesDelayed(List<EnemySpawnEntry> plan)
    {
        List<GameObject> heldExisting = new List<GameObject>();
        foreach (EnemyHealth existing in GetComponentsInChildren<EnemyHealth>(true))
        {
            if (existing == null || existing.GetComponent<BossBase>() != null)
                continue;

            EnemySummon.Hold(existing.gameObject);
            heldExisting.Add(existing.gameObject);
        }

        foreach (EnemySpawnEntry entry in plan) // CAMBIADO: humo en la posición exacta de cada enemigo
            EnemySummon.PlaySmoke(entry.position);

        float start = Time.time;
        while (Time.time - start < EnemySummon.Delay || AnyDoorAnimating())
            yield return null;

        foreach (GameObject held in heldExisting)
        {
            if (held != null)
                EnemySummon.Release(held);
        }

        foreach (EnemySpawnEntry entry in plan) // CAMBIADO: cada entrada tiene su propio prefab
        {
            GameObject enemyGO = Instantiate(entry.prefab, entry.position, Quaternion.identity, transform);
            RegisterEnemy(enemyGO);
        }

        PoisonousSnake.EnsureNonSnakeCompany(this);

        awaitingEnemySpawn = false;

        if (!HasLivingEnemies())
            EndCombat();
    }

    // NUEVO
    /// <summary>
    /// Arma la lista de enemigos a spawnear: recorre cada grupo, sortea su cantidad y le asigna posiciones.
    /// Si la lista de grupos está vacía, usa los campos legacy (un solo tipo en todos los puntos).
    /// </summary>
    private List<EnemySpawnEntry> BuildSpawnPlan()
    {
        List<EnemySpawnEntry> plan = new List<EnemySpawnEntry>();

        // Cuántas veces se usó cada punto (sirve para repartir sin encimar, incluso entre grupos que comparten puntos)
        Dictionary<Transform, int> pointUses = new Dictionary<Transform, int>();

        if (enemyGroups != null && enemyGroups.Count > 0)
        {
            foreach (EnemySpawnGroup group in enemyGroups)
            {
                if (group == null) continue;
                AddGroupToPlan(group.enemyPrefab, group.RollCount(), group.spawnPoints, group.randomizePoints, plan, pointUses);
            }
        }
        else if (enemyPrefab != null && enemySpawnPoints != null)
        {
            // Legacy: igual que antes, un enemigo por punto
            int legacyCount = 0;
            foreach (Transform p in enemySpawnPoints)
                if (p != null) legacyCount++;

            AddGroupToPlan(enemyPrefab, legacyCount, enemySpawnPoints, false, plan, pointUses);
        }

        return plan;
    }

    // NUEVO
    private void AddGroupToPlan(GameObject prefab, int count, Transform[] spawnPoints, bool randomize,
                                List<EnemySpawnEntry> plan, Dictionary<Transform, int> pointUses)
    {
        if (prefab == null || count <= 0) return;

        List<Transform> points = new List<Transform>();
        if (spawnPoints != null)
        {
            foreach (Transform p in spawnPoints)
                if (p != null) points.Add(p);
        }

        if (points.Count == 0)
        {
            Debug.LogWarning($"[RoomInstance] {name}: el grupo de '{prefab.name}' no tiene spawn points asignados.");
            return;
        }

        if (randomize)
        {
            for (int i = 0; i < points.Count; i++)
            {
                int r = Random.Range(i, points.Count);
                (points[i], points[r]) = (points[r], points[i]);
            }
        }

        // Primero los puntos que nadie usó todavía (de este u otro grupo), después los ya usados
        List<Transform> ordered = new List<Transform>(points.Count);
        foreach (Transform p in points)
            if (!pointUses.ContainsKey(p)) ordered.Add(p);
        foreach (Transform p in points)
            if (pointUses.ContainsKey(p)) ordered.Add(p);

        for (int i = 0; i < count; i++)
        {
            Transform point = ordered[i % ordered.Count];

            pointUses.TryGetValue(point, out int uses);
            pointUses[point] = uses + 1;

            plan.Add(new EnemySpawnEntry
            {
                prefab = prefab,
                position = GetSpreadPosition(point.position, uses)
            });
        }
    }

    // NUEVO
    /// <summary>
    /// El primer enemigo en un punto aparece justo encima. Los siguientes se reparten en un círculo
    /// alrededor (ángulo dorado: quedan parejos y no se enciman).
    /// </summary>
    private Vector3 GetSpreadPosition(Vector3 center, int useIndex)
    {
        if (useIndex == 0 || spawnSpread <= 0f)
            return center;

        const float goldenAngle = 137.5f;

        // Prueba algunas posiciones alrededor por si la primera cae sobre una pared/roca
        for (int attempt = 0; attempt < 6; attempt++)
        {
            float angle = (useIndex + attempt * 2) * goldenAngle * Mathf.Deg2Rad;
            Vector3 candidate = center + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * spawnSpread;

            if (IsSpawnSpotFree(candidate))
                return candidate;
        }

        return center;
    }

    // NUEVO
    private bool IsSpawnSpotFree(Vector3 position)
    {
        if (spawnBlockingLayers.value == 0)
            return true;

        ContactFilter2D filter = new ContactFilter2D();
        filter.SetLayerMask(spawnBlockingLayers);
        filter.useTriggers = false;

        return Physics2D.OverlapCircle(position, 0.2f, filter, spawnCheckBuffer) == 0;
    }

    public void SpawnEnemyWithSummon(GameObject prefab, Vector3 position)
    {
        if (prefab == null)
            return;

        combatActive = true;
        LockDoors();
        StartCoroutine(SpawnEnemyWithSummonRoutine(prefab, position));
    }

    private IEnumerator SpawnEnemyWithSummonRoutine(GameObject prefab, Vector3 position)
    {
        EnemySummon.PlaySmoke(position);
        yield return new WaitForSeconds(EnemySummon.Delay);

        GameObject enemy = Instantiate(prefab, position, Quaternion.identity, transform);
        RegisterSpawnedCombatEnemy(enemy);
    }

    public void RegisterEnemy(GameObject enemyGO)
    {
        if (enemyGO == null) return;

        foreach (EnemyHealth health in enemyGO.GetComponentsInChildren<EnemyHealth>(true))
            RegisterEnemy(health);
    }

    public void RegisterEnemy(EnemyHealth enemyHealth)
    {
        if (enemyHealth == null) return;

        enemyHealth.OnDeath -= HandleEnemyDeath;
        enemyHealth.OnDeath += HandleEnemyDeath;
    }

    public void RegisterSpawnedCombatEnemy(GameObject enemyGO)
    {
        RegisterEnemy(enemyGO);

        if (!HasLivingEnemies())
            return;

        combatActive = true;
        LockDoors();
    }

    public void InvalidatePathGrid()
    {
        RoomPathGrid grid = GetComponent<RoomPathGrid>();
        grid?.Invalidate();
        DungeonNavMesh.Instance?.Rebuild(this);
    }

    public void LockDoors()
    {
        LockDoors(false);
    }

    public void LockDoors(bool instant)
    {
        foreach (var door in roomDoors)
        {
            if (door == null) continue;

            if (instant)
                door.SetLocked(true);
            else
                door.PlayLockAnimation();
        }
    }

    public void UnlockDoorsInstant()
    {
        foreach (var door in roomDoors)
        {
            if (door == null) continue;

            if (currentNode != null &&
                currentNode.information.type != RoomType.Shop &&
                door.currentDoorType == RoomType.Shop)
            {
                continue;
            }

            door.SetLocked(false);
        }
    }

    public void UnlockDoorsAnimated()
    {
        if (awaitingEnemySpawn || HasLivingEnemies())
            return;

        bool playBranchUnlock = false;

        foreach (var door in roomDoors)
        {
            if (door == null) continue;

            if (currentNode != null &&
                currentNode.information.type != RoomType.Shop &&
                door.currentDoorType == RoomType.Shop)
            {
                continue;
            }

            if (door.IsLocked && door.UsesBranchUnlockSfx)
                playBranchUnlock = true;
        }

        if (playBranchUnlock)
            AudioManager.PlaySfx(GameSfx.DoorUnlock);

        foreach (var door in roomDoors)
        {
            if (door == null) continue;

            if (currentNode != null &&
                currentNode.information.type != RoomType.Shop &&
                door.currentDoorType == RoomType.Shop)
            {
                continue;
            }

            door.PlayUnlockAnimation();
        }
    }

    private void EndCombat()
    {
        if (awaitingEnemySpawn)
            return;

        ChallengeRoomController challenge = GetComponent<ChallengeRoomController>();
        if (challenge != null && challenge.HoldsDoorsLocked)
            return;

        if (HasLivingEnemies())
            return;

        combatActive = false;
        GameMetrics.RoomCleared();

        TrySpawnClearReward();

        UnlockDoorsAnimated();
    }

    public void HandleEnemyDeath()
    {
        if (checkingCombatClear) return;
        StartCoroutine(CheckCombatClearedNextFrame());
    }

    private IEnumerator CheckCombatClearedNextFrame()
    {
        checkingCombatClear = true;
        yield return null;
        yield return null;
        checkingCombatClear = false;

        if (!awaitingEnemySpawn && !HasLivingEnemies())
            EndCombat();
    }

    public bool HasLivingEnemies()
    {
        EnemyHealth[] healths = GetComponentsInChildren<EnemyHealth>(true);
        foreach (EnemyHealth health in healths)
        {
            if (health != null && !health.IsDead)
                return true;
        }

        if (GetComponentInChildren<RatBody>(true) != null)
            return true;

        return false;
    }

    private void TrySpawnClearReward()
    {
        if (rewardSpawned) return;
        rewardSpawned = true;

        if (currentNode != null && currentNode.information != null)
        {
            RoomType type = currentNode.information.type;
            if (type != RoomType.Normal && type != RoomType.Start)
                return;
        }

        if (Rewards == null || Rewards.Count == 0)
            return;

        if (Random.value * 100f > RewardChance)
            return;

        GameObject prefab = PickWeightedReward();
        if (prefab == null) return;

        Vector3 spawnPosition = FindClearRewardPosition(prefab);
        GameObject spawned = Instantiate(prefab, spawnPosition, Quaternion.identity, transform);
        GameMetrics.RewardSpawned(prefab.name);

        ConfigureRewardBuff(spawned);
    }

    private Vector3 FindClearRewardPosition(GameObject prefab)
    {
        Vector3 origin = rewardSpawnPoint != null ? rewardSpawnPoint.position : transform.position;
        origin.z = 0f;

        float radius = EstimateRewardRadius(prefab);
        if (IsDropSpotFree(origin, radius))
            return origin;

        const int directions = 12;
        for (int ring = 1; ring <= 12; ring++)
        {
            float dist = ring * 0.4f;
            for (int i = 0; i < directions; i++)
            {
                float angle = i * (360f / directions) * Mathf.Deg2Rad;
                Vector3 candidate = origin + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * dist;
                if (!IsInsideRewardArea(candidate))
                    continue;
                if (IsDropSpotFree(candidate, radius))
                    return candidate;
            }
        }

        if (DungeonNavMesh.SampleWalkable(origin, out Vector2 walkable, 3.5f)
            && IsInsideRewardArea(walkable)
            && IsDropSpotFree(walkable, radius))
            return walkable;

        return origin;
    }

    private bool IsInsideRewardArea(Vector3 position)
    {
        RoomBakedNavMesh baked = GetComponent<RoomBakedNavMesh>();
        Bounds area = baked != null
            ? baked.InteriorBounds
            : new Bounds(transform.position, new Vector3(14f, 6f, 1f));
        area.Expand(new Vector3(-0.35f, -0.35f, 0f));
        return area.Contains(new Vector3(position.x, position.y, area.center.z));
    }

    private bool IsDropSpotFree(Vector3 position, float radius)
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(position, radius);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i];
            if (hit == null || !hit.enabled || hit.isTrigger)
                continue;
            if (hit.GetComponent<LootPickup>() != null)
                continue;
            if (hit.GetComponent<UpgradePickup>() != null)
                continue;
            if (hit.GetComponent<PlayerHealth>() != null || hit.CompareTag("Player"))
                continue;
            if (hit.GetComponent<EnemyHealth>() != null)
                continue;
            if (hit.GetComponent<RoomDoor>() != null)
                continue;
            if (RoomNavMeshBuild.NameContains(hit.gameObject.name, "floor"))
                continue;
            return false;
        }

        if (DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady
            && !DungeonNavMesh.SampleWalkable(position, out _, radius + 0.15f))
            return false;

        return true;
    }

    private static float EstimateRewardRadius(GameObject prefab)
    {
        if (prefab == null)
            return 0.35f;

        if (prefab.GetComponent<BreakableTrash>() != null)
            return 0.45f;

        Collider2D col = prefab.GetComponent<Collider2D>();
        if (col != null)
        {
            Vector2 size = col.bounds.size;
            if (size.x < 0.05f && size.y < 0.05f && col is BoxCollider2D box)
                size = Vector2.Scale(box.size, prefab.transform.localScale);
            return Mathf.Clamp(Mathf.Max(size.x, size.y) * 0.5f, 0.28f, 0.6f);
        }

        return 0.35f;
    }

    private GameObject PickWeightedReward()
    {
        float totalWeight = 0f;

        foreach (RoomReward reward in Rewards)
        {
            if (reward == null || reward.prefab == null) continue;
            if (!IsRewardAvailable(reward.prefab)) continue;
            totalWeight += Mathf.Max(0f, reward.weight);
        }

        if (totalWeight <= 0f) return null;

        float roll = Random.Range(0f, totalWeight);

        foreach (RoomReward reward in Rewards)
        {
            if (reward == null || reward.prefab == null) continue;
            if (!IsRewardAvailable(reward.prefab)) continue;

            float weight = Mathf.Max(0f, reward.weight);
            if (weight <= 0f) continue;

            if (roll < weight)
                return reward.prefab;

            roll -= weight;
        }

        return null;
    }

    // Los items (mejoras) son unicos: si el reward es un pickup de mejora que el player ya tiene (o que ya esta
    // puesto en otra parte del nivel) no puede salir de nuevo.
    private static bool IsRewardAvailable(GameObject prefab)
    {
        if (prefab == null) return false;

        UpgradePickup pickup = prefab.GetComponent<UpgradePickup>();
        return pickup == null || pickup.IsAvailableToSpawn();
    }

    private void ConfigureRewardBuff(GameObject spawned)
    {
        if (spawned == null) return;

        UpgradePickup pickup = spawned.GetComponent<UpgradePickup>();
        if (pickup == null) return;

        if (RewardBuffs == null || RewardBuffs.Count == 0)
            return;

        ObjectBuffSO chosen = BuffPool.PickRandom(RewardBuffs);

        if (chosen == null)
        {
            Destroy(spawned);
            return;
        }

        pickup.SetUpgrade(chosen);

        if (chosen.icon != null)
        {
            SpriteRenderer sr = spawned.GetComponentInChildren<SpriteRenderer>();
            if (sr != null)
                sr.sprite = chosen.icon;
        }
    }

    // NUEVO: colores para distinguir los spawn points de cada grupo en la escena
    private static readonly Color[] GroupGizmoColors =
    {
        new Color(1f, 0.3f, 0.3f),   // rojo
        new Color(1f, 0.6f, 0.1f),   // naranja
        new Color(0.8f, 0.3f, 1f),   // violeta
        new Color(0.2f, 0.9f, 0.9f), // celeste
        new Color(1f, 0.9f, 0.2f),   // amarillo
        new Color(0.4f, 1f, 0.4f)    // verde claro
    };

    private void OnDrawGizmos()
    {
        if (defaultSpawnPoint != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawSphere(defaultSpawnPoint.position, 0.15f);
        }

        if (doorSpawnPoints != null)
        {
            Gizmos.color = Color.yellow;

            foreach (DoorSpawnPoint point in doorSpawnPoints)
            {
                if (point != null && point.spawnPoint != null)
                {
                    Gizmos.DrawSphere(point.spawnPoint.position, 0.12f);
                }
            }
        }

        // NUEVO: spawn points de enemigos, un color por grupo + círculo de reparto
        if (enemyGroups != null)
        {
            for (int g = 0; g < enemyGroups.Count; g++)
            {
                EnemySpawnGroup group = enemyGroups[g];
                if (group == null || group.spawnPoints == null) continue;

                Color c = GroupGizmoColors[g % GroupGizmoColors.Length];

                foreach (Transform p in group.spawnPoints)
                {
                    if (p == null) continue;

                    Gizmos.color = c;
                    Gizmos.DrawSphere(p.position, 0.14f);

                    if (spawnSpread > 0f)
                    {
                        Gizmos.color = new Color(c.r, c.g, c.b, 0.35f);
                        Gizmos.DrawWireSphere(p.position, spawnSpread);
                    }
                }
            }
        }

        if (diggingSpotLocations != null)
        {
            Gizmos.color = new Color(0.5f, 0.3f, 0.1f);

            foreach (Transform spot in diggingSpotLocations)
            {
                if (spot != null)
                {
                    Gizmos.DrawSphere(spot.position, 0.12f);
                }
            }
        }

        if (rewardSpawnPoint != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(rewardSpawnPoint.position, 0.25f);
        }
    }
}