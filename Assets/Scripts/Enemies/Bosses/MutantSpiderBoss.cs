using System.Collections;
using UnityEngine;
using System.Collections.Generic;

public class MutantSpiderBoss : BossBase
{
    private enum BossAttackType
    {
        PoisonTiles,
        WebShots
    }

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private Rigidbody2D rb;
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private Animator animator;
    [SerializeField] private Collider2D bodyCollider;
    [SerializeField] private EnemyHealth enemyHealth;

    [Header("Movement")]
    [SerializeField] private float moveSpeed = 3.55f;
    [SerializeField] private float chaseDuration = 7f;

    [Header("Poison Attack")]
    [SerializeField] private GameObject poisonTilePrefab;
    [SerializeField] private Transform[] poisonSpawnPoints;
    [SerializeField] private int minPoisonTilesPerWave = 12;
    [SerializeField] private int maxPoisonTilesPerWave = 16;
    [SerializeField] private float secondWaveDelay = 3f;
    [SerializeField] private float disappearDuration = 0.4f;
    [SerializeField] private float reappearDuration = 0.4f;
    [SerializeField] private float ceilingHeight = 8f;
    [SerializeField] private GameObject poisonWarningPrefab;
    [SerializeField] private float warningDuration = 0.8f;
    [Tooltip("Tiempo que la Araña carga el salto en el piso antes de subir al techo. Durante la carga se le puede pegar, pero no muerde.")]
    [SerializeField] private float jumpChargeDuration = 0.5f;

    [Header("Web Attack")]
    [SerializeField] private GameObject webProjectilePrefab;
    [SerializeField] private Transform webFirePoint;
    [SerializeField] private int minWebShots = 8;
    [SerializeField] private int maxWebShots = 10;
    [SerializeField] private float delayBetweenWebShots = 0.5f;

    [Header("Victory")]
    [SerializeField] private GameObject victoryDoorPrefab;
    [SerializeField] private Transform[] victoryDoorSpawnPoints;
    [SerializeField] private Transform entryDoorPoint;
    [SerializeField] private Transform roomCenterPoint;

    [Header("Victory - Rotación de puerta por pared (Z)")]
    [SerializeField] private float doorRotUp = 0f;
    [SerializeField] private float doorRotDown = 0f;
    [SerializeField] private float doorRotLeft = 90f;
    [SerializeField] private float doorRotRight = -90f;

    [Header("Melee")]
    [SerializeField] private EnemyAttack enemyAttack;
    [Tooltip("Pausa quieta mirando al jugador ANTES de que arranque la animacion de ataque (aviso para el jugador). 0 = ataca apenas entra en rango.")]
    [SerializeField] private float meleeTelegraph = 0.35f;
    [Tooltip("Tiempo entre que arranca la animacion de ataque y el golpe real. Ajustar al frame de impacto del clip (frame / sample rate).")]
    [SerializeField] private float meleeWindup = 0.25f;
    [Tooltip("Tiempo quieta despues del golpe antes de volver a moverse.")]
    [SerializeField] private float meleeRecovery = 0.3f;

    public override string BarTitle => "Mutant Spider";

    private BossAttackType lastAttack;
    private int sameAttackCounter = 0;
    private bool hasLastAttack = false;

    private Vector2 lastMoveDirection = Vector2.down;
    private Vector3 groundedPosition;
    private bool isOnCeiling;
    private RigidbodyType2D storedBodyType;

    private Vector3 capturedEntryPosition;
    private bool hasCapturedEntry;
    private BossExitDoor exitDoor;

    protected override void Awake()
    {
        if (rb == null)
            rb = GetComponent<Rigidbody2D>();

        if (spriteRenderer == null)
            spriteRenderer = GetComponentInChildren<SpriteRenderer>();

        if (bodyCollider == null)
            bodyCollider = GetComponent<Collider2D>();

        if (enemyHealth == null)
            enemyHealth = GetComponent<EnemyHealth>();

        if (enemyAttack == null)
            enemyAttack = GetComponent<EnemyAttack>();

        if (player == null)
        {
            GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
            if (playerObject != null)
                player = playerObject.transform;
        }

        if (enemyHealth != null)
            enemyHealth.OnDeath += HandleDeath;

        ConfigurePlayerBlocking();
        base.Awake();
    }

