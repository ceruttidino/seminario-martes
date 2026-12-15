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
    [SerializeField] private float slimeRadiusTiles = 5f;
    [SerializeField] private float slimeTellDuration = 0.7f;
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
        AudioManager.PlayLoop(GameSfx.ToadIdle);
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

            if (toadVisual == null && visual != null)
            {
                float height = 4f * hopHeight * k * (1f - k);
                visual.localPosition = baseVisualPos + Vector3.up * height;
                SetVisualScale(new Vector3(0.85f, 1.2f, 1f));
            }
            if (shadow != null)
            {
                float height = 4f * hopHeight * k * (1f - k);
                shadow.localScale = baseShadowScale * Mathf.Lerp(1f, 0.6f, hopHeight > 0f ? height / hopHeight : 0f);
            }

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

    private void TryLandingDamage(Vector2 landPosition)
    {
        if (player == null) return;

        float distance = Vector2.Distance(landPosition, player.position);
        if (distance > landingDamageRadiusTiles * tileSize) return;

        if (landingDamage > 0)
            BossPlayerUtils.DamagePlayer(player.gameObject, landingDamage);

        PushPlayerOut(landPosition);
    }

    private void TryContactDamage()
    {
        if (player == null || contactDamage <= 0 || isAirborne) return;

        float range = GetBodyRadius() + contactRangeTiles * tileSize;
        if (Vector2.Distance(rb.position, player.position) <= range)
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

        yield return MouthTell(slimeTellDuration, jerky: true);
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
        rb.bodyType = bodyTypeBeforePin;
        rb.linearVelocity = Vector2.zero;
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
        yield return LeapTo(center);
        if (isDead) yield break;

        float intro = toadVisual != null ? toadVisual.PlayTornadoIntro() : 0.5f;
        PinToCenter(center);
        float waited = 0f;
        while (waited < intro && !isDead)
        {
            HoldCenterPin(center);
            TryContactDamage();
            waited += Time.deltaTime;
            yield return null;
        }
        if (isDead)
        {
            ReleaseCenterPin();
            yield break;
        }

        if (toadVisual != null)
            toadVisual.PlayTornadoLoop();

        Vector2 origin = center;
        Vector2 toPlayer = player != null ? (Vector2)player.position - origin : Vector2.right;
        if (toPlayer.sqrMagnitude < 0.01f)
            toPlayer = Vector2.right;

        float angle = Mathf.Atan2(toPlayer.y, toPlayer.x);
        float spinSign = 1f;
        Rigidbody2D playerBody = player != null ? player.GetComponent<Rigidbody2D>() : null;
        if (playerBody != null && playerBody.linearVelocity.sqrMagnitude > 0.2f)
        {
            Vector2 velocity = playerBody.linearVelocity;
            float side = toPlayer.x * velocity.y - toPlayer.y * velocity.x;
            spinSign = side >= 0f ? 1f : -1f;
        }

        // Una vuelta en poco más de un segundo: si va a la velocidad de caminar, se esquiva sin dash.
        const float secondsPerTurn = 1.15f;
        float omega = (Mathf.PI * 2f) / secondsPerTurn;
        float spun = 0f;
        const float fullSpin = Mathf.PI * 2f * 3f;
        AudioManager.PlaySfx(GameSfx.ToadWhirlwind);

        if (tongue != null)
            tongue.Place(origin, angle, reach);

        while (spun < fullSpin && !isDead)
        {
            HoldCenterPin(center);
            TryContactDamage();

            float step = omega * Time.deltaTime;
            spun += step;
            angle += step * spinSign;
            if (tongue != null)
            {
                tongue.Place(center, angle, reach);
                if (player != null)
                    tongue.TryDamage(player.position, 0.45f, 1);
            }

            yield return null;
        }

        ReleaseCenterPin();

        if (tongue != null)
            tongue.Hide();

        if (toadVisual != null)
            toadVisual.PlayIdle();

        float stun = 0f;
        while (stun < 5f && !isDead)
        {
            if (visual != null)
                visual.localRotation = baseVisualRot * Quaternion.Euler(0f, 0f, Mathf.Sin(stun * 10f) * 10f);
            stun += Time.deltaTime;
            yield return null;
        }

        if (visual != null)
            visual.localRotation = baseVisualRot;
    }

    private IEnumerator LeapTo(Vector2 target)
    {
        Vector2 start = rb.position;
        Vector2 delta = target - start;
        Face(delta);
        const float hopTime = 0.85f;
        if (toadVisual != null)
            toadVisual.PlayHop(delta, hopTime);

        SetAirborne(true);
        float t = 0f;
        while (t < hopTime && !isDead)
        {
            rb.MovePosition(Vector2.Lerp(start, target, t / hopTime));
            t += Time.deltaTime;
            yield return null;
        }

        rb.position = target;
        transform.position = target;
        SetAirborne(false);
        AudioManager.PlaySfx(GameSfx.ToadLand);
        if (toadVisual != null)
            toadVisual.PlayIdle();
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
        AudioManager.StopLoop();

        OpenRoomAfterDefeat();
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
