using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Jerarquía del prefab:
//  DisgustedToad (Rigidbody2D Dynamic sin gravedad, CircleCollider2D, EnemyHealth, DisgustedToadBoss, [BossBuffSpawner])
//   ├─ Shadow   (SpriteRenderer: óvalo oscuro, queda en el piso)
//   ├─ Visual   (SpriteRenderer + Animator: es lo que "salta")
//   │    └─ Mouth (Transform vacío en la boca)
//   └─ Tongue   (LineRenderer + BoxCollider2D + ToadTongue)  <- hijo del ROOT, no de Visual
//        └─ TongueTip (SpriteRenderer opcional)
// IMPORTANTE: el prefab ya NO debe tener EnemyAttack (el daño por contacto lo maneja este script).
public class DisgustedToadBoss : BossBase
{
    private enum ToadAttackType { TongueLash, SlimeBurst, Whirlwind }

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private Rigidbody2D rb;
    [SerializeField] private Collider2D bodyCollider;
    [SerializeField] private EnemyHealth enemyHealth;
    // BORRADO: [SerializeField] private EnemyAttack enemyAttack;

    [Header("Visual")]
    [SerializeField] private Transform visual;
    [SerializeField] private SpriteRenderer visualRenderer;
    [SerializeField] private Animator animator;
    [SerializeField] private Transform shadow;
    [SerializeField] private Transform mouthPoint;
    [SerializeField] private bool flipSpriteHorizontally = true;
    [SerializeField] private int airSortingBoost = 20;

    [Header("Grid")]
    [Tooltip("Cuántas unidades de Unity mide 1 tile.")]
    [SerializeField] private float tileSize = 1f;

    [Header("Ataque 1 - Saltos")]
    [SerializeField] private float chaseDuration = 7f;
    [SerializeField] private float hopWindup = 0.3f;
    [SerializeField] private float hopAirTime = 0.55f;
    [SerializeField] private float hopHeight = 1.6f;
    [SerializeField] private float maxHopDistanceTiles = 3.5f;
    [SerializeField] private float landingRecovery = 0.35f;
    [SerializeField] private float landingDamageRadiusTiles = 1.1f;
    [SerializeField] private int landingDamage = 1;
    [SerializeField] private bool invulnerableInAir = true;
    [SerializeField] private int contactDamage = 1;
    [Tooltip("Distancia extra al borde del cuerpo para el daño por contacto.")]
    [SerializeField] private float contactRangeTiles = 0.4f;
    [Tooltip("Cuánto separa al jugador del borde del cuerpo si le cae encima.")]
    [SerializeField] private float landingPushMargin = 0.35f;

    [Header("Ataque 2 - Lengua")]
    [SerializeField] private ToadTongue tongue;
    [Tooltip("A partir de esta distancia (en tiles) usa la lengua en vez del escupitajo o el remolino.")]
    [SerializeField] private float tongueMinDistanceTiles = 4f;
    [SerializeField] private int tongueRepeats = 3;
    [SerializeField] private float tongueTellDuration = 0.9f;
    [SerializeField] private float delayBetweenTongues = 0.6f;

    [Header("Ataque 3 - Moco")]
    [SerializeField] private ToadSlimeGlob slimeGlobPrefab;
    [SerializeField] private SlimePuddle slimePuddlePrefab;
    [Tooltip("Opcional: círculo de aviso (podés reusar el prefab de PoisonWarning).")]
    [SerializeField] private GameObject slimeWarningPrefab;
    [SerializeField] private float slimeRadiusTiles = 2.5f;
    [SerializeField] private float slimeFlightTime = 0.8f;
    [SerializeField] private float afterSpitRecovery = 0.6f;

    [Header("Debug")]
    [SerializeField] private bool logAttackChoice = false;

    private Vector3 baseVisualPos = Vector3.zero;
    private Vector3 baseVisualScale = Vector3.one;
    private Quaternion baseVisualRot = Quaternion.identity;
    private Vector3 baseShadowScale = Vector3.one;
    private RigidbodyType2D storedBodyType;
    private bool isAirborne;
    private readonly HashSet<string> animatorParams = new HashSet<string>();
    private ToadBossVisual toadVisual;