    protected override IEnumerator BossRoutine()
    {
        CaptureEntryPosition();
        yield return new WaitForSeconds(1f);
        ConfigurePlayerBlocking();
        meleeActive = true;

        while (!isDead)
        {
            yield return ChasePlayer();
            StopMovement();

            yield return PauseBetweenAttacks();
            if (isDead) yield break;

            // No arrancar un ataque especial a mitad de un mordisco
            while (isMeleeAttacking && !isDead)
                yield return null;
            if (isDead) yield break;

            BossAttackType nextAttack = ChooseNextAttack();
            yield return ExecuteAttack(nextAttack);
            StopMovement();

            yield return PauseBetweenAttacks();
        }
    }

    private void CaptureEntryPosition()
    {
        if (player == null)
        {
            GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
            if (playerObject != null)
                player = playerObject.transform;
        }

        if (player != null)
        {
            capturedEntryPosition = player.position;
            hasCapturedEntry = true;
        }
    }

    private void ConfigurePlayerBlocking()
    {
        if (bodyCollider == null)
            return;

        int playerLayer = LayerMask.NameToLayer("Player");
        if (playerLayer >= 0)
            bodyCollider.excludeLayers &= ~(1 << playerLayer);

        CircleCollider2D circle = bodyCollider as CircleCollider2D;
        if (circle != null && circle.radius < 0.38f)
            circle.radius = 0.38f;

        if (player == null)
        {
            GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
            if (playerObject != null)
                player = playerObject.transform;
        }

        if (player == null)
            return;

        Collider2D[] playerCols = player.GetComponentsInChildren<Collider2D>();
        foreach (Collider2D col in playerCols)
        {
            if (col == null || col.isTrigger) continue;
            Physics2D.IgnoreCollision(bodyCollider, col, false);
        }
    }

    private void IgnorePlayerCollision()
    {
        ConfigurePlayerBlocking();
    }

    // Separacion (entre superficies de colliders) a la que la Araña se detiene frente al jugador.
    private const float MeleeStopGap = 0.1f;
    private Collider2D playerBodyCollider;
    private bool meleeActive;
    private bool isMeleeAttacking;
    private bool isWebAttacking;
    private bool isChargingJump;

    private void Update()
    {
        // El cuerpo de la Araña es solido: si el jugador está en alcance tiene que recibir el golpe SIEMPRE (tambien
        // mientras dispara telarañas o descansa), no solo mientras la Araña lo persigue.
        if (meleeActive && !isMeleeAttacking)
            TryStartMelee();
    }

    private void TryStartMelee()
    {
        if (isDead || isOnCeiling || isWebAttacking || isChargingJump || enemyAttack == null || !enemyAttack.enabled)
            return;

        if (!enemyAttack.CanAttack() || !enemyAttack.HasTargetInReach())
            return;

        StartCoroutine(MeleeRoutine());
    }

    private IEnumerator MeleeRoutine()
    {
        isMeleeAttacking = true;
        StopMovement();

        float waited = 0f;
        while (waited < meleeTelegraph)
        {
            if (isDead || isOnCeiling)
            {
                isMeleeAttacking = false;
                yield break;
            }

            StopMovement();
            FacePlayer();
            waited += Time.deltaTime;
            yield return null;
        }

        if (isDead || isOnCeiling || enemyAttack == null || !enemyAttack.HasTargetInReach())
        {
            isMeleeAttacking = false;
            yield break;
        }

        FacePlayer();

        if (animator != null)
        {
            animator.ResetTrigger("MeleeAttack");
            animator.SetTrigger("MeleeAttack");
            animator.Update(0f);
        }

        // Windup: la animacion ya arranco; el golpe recien sale en el frame de impacto.
        float windupTimer = 0f;
        while (windupTimer < meleeWindup)
        {
            if (isDead || isOnCeiling)
            {
                isMeleeAttacking = false;
                yield break;
            }

            StopMovement();
            windupTimer += Time.deltaTime;
            yield return null;
        }

        Vector2 slashDirection = player != null
            ? (Vector2)player.position - (Vector2)transform.position
            : lastMoveDirection;
        EnemyMeleeSlash.Spawn(transform.position, slashDirection, SpiderSlashRadius(), 0.42f);

        // TryAttack vuelve a chequear el alcance: si el jugador se corrió durante el windup, lo esquivó.
        if (!isDead && !isOnCeiling && enemyAttack.TryAttack())
            AudioManager.PlaySpiderMelee();

        yield return new WaitForSeconds(meleeRecovery);

        isMeleeAttacking = false;
    }

