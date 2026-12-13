using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ChallengeRoomController : MonoBehaviour
{
    [Header("Waves")]
    [SerializeField] private int waveCount = 3;
    [SerializeField] private float delayBetweenWaves = 1.75f;
    [SerializeField] private float enemySpeedMultiplier = 0.6f;
    [SerializeField] private List<GameObject> waveEnemyPrefabs = new List<GameObject>();

    [Header("Rewards")]
    [SerializeField] private List<ObjectBuffSO> possibleBuffs = new List<ObjectBuffSO>();
    [SerializeField] private GameObject buffPickupPrefab;
    [SerializeField] private GameObject heartPickupPrefab;
    [SerializeField] private LootItem heartLoot;
    [SerializeField] [Range(0f, 100f)] private float heartDropChance = 30f;
    [SerializeField] private float lootSideDistance = 2.4f;

    private RoomInstance roomInstance;
    private Supercontainer container;
    private readonly List<GameObject> livingEnemies = new List<GameObject>();
    private readonly List<GameObject> allowedEnemyPrefabs = new List<GameObject>();

    private bool challengeStarted;
    private bool challengeFinished;
    private bool challengeStarting;
    private int pendingWaveSpawns;
    private int waveReached;

    public bool HoldsDoorsLocked => (challengeStarted || challengeStarting) && !challengeFinished;

    private void Awake()
    {
        roomInstance = GetComponent<RoomInstance>();
        if (roomInstance == null)
            roomInstance = GetComponentInParent<RoomInstance>();

        container = GetComponentInChildren<Supercontainer>(true);
    }

    public void Prepare()
    {
        if (challengeFinished)
            return;

        if (ChallengeRunState.WasCompleted(ChallengeRunState.Supercontainer))
        {
            roomInstance?.UnlockDoorsInstant();
            return;
        }

        container?.PrepareForChallenge();
    }

    public void StartChallenge()
    {
        if (challengeStarted || challengeFinished || challengeStarting)
            return;

        if (ChallengeRunState.WasCompleted(ChallengeRunState.Supercontainer))
        {
            roomInstance?.UnlockDoorsInstant();
            return;
        }

        challengeStarting = true;
        roomInstance?.LockDoors();
        TabMenuUI.CloseCurrent();
        StartCoroutine(StartChallengeAfterIntro());
    }

    private IEnumerator StartChallengeAfterIntro()
    {
        yield return ChallengeIntroOverlay.Play(this);

        if (challengeFinished)
        {
            challengeStarting = false;
            yield break;
        }

        challengeStarted = true;
        challengeStarting = false;
        GameMetrics.ChallengeStarted("supercontainer");
        BuildAllowedPrefabs();

        if (container != null)
        {
            container.Destroyed += FailChallenge;
            container.BeginDefense();
        }

        StartCoroutine(RunWaves());
    }

    public void CompleteChallenge()
    {
        if (!challengeStarted || challengeFinished)
            return;

        Finish(won: true);
    }

    public bool IsCompleted()
    {
        return challengeFinished;
    }

    private void BuildAllowedPrefabs()
    {
        allowedEnemyPrefabs.Clear();

        foreach (GameObject prefab in waveEnemyPrefabs)
        {
            if (prefab == null) continue;
            if (prefab.GetComponent<ExplosiveHedgehog>() != null) continue;
            allowedEnemyPrefabs.Add(prefab);
        }
    }

    private IEnumerator RunWaves()
    {
        for (int wave = 0; wave < waveCount; wave++)
        {
            if (challengeFinished)
                yield break;

            waveReached = wave + 1;
            yield return SpawnWave();

            while (!challengeFinished && HasLivingEnemies())
                yield return null;

            if (challengeFinished)
                yield break;

            if (wave < waveCount - 1)
                yield return new WaitForSeconds(delayBetweenWaves);
        }

        if (!challengeFinished)
            Finish(won: true);
    }

    private static int EnemiesPerWaveForFloor()
    {
        int floor = DungeonManager.Instance != null ? DungeonManager.Instance.CurrentFloor : 1;
        if (floor <= 1) return 2;
        if (floor == 2) return 3;
        return 4;
    }

    private IEnumerator SpawnWave()
    {
        if (allowedEnemyPrefabs.Count == 0 || container == null)
            yield break;

        Transform parent = roomInstance != null ? roomInstance.transform : transform;
        int count = EnemiesPerWaveForFloor();
        Vector3[] spawnPositions = GetInsideSpawnPositions(count);

        pendingWaveSpawns = count;
        for (int i = 0; i < count; i++)
            EnemySummon.PlaySmoke(spawnPositions[i]);

        yield return new WaitForSeconds(EnemySummon.Delay);

        for (int i = 0; i < count; i++)
        {
            if (challengeFinished)
            {
                pendingWaveSpawns = 0;
                yield break;
            }

            GameObject prefab = allowedEnemyPrefabs[Random.Range(0, allowedEnemyPrefabs.Count)];
            Vector3 spawnPos = spawnPositions[i];
            GameObject enemy = Instantiate(prefab, spawnPos, Quaternion.identity, parent);

            bool huntContainer = Random.value < 0.5f;
            if (huntContainer)
            {
                ChallengeContainerHunter hunter = enemy.GetComponent<ChallengeContainerHunter>();
                if (hunter == null)
                    hunter = enemy.AddComponent<ChallengeContainerHunter>();

                hunter.Setup(container, enemySpeedMultiplier);
            }

            livingEnemies.Add(enemy);

            EnemyHealth health = enemy.GetComponent<EnemyHealth>();
            if (health != null)
                health.OnDeath += OnEnemyDied;

            pendingWaveSpawns--;
        }

        pendingWaveSpawns = 0;
        PoisonousSnake.EnsureNonSnakeCompany(roomInstance);
    }

    private Vector3[] GetInsideSpawnPositions(int count)
    {
        Vector3 center = container.transform.position;
        List<Vector3> anchors = new List<Vector3>();

        if (roomInstance != null)
        {
            AddInsetSpawn(anchors, roomInstance.GetSpawnPointFromEntry(DoorDirection.Up), center);
            AddInsetSpawn(anchors, roomInstance.GetSpawnPointFromEntry(DoorDirection.Down), center);
            AddInsetSpawn(anchors, roomInstance.GetSpawnPointFromEntry(DoorDirection.Left), center);
            AddInsetSpawn(anchors, roomInstance.GetSpawnPointFromEntry(DoorDirection.Right), center);
        }

        if (anchors.Count == 0)
        {
            anchors.Add(center + Vector3.up * 2.2f);
            anchors.Add(center + Vector3.down * 2.2f);
            anchors.Add(center + Vector3.left * 5f);
            anchors.Add(center + Vector3.right * 5f);
        }

        Vector3[] positions = new Vector3[count];
        int start = Random.Range(0, anchors.Count);

        for (int i = 0; i < count; i++)
            positions[i] = PullInsideIfBlocked(anchors[(start + i) % anchors.Count], center, ignoreContainer: true);

        return positions;
    }

    private static void AddInsetSpawn(List<Vector3> anchors, Transform spawn, Vector3 center)
    {
        if (spawn == null) return;

        Vector3 pos = Vector3.Lerp(spawn.position, center, 0.22f);
        if ((pos - center).sqrMagnitude < 1f)
            return;

        anchors.Add(pos);
    }

    private static Vector3 PullInsideIfBlocked(Vector3 desired, Vector3 center, bool ignoreContainer)
    {
        Vector3 pos = desired;
        for (int step = 0; step < 6; step++)
        {
            if (!IsBlocked(pos, ignoreContainer))
                return pos;

            pos = Vector3.Lerp(pos, center, 0.25f);
        }

        return pos;
    }

    private static bool IsBlocked(Vector3 worldPos, bool ignoreContainer)
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(worldPos, 0.35f);
        foreach (Collider2D hit in hits)
        {
            if (hit == null || hit.isTrigger) continue;
            if (ignoreContainer && hit.GetComponent<Supercontainer>() != null) continue;
            if (hit.GetComponent<EnemyHealth>() != null) continue;
            return true;
        }

        return false;
    }

    private void OnEnemyDied()
    {
        livingEnemies.RemoveAll(enemy => enemy == null);
    }

    private bool HasLivingEnemies()
    {
        if (pendingWaveSpawns > 0)
            return true;

        livingEnemies.RemoveAll(enemy => enemy == null);
        foreach (GameObject enemy in livingEnemies)
        {
            EnemyHealth health = enemy.GetComponent<EnemyHealth>();
            if (health != null && !health.IsDead)
                return true;
        }

        Transform searchRoot = roomInstance != null ? roomInstance.transform : transform;
        EnemyHealth[] roomHealths = searchRoot.GetComponentsInChildren<EnemyHealth>(true);
        for (int i = 0; i < roomHealths.Length; i++)
        {
            if (roomHealths[i] != null && !roomHealths[i].IsDead)
                return true;
        }

        return searchRoot.GetComponentInChildren<RatBody>(true) != null;
    }

    private void FailChallenge()
    {
        if (challengeFinished) return;
        Finish(won: false);
    }

    private void Finish(bool won)
    {
        if (challengeFinished) return;

        challengeFinished = true;
        pendingWaveSpawns = 0;
        ChallengeRunState.MarkCompleted(ChallengeRunState.Supercontainer);
        GameMetrics.ChallengeFinished("supercontainer", won ? "win" : "fail", waveReached);

        if (container != null)
            container.Destroyed -= FailChallenge;

        if (!won)
        {
            KillRemainingEnemies();
            roomInstance?.UnlockDoorsInstant();
        }
        else
        {
            if (container != null && !container.IsDestroyed)
            {
                container.MarkOpened();
                DropRewards();
            }

            roomInstance?.UnlockDoorsAnimated();
        }
    }

    private void KillRemainingEnemies()
    {
        for (int i = livingEnemies.Count - 1; i >= 0; i--)
        {
            GameObject enemy = livingEnemies[i];
            if (enemy == null) continue;
            Destroy(enemy);
        }

        livingEnemies.Clear();
    }

    private void DropRewards()
    {
        Transform parent = roomInstance != null ? roomInstance.transform : transform;
        Vector3 origin = container != null ? container.transform.position : transform.position;
        float buffSide = Random.value < 0.5f ? -1f : 1f;

        // El item es unico: nunca repite uno que el player ya tiene (o que ya esta puesto en el nivel).
        ObjectBuffSO buff = BuffPool.PickRandom(possibleBuffs);
        bool buffDropped = false;
        if (buff != null && buffPickupPrefab != null)
        {
            buffDropped = true;
            Vector3 buffPos = SideLootPosition(origin, buffSide);
            GameObject pickup = Instantiate(buffPickupPrefab, buffPos, Quaternion.identity, parent);
            UpgradePickup upgradePickup = pickup.GetComponent<UpgradePickup>();
            if (upgradePickup != null)
                upgradePickup.SetUpgrade(buff);

            if (buff.icon != null)
            {
                SpriteRenderer sr = pickup.GetComponentInChildren<SpriteRenderer>();
                if (sr != null)
                    sr.sprite = buff.icon;
            }
        }

        // Si no quedo ninguna mejora para dar, se compensa asegurando los corazones.
        bool dropHearts = !buffDropped || Random.Range(0f, 100f) <= heartDropChance;
        if (heartPickupPrefab != null && dropHearts)
        {
            int hearts = Random.Range(1, 3);
            for (int i = 0; i < hearts; i++)
            {
                float heartSide = -buffSide;
                Vector3 extra = Vector3.up * (i * 0.45f);
                Vector3 heartPos = SideLootPosition(origin, heartSide) + extra;
                GameObject heart = Instantiate(heartPickupPrefab, heartPos, Quaternion.identity, parent);
                LootPickup loot = heart.GetComponent<LootPickup>();
                if (loot != null && heartLoot != null)
                    loot.SetLootItem(heartLoot);
            }
        }
    }

    private Vector3 SideLootPosition(Vector3 origin, float sideSign)
    {
        float distance = lootSideDistance;
        if (container != null && container.TryGetComponent(out Collider2D body) && body.enabled)
            distance = Mathf.Max(lootSideDistance, body.bounds.extents.x + 0.9f);

        Vector3 desired = origin + Vector3.right * sideSign * distance;
        Vector3 fallback = origin + Vector3.right * sideSign * 0.6f;
        return PullInsideIfBlocked(desired, fallback, ignoreContainer: false);
    }
}