    public override string BarTitle => "Disgusted Toad";

    protected override void Awake()
    {
        if (rb == null) rb = GetComponent<Rigidbody2D>();
        if (bodyCollider == null) bodyCollider = GetComponent<Collider2D>();
        if (enemyHealth == null) enemyHealth = GetComponent<EnemyHealth>();
        // BORRADO: if (enemyAttack == null) enemyAttack = GetComponent<EnemyAttack>();
        if (visual == null) visual = transform.Find("Visual");
        if (visual != null && visualRenderer == null) visualRenderer = visual.GetComponent<SpriteRenderer>();
        if (visual != null && animator == null) animator = visual.GetComponent<Animator>();
        if (tongue == null) tongue = GetComponentInChildren<ToadTongue>(true);

        FindPlayer();

        if (visual != null)
        {
            baseVisualPos = visual.localPosition;
            baseVisualScale = visual.localScale;
            baseVisualRot = visual.localRotation;
        }
        if (shadow != null) baseShadowScale = shadow.localScale;
        if (rb != null) storedBodyType = rb.bodyType;

        CacheAnimatorParams();
        SetupToadVisual();

        if (enemyHealth != null)
            enemyHealth.OnDeath += HandleDeath;

        base.Awake();
    }

    private void SetupToadVisual()
    {
        if (visual == null || visualRenderer == null)
            return;

        SlimeBossVisual leftover = visual.GetComponent<SlimeBossVisual>();
        if (leftover != null)
            Destroy(leftover);

        toadVisual = visual.GetComponent<ToadBossVisual>();
        if (toadVisual == null)
            toadVisual = visual.gameObject.AddComponent<ToadBossVisual>();

        toadVisual.Initialize(visualRenderer, mouthPoint);
        baseVisualScale = visual.localScale;
        PlaceShadowUnderFeet();
        DamagePortrait.Ensure(gameObject, visualRenderer);
    }

    private void OnDestroy()
    {
        AudioManager.StopLoop(GameSfx.ToadWhirlwind);
        if (enemyHealth != null)
            enemyHealth.OnDeath -= HandleDeath;
    }

    private void FindPlayer()
    {
        if (player != null) return;
        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
        if (playerObject != null) player = playerObject.transform;
    }

    protected override IEnumerator BossRoutine()
    {
        // El summon de BossBase re-activa todos los sprites/colliders hijos: volvemos a esconder la lengua
        if (tongue != null) tongue.Hide();

        FindPlayer();
        StartCoroutine(ToadIdleSfxRoutine());
        yield return new WaitForSeconds(1f);

        while (!isDead)
        {
            yield return HopChase();
            if (isDead) yield break;

            yield return TongueSpinAttack();
            if (isDead) yield break;

            yield return HopChase();
            if (isDead) yield break;

            yield return SlimeAttack();
            if (isDead) yield break;
        }
    }

    private IEnumerator ToadIdleSfxRoutine()
    {
        while (!isDead)
        {
            yield return new WaitForSeconds(Random.Range(5f, 10f));
            if (!isDead)
                AudioManager.PlaySfx(GameSfx.ToadIdle);
        }
    }

    private ToadAttackType ChooseNextAttack()
    {
        if (player == null)
            return ToadAttackType.SlimeBurst;

        float distance = Vector2.Distance(rb.position, player.position);
        float threshold = tongueMinDistanceTiles * tileSize;
        ToadAttackType chosen;
        if (tongue != null && distance >= threshold)
            chosen = ToadAttackType.TongueLash;
        else
            chosen = Random.value < 0.5f ? ToadAttackType.Whirlwind : ToadAttackType.SlimeBurst;

        if (logAttackChoice)
            Debug.Log($"[Toad] Distancia: {distance:F1} u ({distance / tileSize:F1} tiles). Lengua desde {threshold:F1} u → {chosen}");

        return chosen;
    }