    private float SpiderSlashRadius()
    {
        SpriteRenderer body = GetComponent<SpriteRenderer>();
        if (body == null)
            return 2.6f;

        Vector3 extents = body.bounds.extents;
        return Mathf.Max(extents.x, extents.y, 1.6f);
    }

    /// <summary>Orienta el Animator (MoveX/MoveY, 4 direcciones) hacia el jugador sin activar IsMoving.</summary>
    private void FacePlayer()
    {
        if (player == null || animator == null || rb == null)
            return;

        Vector2 dir = (Vector2)player.position - rb.position;
        if (dir.sqrMagnitude < 0.0001f)
            return;

        lastMoveDirection = Mathf.Abs(dir.x) > Mathf.Abs(dir.y)
            ? (dir.x > 0 ? Vector2.right : Vector2.left)
            : (dir.y > 0 ? Vector2.up : Vector2.down);

        animator.SetFloat("MoveX", lastMoveDirection.x);
        animator.SetFloat("MoveY", lastMoveDirection.y);
    }

    /// <summary>Distancia entre la superficie del cuerpo de la Araña y la del cuerpo del jugador (negativa si se solapan).</summary>
    private float GapToPlayer(float centerDistance)
    {
        if (bodyCollider == null || !bodyCollider.enabled || player == null)
            return centerDistance;

        if (playerBodyCollider == null)
        {
            Collider2D[] playerColliders = player.GetComponents<Collider2D>();
            for (int i = 0; i < playerColliders.Length; i++)
            {
                Collider2D col = playerColliders[i];
                if (col != null && col.enabled && !col.isTrigger)
                {
                    playerBodyCollider = col;
                    break;
                }
            }
        }

        if (playerBodyCollider == null || !playerBodyCollider.enabled)
            return centerDistance;

        return bodyCollider.Distance(playerBodyCollider).distance;
    }

    private IEnumerator ChasePlayer()
    {
        float timer = 0f;

        if (animator != null)
            animator.SetBool("IsMoving", true);

        AudioManager.PlayLoop(GameSfx.SpiderWalk);

        while (timer < chaseDuration && !isDead)
        {
            if (player == null)
            {
                AudioManager.StopLoop();
                yield break;
            }

            // Mientras muerde, queda quieta y no toca la animacion de movimiento
            if (isMeleeAttacking)
            {
                rb.linearVelocity = Vector2.zero;
                timer += Time.deltaTime;
                yield return null;
                continue;
            }

            Vector2 toPlayer = (Vector2)player.position - rb.position;
            float distance = toPlayer.magnitude;
            Vector2 direction = distance > 0.001f ? toPlayer / distance : lastMoveDirection;
            if (DungeonNavMesh.TryGetNextCorner(rb.position, player.position, out Vector2 navCorner))
            {
                Vector2 toNav = navCorner - rb.position;
                if (toNav.sqrMagnitude > 0.0001f)
                    direction = toNav.normalized;
            }

            // La distancia se mide entre las SUPERFICIES de los colliders (no entre pivots): asi la Araña frena
            // pegada al jugador sin empujarlo, y desde ahi el golpe melee (EnemyAttack.Reach) siempre conecta.
            float gap = GapToPlayer(distance);

            if (gap <= MeleeStopGap)
            {
                rb.linearVelocity = Vector2.zero;
            }
            else
            {
                // En el ultimo tramo se limita la velocidad para frenar justo en el borde (sin pasarse y empujar).
                float step = Mathf.Max(0f, gap - MeleeStopGap) / Mathf.Max(Time.fixedDeltaTime, 0.001f);
                rb.linearVelocity = direction * Mathf.Min(moveSpeed, step);
            }
            UpdateMovementAnimation(direction);

            timer += Time.deltaTime;
            yield return null;
        }

        AudioManager.StopLoop();

        if (animator != null)
            animator.SetBool("IsMoving", false);

        StopMovement();
    }

    private void UpdateMovementAnimation(Vector2 direction)
    {
        if (animator == null) return;

        if (direction.sqrMagnitude <= 0.01f)
            return;

        direction.Normalize();

        Vector2 animDirection;

        if (Mathf.Abs(direction.x) > Mathf.Abs(direction.y))
        {
            animDirection = direction.x > 0 ? Vector2.right : Vector2.left;
        }
        else
        {
            animDirection = direction.y > 0 ? Vector2.up : Vector2.down;
        }

        lastMoveDirection = animDirection;

        animator.SetBool("IsMoving", true);
        animator.SetFloat("MoveX", lastMoveDirection.x);
        animator.SetFloat("MoveY", lastMoveDirection.y);
    }

    private BossAttackType ChooseNextAttack()
    {
        BossAttackType chosenAttack;

        if (!hasLastAttack)
        {
            chosenAttack = RandomAttack();
        }
        else if (sameAttackCounter >= 2)
        {
            chosenAttack = GetDifferentAttack(lastAttack);
        }
        else
        {
            chosenAttack = RandomAttack();
        }

        if (hasLastAttack && chosenAttack == lastAttack)
        {
            sameAttackCounter++;
        }
        else
        {
            sameAttackCounter = 1;
            lastAttack = chosenAttack;
            hasLastAttack = true;
        }

        return chosenAttack;
    }

    private BossAttackType RandomAttack()
    {
        return Random.Range(0, 2) == 0 ? BossAttackType.PoisonTiles : BossAttackType.WebShots;
    }

    private BossAttackType GetDifferentAttack(BossAttackType attack)
    {
        return attack == BossAttackType.PoisonTiles ? BossAttackType.WebShots : BossAttackType.PoisonTiles;
    }

    private IEnumerator ExecuteAttack(BossAttackType attackType)
    {
        switch (attackType)
        {
            case BossAttackType.PoisonTiles:
                yield return PoisonTileAttack();
                break;

            case BossAttackType.WebShots:
                yield return WebShotAttack();
                break;
        }
    }

    private IEnumerator PoisonTileAttack()
    {
        StopMovement();
        groundedPosition = transform.position;

        // Carga del salto: sigue en el piso (se le puede pegar) pero no muerde
        isChargingJump = true;
        FacePlayer();

        if (animator != null)
        {
            animator.ResetTrigger("Jump");
            animator.SetTrigger("JumpCharge");
        }

        float chargeTimer = 0f;
        while (chargeTimer < jumpChargeDuration)
        {
            if (isDead)
            {
                isChargingJump = false;
                yield break;
            }

            StopMovement();
            chargeTimer += Time.deltaTime;
            yield return null;
        }

        isChargingJump = false;

        // Despegue: sube al techo con la animacion de salto
        SetCeilingState(true);

        if (animator != null)
            animator.SetTrigger("Jump");

        Vector3 ceilingPosition = groundedPosition + Vector3.up * ceilingHeight;
        yield return MoveAndFade(groundedPosition, ceilingPosition, 1f, 0f, disappearDuration);
        transform.position = ceilingPosition;

        yield return new WaitForSeconds(0.35f);

        yield return SpawnPoisonWave();
        yield return new WaitForSeconds(secondWaveDelay);
        yield return SpawnPoisonWave();

        if (animator != null)
            animator.SetTrigger("Reappear");

        yield return MoveAndFade(transform.position, groundedPosition, 0f, 1f, reappearDuration);

        SetCeilingState(false);
    }

    private void SetCeilingState(bool onCeiling)
    {
        isOnCeiling = onCeiling;

        if (bodyCollider != null)
            bodyCollider.enabled = !onCeiling;

        if (enemyHealth != null)
            enemyHealth.SetDamageable(!onCeiling);

        if (rb != null)
        {
            if (onCeiling)
            {
                storedBodyType = rb.bodyType;
                rb.linearVelocity = Vector2.zero;
                rb.bodyType = RigidbodyType2D.Kinematic;
            }
            else
            {
                rb.bodyType = storedBodyType;
            }
        }
    }