    // ───── Ataque 1: saltos ─────

    private IEnumerator HopChase()
    {
        float endTime = Time.time + chaseDuration;

        while (Time.time < endTime && !isDead)
        {
            if (player == null) yield break;

            yield return Hop();
            if (isDead) yield break;

            float t = 0f;
            while (t < landingRecovery && !isDead)
            {
                TryContactDamage();
                t += Time.deltaTime;
                yield return null;
            }
        }
    }

    private IEnumerator Hop()
    {
        Vector2 start = rb.position;
        Vector2 toPlayer = (Vector2)player.position - start;
        float maxDistance = maxHopDistanceTiles * tileSize;
        Vector2 target = toPlayer.magnitude > maxDistance
            ? start + toPlayer.normalized * maxDistance
            : (Vector2)player.position;

        Face(toPlayer);
        float hopTime = hopWindup + hopAirTime + 0.12f;
        if (toadVisual != null)
            toadVisual.PlayHop(toPlayer, hopTime);

        float t = 0f;
        while (t < hopWindup && !isDead)
        {
            t += Time.deltaTime;
            yield return null;
        }
        if (isDead) yield break;

        SetAirborne(true);

        t = 0f;
        while (t < hopAirTime && !isDead)
        {
            float k = t / hopAirTime;
            rb.MovePosition(Vector2.Lerp(start, target, k));

            float height = HopHeight(k);
            if (visual != null)
                visual.localPosition = baseVisualPos + Vector3.up * height;

            if (toadVisual == null)
                SetVisualScale(new Vector3(0.85f, 1.2f, 1f));

            if (shadow != null)
                shadow.localScale = baseShadowScale * Mathf.Lerp(1f, 0.6f, hopHeight > 0f ? height / hopHeight : 0f);

            t += Time.deltaTime;
            yield return null;
        }

        rb.position = target;
        transform.position = target;
        ResetVisual();
        SetAirborne(false);
        if (toadVisual != null)
            toadVisual.PlayIdle();

        TryLandingDamage(target);
        AudioManager.PlaySfx(GameSfx.ToadLand);

        if (toadVisual == null)
        {
            t = 0f;
            const float squashTime = 0.12f;
            while (t < squashTime && !isDead)
            {
                float k = 1f - t / squashTime;
                SetVisualScale(new Vector3(1f + 0.3f * k, 1f - 0.3f * k, 1f));
                t += Time.deltaTime;
                yield return null;
            }
            ResetVisual();
        }
    }

    private void SetAirborne(bool airborne)
    {
        if (isAirborne == airborne) return;
        isAirborne = airborne;

        if (bodyCollider != null) bodyCollider.enabled = !airborne;
        if (invulnerableInAir && enemyHealth != null) enemyHealth.SetDamageable(!airborne);

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            if (airborne) { storedBodyType = rb.bodyType; rb.bodyType = RigidbodyType2D.Kinematic; }
            else rb.bodyType = storedBodyType;
        }

        if (visualRenderer != null)
            visualRenderer.sortingOrder += airborne ? airSortingBoost : -airSortingBoost;