    private IEnumerator MoveAndFade(Vector3 from, Vector3 to, float startAlpha, float endAlpha, float duration)
    {
        float timer = 0f;
        Color baseColor = spriteRenderer != null ? spriteRenderer.color : Color.white;

        while (timer < duration && !isDead)
        {
            float t = duration <= 0f ? 1f : timer / duration;
            transform.position = Vector3.Lerp(from, to, t);

            if (spriteRenderer != null)
            {
                float alpha = Mathf.Lerp(startAlpha, endAlpha, t);
                spriteRenderer.color = new Color(baseColor.r, baseColor.g, baseColor.b, alpha);
            }

            timer += Time.deltaTime;
            yield return null;
        }

        transform.position = to;

        if (spriteRenderer != null)
            spriteRenderer.color = new Color(baseColor.r, baseColor.g, baseColor.b, endAlpha);
    }

    private IEnumerator SpawnPoisonWave()
    {
        if (poisonTilePrefab == null || poisonSpawnPoints == null || poisonSpawnPoints.Length == 0)
            yield break;

        int amount = Random.Range(minPoisonTilesPerWave, maxPoisonTilesPerWave + 1);
        amount = Mathf.Min(amount, poisonSpawnPoints.Length);

        Transform[] shuffledPoints = ShuffleSpawnPoints(poisonSpawnPoints);
        Transform roomParent = FindRoomParent();

        List<Transform> chosenPoints = new List<Transform>(amount);
        for (int i = 0; i < shuffledPoints.Length && chosenPoints.Count < amount; i++)
        {
            if (shuffledPoints[i] != null)
                chosenPoints.Add(shuffledPoints[i]);
        }

        if (chosenPoints.Count == 0)
            yield break;

        if (poisonWarningPrefab != null)
        {
            for (int i = 0; i < chosenPoints.Count; i++)
            {
                GameObject warning = Instantiate(poisonWarningPrefab, chosenPoints[i].position, Quaternion.identity);
                if (roomParent != null)
                    warning.transform.SetParent(roomParent, true);

                PoisonWarning warningScript = warning.GetComponent<PoisonWarning>();
                if (warningScript != null)
                    warningScript.Play(warningDuration);

                yield return new WaitForSeconds(0.03f);
            }

            yield return new WaitForSeconds(warningDuration);
        }

        AudioManager.PlaySfx(GameSfx.SpiderPoisonFloor);

        for (int i = 0; i < chosenPoints.Count; i++)
        {
            GameObject tile = Instantiate(poisonTilePrefab, chosenPoints[i].position, Quaternion.identity);
            if (roomParent != null)
                tile.transform.SetParent(roomParent, true);
        }
    }

    private IEnumerator WebShotAttack()
    {
        // Mientras dispara telarañas no puede morder
        isWebAttacking = true;

        StopMovement();
        FacePlayer();

        if (animator != null)
            animator.SetTrigger("WebAttack");

        int shots = Random.Range(minWebShots, maxWebShots + 1);
        Transform roomParent = FindRoomParent();

        for (int i = 0; i < shots && !isDead; i++)
        {
            ShootWeb(roomParent);
            yield return new WaitForSeconds(delayBetweenWebShots);
        }

        isWebAttacking = false;
    }

    private void ShootWeb(Transform roomParent)
    {
        if (webProjectilePrefab == null || player == null) return;

        Vector3 spawnPosition = webFirePoint != null ? webFirePoint.position : transform.position;

        GameObject webObject = Instantiate(webProjectilePrefab, spawnPosition, Quaternion.identity);
        if (roomParent != null)
            webObject.transform.SetParent(roomParent, true);

        WebProjectile projectile = webObject.GetComponent<WebProjectile>();

        if (projectile != null)
        {
            Vector2 direction = ((Vector2)player.position - (Vector2)spawnPosition).normalized;
            projectile.Initialize(direction);
        }

        AudioManager.PlaySfx(GameSfx.SpiderWebShot);
    }

    private Transform[] ShuffleSpawnPoints(Transform[] original)
    {
        Transform[] shuffled = new Transform[original.Length];
        original.CopyTo(shuffled, 0);

        for (int i = 0; i < shuffled.Length; i++)
        {
            int randomIndex = Random.Range(i, shuffled.Length);
            Transform temp = shuffled[i];
            shuffled[i] = shuffled[randomIndex];
            shuffled[randomIndex] = temp;
        }

        return shuffled;
    }

    private void StopMovement()
    {
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }

        if (animator != null)
            animator.SetBool("IsMoving", false);
    }

    private void HandleDeath()
    {
        meleeActive = false;
        isMeleeAttacking = false;
        isWebAttacking = false;
        isChargingJump = false;
        AudioManager.StopLoop();
        StopBoss();
        StopMovement();

        if (isOnCeiling)
            SetCeilingState(false);

        RoomInstance room = GetComponentInParent<RoomInstance>();
        if (room != null)
            room.UnlockDoorsAnimated();

        if (exitDoor == null && room != null)
            EnsureExitDoor(room.GetBossExitDirection());

        if (exitDoor != null)
            exitDoor.OpenAfterBoss();
    }

    public override void EnsureExitDoor(DoorDirection wall)
    {
        if (exitDoor == null)
            exitDoor = GetComponentInParent<RoomInstance>()?.GetComponentInChildren<BossExitDoor>(true);

        Transform roomParent = FindRoomParent();
        RoomInstance room = roomParent != null
            ? roomParent.GetComponent<RoomInstance>()
            : GetComponentInParent<RoomInstance>();

        if (exitDoor == null)
        {
            GameObject go = new GameObject("BossExitDoor");
            if (roomParent != null)
                go.transform.SetParent(roomParent, false);
            exitDoor = go.AddComponent<BossExitDoor>();
        }

        Vector3 roomCenter = GetRoomCenter();
        Vector3 spawnPos = room != null
            ? room.GetDoorWorldPosition(wall)
            : roomCenter + DirectionOffset(wall);

        exitDoor.Place(spawnPos, wall, roomCenter);
    }

    private static Vector3 DirectionOffset(DoorDirection wall)
    {
        switch (wall)
        {
            case DoorDirection.Up: return Vector3.up * 4.6f;
            case DoorDirection.Down: return Vector3.down * 4.6f;
            case DoorDirection.Left: return Vector3.left * 8.4f;
            default: return Vector3.right * 8.4f;
        }
    }

    private Quaternion GetDoorRotation(Transform point)
    {
        Vector2 center = GetRoomCenter();
        Vector2 offset = (Vector2)point.position - center;

        float z;
        if (Mathf.Abs(offset.x) > Mathf.Abs(offset.y))
            z = offset.x > 0f ? doorRotRight : doorRotLeft;   // pared derecha / izquierda
        else
            z = offset.y > 0f ? doorRotUp : doorRotDown;       // pared arriba / abajo

        return Quaternion.Euler(0f, 0f, z);
    }

    private Vector2 GetRoomCenter()
    {
        if (roomCenterPoint != null)
            return roomCenterPoint.position;

        Transform room = FindRoomParent();
        return room != null ? (Vector2)room.position : (Vector2)transform.position;
    }
    private Transform PickVictoryDoorPoint()
    {
        List<Transform> all = new List<Transform>();
        if (victoryDoorSpawnPoints != null)
            foreach (Transform p in victoryDoorSpawnPoints)
                if (p != null) all.Add(p);

        if (all.Count == 0)
            return null;

        // posición de entrada: manual si está seteada, si no la capturada al empezar la pelea
        Vector2 entryPos = Vector2.zero;
        bool haveEntry = false;

        if (entryDoorPoint != null)
        {
            entryPos = entryDoorPoint.position;
            haveEntry = true;
        }
        else if (hasCapturedEntry)
        {
            entryPos = capturedEntryPosition;
            haveEntry = true;
        }

        // ancla más cercana a la entrada => esa se excluye
        Transform entrySide = null;
        if (haveEntry)
        {
            float best = float.MaxValue;
            foreach (Transform p in all)
            {
                float d = ((Vector2)p.position - entryPos).sqrMagnitude;
                if (d < best) { best = d; entrySide = p; }
            }
        }

        List<Transform> candidates = new List<Transform>();
        foreach (Transform p in all)
            if (p != entrySide) candidates.Add(p);

        if (candidates.Count == 0)
            candidates = all;

        return candidates[Random.Range(0, candidates.Count)];
    }

    private Transform FindRoomParent()
    {
        RoomInstance room = GetComponentInParent<RoomInstance>();
        if (room != null) return room.transform;

        Transform current = transform.parent;
        while (current != null)
        {
            if (current.GetComponent<RoomInstance>() != null)
                return current;

            current = current.parent;
        }

        return transform.parent;
    }
}