        if (shadow != null && !airborne) shadow.localScale = baseShadowScale;
    }

    private float HopHeight(float k)
    {
        const float peak = 0.34f;
        k = Mathf.Clamp01(k);
        float arc = k <= peak
            ? Mathf.Sin((k / peak) * Mathf.PI * 0.5f)
            : Mathf.Cos(Mathf.Pow((k - peak) / (1f - peak), 1.35f) * Mathf.PI * 0.5f);
        return arc * hopHeight;
    }

    private void TryLandingDamage(Vector2 landPosition)
    {
        Vector2 feet = FeetPosition(landPosition);
        SpawnLandingShockwave(feet);

        if (player == null) return;

        float distance = Vector2.Distance(feet, player.position);
        if (distance > landingDamageRadiusTiles * tileSize) return;

        if (landingDamage > 0)
            BossPlayerUtils.DamagePlayer(player.gameObject, landingDamage);

        PushPlayerOut(feet);
    }

    private Vector2 FeetPosition(Vector2 bodyPosition)
    {
        if (shadow != null)
            return shadow.position;

        float drop = visual != null ? 0.36f * Mathf.Abs(visual.localScale.y) : 0.8f;
        return bodyPosition + (Vector2)baseVisualPos + Vector2.down * drop;
    }

    private void TryContactDamage()
    {
        if (player == null || contactDamage <= 0 || isAirborne) return;

        float range = GetBodyRadius() + contactRangeTiles * tileSize;
        Vector2 origin = centerPinned && visual != null ? (Vector2)visual.position : rb.position;
        if (Vector2.Distance(origin, player.position) <= range)
            BossPlayerUtils.DamagePlayer(player.gameObject, contactDamage);
    }

    private void PushPlayerOut(Vector2 center)
    {
        Rigidbody2D playerRb = player.GetComponent<Rigidbody2D>();
        Vector2 playerPos = playerRb != null ? playerRb.position : (Vector2)player.position;

        Vector2 away = playerPos - center;
        if (away.sqrMagnitude < 0.0001f)
            away = Vector2.down;

        float minDistance = GetBodyRadius() + landingPushMargin;
        if (away.magnitude >= minDistance) return;

        Vector2 newPos = center + away.normalized * minDistance;
        player.position = newPos;

        if (playerRb != null)
        {
            playerRb.position = newPos;
            playerRb.linearVelocity = Vector2.zero;
        }
    }

    private float GetBodyRadius()
    {
        CircleCollider2D circle = bodyCollider as CircleCollider2D;
        if (circle != null)
            return circle.radius * Mathf.Abs(transform.lossyScale.x);

        return 0.5f;
    }

    // ───── Ataque 2: lengua ─────

    private IEnumerator TongueAttack()
    {
        for (int i = 0; i < tongueRepeats && !isDead; i++)
        {
            if (player == null) yield break;
            Face((Vector2)player.position - rb.position);

            AnimBool("MouthWiggle", true);
            yield return MouthTell(tongueTellDuration, jerky: false);
            AnimBool("MouthWiggle", false);
            if (isDead || player == null) yield break;

            AnimBool("TongueOut", true);
            yield return tongue.Lash(player);
            AnimBool("TongueOut", false);

            if (i < tongueRepeats - 1)
                yield return new WaitForSeconds(delayBetweenTongues);
        }
    }

    // ───── Ataque 3: moco ─────

    private IEnumerator SlimeAttack()
    {
        if (player == null) yield break;
        Face((Vector2)player.position - rb.position);
        if (toadVisual != null)
            toadVisual.PlayVomit();

        // La boca se abre cerca del cuadro 16 de la hoja. El proyectil sale en ese momento.
        const float mouthOpenDelay = 16f / 12f;
        float told = 0f;
        while (told < mouthOpenDelay && !isDead)
        {
            told += Time.deltaTime;
            yield return null;
        }
        if (isDead || player == null) yield break;

        Vector3 target = player.position; // donde está parado EN ESTE MOMENTO
        float radius = slimeRadiusTiles * tileSize;
        Transform roomParent = FindRoomParent();

        AnimTrigger("Spit");
        AudioManager.PlaySfx(GameSfx.ToadSpit);
        SpawnSlimeWarning(target, radius, roomParent);

        Vector3 from = mouthPoint != null ? mouthPoint.position : transform.position;
        if (slimeGlobPrefab != null)
        {
            ToadSlimeGlob glob = Instantiate(slimeGlobPrefab, from, Quaternion.identity, roomParent);
            glob.Launch(from, target, slimeFlightTime, slimePuddlePrefab, radius, roomParent);
        }
        else
        {
            SlimePuddle.Spawn(slimePuddlePrefab, target, radius, roomParent);
            AudioManager.PlaySfx(GameSfx.ToadSpitPoison);
        }

        if (toadVisual == null)
        {
            float t = 0f;
            const float recoilTime = 0.18f;
            while (t < recoilTime && !isDead)
            {
                float k = 1f - t / recoilTime;
                SetVisualScale(new Vector3(1f - 0.2f * k, 1f + 0.25f * k, 1f));
                t += Time.deltaTime;
                yield return null;
            }
            ResetVisual();
        }

        yield return new WaitForSeconds(afterSpitRecovery);
    }

    private void SpawnSlimeWarning(Vector3 position, float radius, Transform roomParent)
    {
        if (slimeWarningPrefab == null) return;

        GameObject warning = Instantiate(slimeWarningPrefab, position, Quaternion.identity);
        ScaleSpriteToDiameter(warning.transform, warning.GetComponentInChildren<SpriteRenderer>(), radius * 2f);
        if (roomParent != null) warning.transform.SetParent(roomParent, true);

        PoisonWarning warningScript = warning.GetComponent<PoisonWarning>();
        if (warningScript != null) warningScript.Play(slimeFlightTime);

        Destroy(warning, slimeFlightTime + 0.1f);
    }

    // ───── Tells / visual ─────

    // jerky = false: ondulación rara (lengua). jerky = true: sacudones bruscos (moco).
    private IEnumerator MouthTell(float duration, bool jerky)
    {
        float t = 0f, nextJerk = 0f, jerkRotation = 0f;
        Vector3 jerkScale = Vector3.one;

        while (t < duration && !isDead)
        {
            if (visual != null && toadVisual == null)
            {
                if (jerky)
                {
                    if (t >= nextJerk)
                    {
                        nextJerk = t + Random.Range(0.06f, 0.12f);
                        float s = Random.Range(-0.18f, 0.18f);
                        jerkScale = new Vector3(1f + s, 1f - s, 1f);
                        jerkRotation = Random.Range(-12f, 12f);
                    }
                    SetVisualScale(jerkScale);
                    visual.localRotation = baseVisualRot * Quaternion.Euler(0f, 0f, jerkRotation);
                }
                else
                {
                    float wobble = Mathf.Sin(t * 22f) * 0.08f;
                    float gulp = Mathf.Sin(t * 9f) * 0.06f;
                    SetVisualScale(new Vector3(1f + wobble, 1f - wobble + gulp, 1f));
                    visual.localRotation = baseVisualRot * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 13f) * 5f);
                }
            }
            t += Time.deltaTime;
            yield return null;
        }
        ResetVisual();
    }

    private void SetVisualScale(Vector3 multiplier)
    {
        if (visual != null) visual.localScale = Vector3.Scale(baseVisualScale, multiplier);
    }

    private void ResetVisual()
    {
        if (visual == null) return;
        visual.localPosition = baseVisualPos;
        visual.localScale = baseVisualScale;
        visual.localRotation = baseVisualRot;
    }

    private void Face(Vector2 direction)
    {
        if (direction.sqrMagnitude < 0.0001f) return;

        Vector2 facing = Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
            ? new Vector2(Mathf.Sign(direction.x), 0f)
            : new Vector2(0f, Mathf.Sign(direction.y));

        AnimFloat("MoveX", facing.x);
        AnimFloat("MoveY", facing.y);

        if (toadVisual != null)
            toadVisual.SetFacing(facing);
        else if (flipSpriteHorizontally && visualRenderer != null && facing.x != 0f)
            visualRenderer.flipX = facing.x < 0f;
    }

    LineRenderer tongueWarning;

    private void ShowTongueWarning(Vector2 origin, float angleRad, float length)
    {
        if (tongueWarning == null)
        {
            GameObject marker = new GameObject("TongueWarning");
            tongueWarning = marker.AddComponent<LineRenderer>();
            tongueWarning.useWorldSpace = true;
            tongueWarning.positionCount = 2;
            tongueWarning.startWidth = 0.14f;
            tongueWarning.endWidth = 0.14f;
            tongueWarning.numCapVertices = 4;
            tongueWarning.sortingOrder = 30;
            tongueWarning.material = new Material(Shader.Find("Sprites/Default"));
            Color red = new Color(1f, 0.12f, 0.12f, 0.9f);
            tongueWarning.startColor = red;
            tongueWarning.endColor = red;
        }

        Vector2 direction = new Vector2(Mathf.Cos(angleRad), Mathf.Sin(angleRad));
        tongueWarning.enabled = true;
        tongueWarning.SetPosition(0, origin);
        tongueWarning.SetPosition(1, origin + direction * length);
    }

    private void HideTongueWarning()
    {
        if (tongueWarning != null)
            tongueWarning.enabled = false;
    }

    private bool IsPlayerDashing()
    {
        if (player == null)
            return false;

        PlayerDash dash = player.GetComponent<PlayerDash>();
        return dash != null && dash.IsDashing;
    }

    private bool centerPinned;
    private RigidbodyType2D bodyTypeBeforePin;

    private void PinToCenter(Vector2 center)
    {
        if (rb == null)
            return;

        bodyTypeBeforePin = rb.bodyType;
        centerPinned = true;
        rb.linearVelocity = Vector2.zero;
        rb.bodyType = RigidbodyType2D.Kinematic;
        AlignBodyCollider(true);
        HoldCenterPin(center);
    }

    private void HoldCenterPin(Vector2 center)
    {
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.position = center;
        }

        transform.position = center;
    }

    private void ReleaseCenterPin()
    {
        if (!centerPinned || rb == null)
            return;

        centerPinned = false;
        AlignBodyCollider(false);
        rb.bodyType = bodyTypeBeforePin;
        rb.linearVelocity = Vector2.zero;
    }

    private Vector2 savedBodyOffset;
    private bool bodyOffsetSaved;

    private void SetBodyDamageable(bool value)
    {
        if (enemyHealth != null)
            enemyHealth.SetDamageable(value);
    }

    private void AlignBodyCollider(bool toSprite)
    {
        if (bodyCollider is not CircleCollider2D circle || visual == null)
            return;

        if (toSprite)
        {
            savedBodyOffset = circle.offset;
            bodyOffsetSaved = true;
            circle.offset = visual.localPosition;
            return;
        }

        if (bodyOffsetSaved)
            circle.offset = savedBodyOffset;
    }

    private void SpawnLandingShockwave(Vector2 center)
    {
        float radius = Mathf.Max(0.2f, landingDamageRadiusTiles * tileSize);
        GameObject ringObject = new GameObject("ToadLandingShockwave");
        ringObject.transform.position = center;
        if (transform.parent != null)
            ringObject.transform.SetParent(transform.parent, true);

        LineRenderer ring = ringObject.AddComponent<LineRenderer>();
        ring.useWorldSpace = false;
        ring.loop = true;
        ring.positionCount = 40;
        ring.widthMultiplier = 0.11f;
        ring.numCapVertices = 4;
        ring.sortingOrder = 6;
        ring.material = new Material(Shader.Find("Sprites/Default"));
        StartCoroutine(ExpandLandingRing(ring, radius));
    }

    private static IEnumerator ExpandLandingRing(LineRenderer ring, float radius)
    {
        const int count = 40;
        const float duration = 0.34f;
        float t = 0f;
        Color color = new Color(0.72f, 0.95f, 0.38f, 0.9f);

        while (t < duration && ring != null)
        {
            float k = t / duration;
            float current = Mathf.Lerp(radius * 0.2f, radius, 1f - (1f - k) * (1f - k));
            color.a = 0.9f * (1f - k);
            ring.startColor = color;
            ring.endColor = color;

            for (int i = 0; i < count; i++)
            {
                float angle = i / (float)count * Mathf.PI * 2f;
                ring.SetPosition(i, new Vector3(Mathf.Cos(angle) * current, Mathf.Sin(angle) * current, 0f));
            }

            t += Time.deltaTime;
            yield return null;
        }

        if (ring != null)
            Destroy(ring.gameObject);
    }
    private void PlaceShadowUnderFeet()
    {
        if (shadow == null || visual == null)
            return;

        // Los pies del sprite quedan un poco debajo del centro del cuadro.
        float feet = 0.36f * Mathf.Abs(visual.localScale.y);
        Vector3 shadowPos = shadow.localPosition;
        shadowPos.y = visual.localPosition.y - feet;
        shadow.localPosition = shadowPos;

        SpriteRenderer shadowRenderer = shadow.GetComponent<SpriteRenderer>();
        if (shadowRenderer != null && visualRenderer != null)
            shadowRenderer.sortingOrder = visualRenderer.sortingOrder - 2;
    }

    private IEnumerator TongueSpinAttack()
    {
        Vector2 center = RoomCenter(out float reach);
        Vector2 aim = player != null ? (Vector2)player.position - center : Vector2.right;
        if (aim.sqrMagnitude < 0.01f)
            aim = Vector2.right;
        float angle = Mathf.Atan2(aim.y, aim.x);
        const float spinSign = -1f;
        Vector2 anchor = TornadoAnchor(center);

        yield return LeapTo(anchor, playTornadoIntro: true, warningAngle: angle, warningLength: reach);
        HideTongueWarning();
        if (isDead)
            yield break;

        PinToCenter(anchor);
        if (toadVisual != null)
            toadVisual.PlayTornadoLoop();
        SetBodyDamageable(false);

        const float secondsPerTurn = 3.9f;
        float omega = (Mathf.PI * 2f) / secondsPerTurn;
        float spun = 0f;
        const float fullSpin = Mathf.PI * 2f * 3f;
        AudioManager.PlayLoop(GameSfx.ToadWhirlwind);

        if (tongue != null)
            tongue.Place(anchor, angle, reach);

        while (spun < fullSpin && !isDead)
        {
            HoldCenterPin(anchor);
            TryContactDamage();

            float step = omega * Time.deltaTime;
            spun += step;
            angle += step * spinSign;
            if (tongue != null)
            {
                tongue.Place(anchor, angle, reach);
                if (player != null && !IsPlayerDashing())
                    tongue.TryDamage(player.position, 0.45f, 1);
            }

            yield return null;
        }

        AudioManager.StopLoop(GameSfx.ToadWhirlwind);
        ReleaseCenterPin();
        SetBodyDamageable(true);

        if (tongue != null)
            tongue.Hide();

        if (toadVisual != null)
            toadVisual.PlayIdle();

        float stun = 0f;
        while (stun < 3f && !isDead)
        {
            if (visual != null)
                visual.localRotation = baseVisualRot * Quaternion.Euler(0f, 0f, Mathf.Sin(stun * 10f) * 10f);
            stun += Time.deltaTime;
            yield return null;
        }

        if (visual != null)
            visual.localRotation = baseVisualRot;
    }

    private Vector2 TornadoAnchor(Vector2 roomCenter)
    {
        if (visual == null)
            return roomCenter;

        // El dibujo cuelga debajo del cuerpo. Lo subo para que el torbellino quede en el centro.
        return roomCenter - (Vector2)visual.localPosition + Vector2.up * 0.8f;
    }

    private IEnumerator LeapTo(Vector2 target, bool playTornadoIntro = false, float warningAngle = 0f, float warningLength = 0f)
    {
        Vector2 start = rb.position;
        Vector2 delta = target - start;
        Face(delta);

        float hopTime = 0.85f;
        if (playTornadoIntro && toadVisual != null)
            hopTime = Mathf.Max(0.85f, toadVisual.PlayTornadoIntro());
        else if (toadVisual != null)
            toadVisual.PlayHop(delta, hopTime);

        SetAirborne(true);
        const float warningLead = 0.4f;
        bool warned = false;
        float t = 0f;
        while (t < hopTime && !isDead)
        {
            HoldTravel(start, target, t / hopTime);
            if (playTornadoIntro && !warned && hopTime - t <= warningLead)
            {
                ShowTongueWarning(target, warningAngle, warningLength);
                warned = true;
            }

            t += Time.deltaTime;
            yield return null;
        }

        HoldTravel(start, target, 1f);
        SetAirborne(false);
        AudioManager.PlaySfx(GameSfx.ToadLand);
        if (!playTornadoIntro && toadVisual != null)
            toadVisual.PlayIdle();
    }

    private void HoldTravel(Vector2 start, Vector2 target, float k)
    {
        Vector2 pos = Vector2.Lerp(start, target, Mathf.Clamp01(k));
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.MovePosition(pos);
        }
        transform.position = pos;
    }

    private Vector2 RoomCenter(out float reach)
    {
        reach = 8f;
        RoomInstance room = GetComponentInParent<RoomInstance>();
        if (room == null)
            return rb != null ? rb.position : (Vector2)transform.position;

        bool any = false;
        Bounds bounds = new Bounds(room.transform.position, Vector3.zero);
        Renderer[] renderers = room.GetComponentsInChildren<Renderer>();
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null || renderers[i].transform.IsChildOf(transform))
                continue;

            if (!any)
            {
                bounds = renderers[i].bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(renderers[i].bounds);
            }
        }

        if (!any)
            return rb != null ? rb.position : (Vector2)transform.position;

        Vector2 center = bounds.center;
        reach = Mathf.Clamp(bounds.extents.magnitude, 6f, 16f);
        return center;
    }

    private static void ScaleSpriteToDiameter(Transform root, SpriteRenderer sr, float diameter)
    {
        if (root == null || sr == null || sr.sprite == null) return;
        float currentWidth = sr.sprite.bounds.size.x * Mathf.Abs(sr.transform.lossyScale.x);
        if (currentWidth <= 0.0001f) return;
        root.localScale *= diameter / currentWidth;
    }

    // ───── Animator (solo setea parámetros que existen) ─────

    private void CacheAnimatorParams()
    {
        animatorParams.Clear();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (AnimatorControllerParameter p in animator.parameters) animatorParams.Add(p.name);
    }

    private void AnimTrigger(string n)
    {
        if (animator != null && animatorParams.Contains(n)) animator.SetTrigger(n);
    }

    private void AnimBool(string n, bool v)
    {
        if (animator != null && animatorParams.Contains(n)) animator.SetBool(n, v);
    }

    private void AnimFloat(string n, float v) { if (animator != null && animatorParams.Contains(n)) animator.SetFloat(n, v); }

    // ───── Muerte ─────

    private void StopMovement()
    {
        if (rb == null) return;
        rb.linearVelocity = Vector2.zero;
        rb.angularVelocity = 0f;
    }

    private void HandleDeath()
    {
        StopBoss();
        if (tongue != null) tongue.ForceRelease(); // si muere arrastrando al jugador, le devuelve el control
        if (isAirborne) SetAirborne(false);

        ResetVisual();
        StopMovement();
        AnimBool("InAir", false);
        AnimBool("MouthWiggle", false);
        AnimBool("TongueOut", false);

        if (toadVisual != null) toadVisual.PlayDeath();

        OpenRoomAfterDefeat();
    }

    protected override void StopBoss()
    {
        AudioManager.StopLoop(GameSfx.ToadWhirlwind);
        base.StopBoss();
    }

    private Transform FindRoomParent()
    {
        RoomInstance room = GetComponentInParent<RoomInstance>();
        return room != null ? room.transform : transform.parent;
    }

    // seleccioná el sapo en la escena para ver los rangos
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.3f, 0.6f);   // rosa: distancia mínima para la lengua
        Gizmos.DrawWireSphere(transform.position, tongueMinDistanceTiles * tileSize);

        Gizmos.color = new Color(0.4f, 1f, 0.3f);   // verde: tamaño del charco de baba
        Gizmos.DrawWireSphere(transform.position, slimeRadiusTiles * tileSize);
    }
}
