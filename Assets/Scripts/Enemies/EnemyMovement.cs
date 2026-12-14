using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Tilemaps;

public class EnemyMovement : MonoBehaviour, IMovement
{
    [SerializeField] private float speed = 3f;
    public float Speed => speed;
    private Rigidbody2D rb;
    private HitReaction hitReaction;

    [SerializeField] private Animator animator;
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Header("Obstacle Avoidance")]
    [Tooltip("Capas solidas (paredes, piedras, bolsas de basura, etc.) que el enemigo esquiva en vez de empujar contra ellas. Los triggers (puertas, zonas de interaccion) se ignoran siempre, sin importar la capa.")]
    [SerializeField] private LayerMask obstacleLayers = 1089; // Default + Trash + Wall
    [Tooltip("Radio del sondeo circular usado para detectar obstaculos por delante.")]
    [SerializeField] private float avoidanceRadius = 0.3f;
    [Tooltip("Distancia hacia adelante que se sondea antes de moverse.")]
    [SerializeField] private float avoidanceLookahead = 0.6f;

    [Header("Stuck Escape")]
    [Tooltip("Si el enemigo intenta moverse pero avanza menos que esto en StuckTimeWindow segundos, se lo considera trabado (tipico entre grupos de rocas) y se fuerza una direccion de escape distinta a la habitual.")]
    [SerializeField] private float stuckDistanceThreshold = 0.15f;
    [SerializeField] private float stuckTimeWindow = 0.4f;
    [SerializeField] private float escapeDuration = 0.5f;

    [Header("Bounce")]
    [Tooltip("Solo para enemigos que rebotan (caracol): choca contra los colliders físicos de obstacleLayers aunque no estén en el NavMesh.")]
    [SerializeField] private bool bounceOffPhysicsObstacles = false;

    [Header("Cuerpos (otros enemigos y jugador)")]
    [Tooltip("Velocidad a la que el jugador empuja a este enemigo cuando camina contra él (unidades/seg). 0 = no se deja empujar. Jefes y topo nunca se empujan.")]
    [SerializeField] private float playerPushSpeed = 1.5f;

    private static readonly float[] AvoidanceProbeAngles =
        {
            0f, 20f, -20f, 40f, -40f, 60f, -60f, 80f, -80f,
            100f, -100f, 120f, -120f, 140f, -140f, 160f, -160f, 180f
        };

    private static readonly RaycastHit2D[] AvoidanceHitBuffer = new RaycastHit2D[1];
    private static readonly RaycastHit2D[] SlideHitBuffer = new RaycastHit2D[8]; // NUEVO
    private const float SlideSkin = 0.03f; // NUEVO: distancia que el golpe deja entre el cuerpo y la piedra/pared
    private readonly Collider2D[] overlapBuffer = new Collider2D[8];

    private ContactFilter2D obstacleFilter;
    private Vector2 lastFacingDirection = Vector2.down;

    private Vector2 stuckWindowStartPos;
    private float stuckWindowTimer;
    private float escapeTimer;
    private float escapeAngleJitter;

    private Vector2 cachedPathStep;
    private Vector2 lastPathGoal;
    private float nextRepathTime;
    private Vector2 smoothedDirection;
    private bool hasSmoothedDirection;
    private bool hasExplicitGoal;
    private Vector2 explicitGoal;

    // El NavMeshAgent solo calcula el camino y el obstacle avoidance. No mueve el transform:
    // updatePosition queda en false y el paso se aplica a mano, recortado a la malla.
    // Un Rigidbody dinamico pisa ese resultado (por eso el agente va en kinematic).
    private NavMeshAgent agent;
    private Vector2 pendingDirection;
    private float pendingSpeed;
    private bool reportWalls;
    private int moveStamp = -1;
    private bool wasBlocked;
    private Vector2 separation;
    private Vector2 pendingGoal;
    private bool pendingGoalValid;
    private int wallSlideSign = 1;
    private float bodyRadius = 0.32f;
    // La rata tiene una hoja por dirección: no se espeja, y el blend solo recibe un eje (arriba, abajo, izquierda o derecha).
    private bool directionalSheets;
    // Rata y búho rodean las piedras por la malla. El resto sigue con el agente de antes.
    private bool steerAroundRocks;

    private Vector2 slideVelocity;
    private float slideTimer;
    private float slideDuration;

    // vacíos. La grilla de la room ya sabe dónde hay tiles de vacío (es la misma que usa el player).
    private RoomPathGrid roomGrid;
    private bool roomGridSearched;
    // Ahora se busca con el radio normal del NavMesh y esto es la distancia PLANA (X/Y) máxima aceptada.
    private const float SafeGroundTolerance = 0.1f;

    // cuerpos. Los enemigos son Kinematic y la física de Unity no frena a dos Kinematic entre sí,
    // así que cada enemigo revisa en su propio paso que no se meta en otro enemigo ni en el jugador.
    private static readonly List<EnemyMovement> activeBodies = new List<EnemyMovement>();
    private const float EnemySpacingFactor = 0.85f;   // los círculos de cuerpo son generosos: se achican un poco entre enemigos
    private const float MaxEnemyCorrection = 0.12f;   // cuánto se puede correr por paso al separarse de otro enemigo
    private const float PlayerSkin = 0.02f;
    private const float UnstuckFromPlayerSpeed = 4f;  // si quedó encimado con el jugador (por ejemplo al terminar un dash)
    private const float PushContactDistance = 0.06f;  // distancia real entre colliders para contar como "tocándose"

    private Collider2D[] bodyColliders;
    private float collisionRadius = 0.3f;
    private Vector2 bodyOffset;
    // Jefes y topo: no se corren por nadie (los demás los rodean) y el jugador no los empuja.
    private bool isHeavy;

    // datos del jugador, compartidos por todos los enemigos
    private static Rigidbody2D playerBody;
    private static Collider2D[] playerColliders;
    private static PlayerDash playerDash;
    private static PlayerMovement playerMovement;
    private static PlayerHealth playerHealth;
    private static float playerRadius;
    private static Vector2 playerOffset;
    private static float nextPlayerSearch; // antes 0.25: dejaba el centro afuera de la malla, sobre el vacío

    /// <summary>Velocidad de mundo de este frame. La animacion la lee aca: el Rigidbody queda en cero a proposito.</summary>
    public Vector2 Velocity { get; private set; }

    public Vector2 Facing => lastFacingDirection;

    public bool IsSliding => slideTimer > 0f;

    // Margen que la malla deja alrededor de piedras, paredes y vacíos (el radio con que se bakeó)
    private static float NavClearance =>
        DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady
            ? DungeonNavMesh.Instance.AgentRadius
            : RoomNavMeshBuild.MinEnemyClearance;

    // UN solo radio para preguntar "¿el cuerpo pisa una piedra?". Antes había 0.72, 0.55 y 0.92 mezclados:
    // salía a un lugar "libre" según uno y seguía "adentro" según otro, y temblaba enganchado.
    // Siempre es un poco menor que el margen de la malla, así el borde de la malla nunca cuenta como "adentro".
    private float RockProbeRadius => Mathf.Min(bodyRadius, NavClearance) * 0.85f;

    // Mismo criterio para los sondeos físicos (rebote del caracol y HasClearPath)
    private float PhysicsProbeRadius => Mathf.Min(avoidanceRadius, NavClearance * 0.85f);

    // NUEVO: radio del cuerpo para el knockback. Vale para TODOS los enemigos (bodyRadius solo se mide en los que
    // rodean piedras) y nunca supera el margen de la malla, así el borde de la malla no cuenta como choque.
    private float SlideProbeRadius => Mathf.Min(collisionRadius, NavClearance) * 0.85f;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        hitReaction = GetComponent<HitReaction>();

        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (spriteRenderer == null)
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
        }

        // Las puertas son triggers en capa Wall: si las contamos, los enemigos las "esquivan" y no cruzan.
        obstacleLayers = LayerMask.GetMask("Default", "Trash", "Wall");
        if (obstacleLayers.value == 0)
            obstacleLayers = 1089;

        obstacleFilter = new ContactFilter2D();
        obstacleFilter.useTriggers = false;
        obstacleFilter.SetLayerMask(obstacleLayers);

        stuckWindowStartPos = rb != null ? rb.position : (Vector2)transform.position;

        // cuerpo para chocar con otros enemigos y con el jugador (todos los enemigos, no solo los que rodean piedras)
        bodyColliders = CollectSolidColliders();
        collisionRadius = MeasureBodyRadius();

        // La rata y el búho se traban contra las piedras con el agente chico.
        // Los dos rodean por una esquina libre. El resto conserva el recorrido anterior.
        // la hormiga también. El NavMesh está bakeado con un radio diminuto (0.02), así que con el agente
        // el CENTRO de la hormiga podía llegar al borde de la piedra y medio cuerpo quedaba adentro (parecía que la
        // atravesaba). Este modo mide el cuerpo real y lo mantiene afuera de las piedras.
        directionalSheets = GetComponent<RegeneratingRat>() != null;
        steerAroundRocks = directionalSheets
                           || GetComponent<VanishingOwl>() != null
                           || GetComponent<HungryAnt>() != null
                           || GetComponent<SlimeTrailSpawner>() != null;
        if (steerAroundRocks)
        {
            bodyRadius = MeasureBodyRadius();
            NavMeshAgent existing = GetComponent<NavMeshAgent>();
            if (existing != null)
                existing.enabled = false;
        }
        else
        {
            ConfigureAgent();
        }
    }

    private void ConfigureAgent()
    {
        agent = GetComponent<NavMeshAgent>();
        if (agent == null)
            agent = gameObject.AddComponent<NavMeshAgent>();

        agent.enabled = false;
        agent.updatePosition = false;
        agent.updateRotation = false;
        agent.updateUpAxis = false;
        agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
        agent.autoBraking = false;
        agent.autoRepath = true;
        agent.angularSpeed = 0f;
        agent.acceleration = 80f;
        agent.stoppingDistance = 0.05f;
        agent.baseOffset = 0f;
        agent.height = 1f;
        agent.radius = 0.02f;
    }

    private float MeasureBodyRadius()
    {
        float radius = 0.28f;
        Collider2D[] cols = GetComponents<Collider2D>();
        for (int i = 0; i < cols.Length; i++)
        {
            Collider2D col = cols[i];
            if (col == null || col.isTrigger)
                continue;

            radius = Mathf.Max(radius, col.bounds.extents.x, col.bounds.extents.y);
        }

        return Mathf.Clamp(radius, 0.2f, 0.55f);
    }

    private void Start()
    {
        // Despues de EnemyBodyCollision.Awake: el cuerpo no puede seguir siendo dinamico
        // si el recorrido lo marca el NavMesh. Un dinamico y el avoidance se pelean la posicion.
        if (rb != null && GetComponent<BossBase>() == null)
        {
            rb.bodyType = RigidbodyType2D.Kinematic;
            rb.gravityScale = 0f;
            rb.linearVelocity = Vector2.zero;
            rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        }

        // HitReaction ya decidió en su Awake si es inmune al knockback (jefes y topo)
        isHeavy = GetComponent<BossBase>() != null || (hitReaction != null && hitReaction.IsKnockbackImmune);
        bodyOffset = ComputeBodyOffset();
    }

    private void OnEnable()
    {
        if (!activeBodies.Contains(this))
            activeBodies.Add(this);
    }

    private void OnDisable()
    {
        activeBodies.Remove(this);
    }

    public void Move(Vector2 direction)
    {
        Move(direction, speed, true);
    }

    public void Move(Vector2 direction, float speedOverride)
    {
        Move(direction, speedOverride, true);
    }

    public void Move(Vector2 direction, float speedOverride, bool avoidObstacles)
    {
        // Mientras esta aturdido no persigue. El golpe, si lo hay, lo mueve BeginKnockback por posicion.
        if (hitReaction != null && hitReaction.IsStunned)
        {
            pendingDirection = Vector2.zero;
            Velocity = Vector2.zero;
            moveStamp = -1;
            if (rb != null)
                rb.linearVelocity = Vector2.zero;
            if (animator != null)
                animator.SetFloat("AnimSpeed", 0f);
            return;
        }

        if (IsSliding)
        {
            if (animator != null)
                animator.SetFloat("AnimSpeed", 0f);
            return;
        }

        Vector2 steered = direction;
        bool navReady = DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady;
        Vector2 from = rb != null ? rb.position : (Vector2)transform.position;
        pendingGoalValid = false;

        if (steerAroundRocks && avoidObstacles && navReady && direction.sqrMagnitude > 0.0001f)
        {
            Vector2 goal = hasExplicitGoal
                ? explicitGoal
                : from + direction.normalized * 4f;

            if (DungeonNavMesh.TryGetSteerTarget(from, goal, out Vector2 steerPoint))
            {
                Vector2 toSteer = steerPoint - from;
                if (toSteer.sqrMagnitude > 0.0004f)
                    steered = toSteer.normalized * Mathf.Max(direction.magnitude, 0.01f);

                pendingGoal = steerPoint;
                pendingGoalValid = true;
            }
            else
            {
                steered = ApplyPathfinding(direction);
            }
        }
        else if (avoidObstacles && navReady && TryAgentDirection(direction, speedOverride, out Vector2 agentDirection))
        {
            steered = agentDirection;
        }
        else if (avoidObstacles)
        {
            steered = ApplyPathfinding(direction);
        }

        if (!navReady)
        {
            steered = SmoothDirection(steered);
            if (avoidObstacles && IsImmediatelyBlocked(steered))
                steered = ApplyObstacleAvoidance(steered);
        }

        pendingDirection = steered;
        pendingSpeed = speedOverride;
        reportWalls = !avoidObstacles;
        moveStamp = Time.frameCount;
        Velocity = steered.sqrMagnitude > 0.0001f ? steered.normalized * speedOverride : Vector2.zero;

        if (rb != null)
            rb.linearVelocity = Vector2.zero;

        UpdateAnimator(steered);

        if (avoidObstacles)
            UpdateStuckTracking(direction);
    }

    /// <summary>
    /// Golpe: un desplazamiento en el mundo, recortado a la malla. No se escribe linearVelocity.
    /// </summary>
    public void BeginKnockback(Vector2 worldVelocity, float duration)
    {
        if (worldVelocity.sqrMagnitude < 0.0001f || duration <= 0f)
            return;

        slideVelocity = worldVelocity;
        slideDuration = duration;
        slideTimer = duration;
        pendingDirection = Vector2.zero;
        Velocity = Vector2.zero;

        if (rb != null)
            rb.linearVelocity = Vector2.zero;

        if (agent != null && agent.enabled && agent.isOnNavMesh)
            agent.ResetPath();
    }

    /// <summary>Separacion entre enemigos, sumada al paso de este fixed frame (no es una fuerza del Rigidbody).</summary>
    public void AddSeparation(Vector2 offset)
    {
        separation += offset;
    }

    private void FixedUpdate()
    {
        if (rb == null)
            return;

        if (slideTimer > 0f)
        {
            ApplySlide();
            return;
        }

        if (Time.frameCount - moveStamp > 1)
        {
            pendingDirection = Vector2.zero;
            Velocity = Vector2.zero;
        }

        ApplyPlanarStep(pendingDirection, pendingSpeed, reportWalls);
    }

    private void ApplySlide()
    {
        // si ya está sobre un vacío o fuera de la malla, primero vuelve a piso firme
        if (TryRescueToSafeGround(rb.position, out Vector2 rescued))
        {
            slideTimer = 0f;
            PlaceAt(rescued);
            return;
        }

        float duration = Mathf.Max(0.05f, slideDuration);
        slideTimer -= Time.fixedDeltaTime;

        float t = 1f - Mathf.Clamp01(slideTimer / duration);
        float strength = (1f - t) * (1f - t);
        Vector2 delta = slideVelocity * strength * Time.fixedDeltaTime;

        Vector2 from = rb.position;
        Vector2 desired = from + delta;
        Vector2 next = desired;
        bool blocked = false;

        if (DungeonNavMesh.ClampStep(from, desired, out Vector2 clamped, out _, out blocked))
            next = clamped;

        if (blocked)
            slideTimer = 0f;

        // NUEVO: además de la malla, el golpe choca de verdad contra los colliders de piedras, bolsas y paredes.
        // La malla sola no alcanzaba: el empuje del golpe es rápido (hasta ~0.5 unidades por paso) y si algo no
        // estaba recortado en la malla, o la malla no estaba lista, el enemigo quedaba arriba de la piedra.
        if (TryCastAgainstSolids(from, next, out Vector2 stopAt))
        {
            next = stopAt;
            slideTimer = 0f;
        }

        // La malla es mas fina que el cuerpo. El golpe puede dejar el centro adentro de la piedra.
        if (steerAroundRocks)
        {
            Vector2 free = ExtrudeFromRocks(next);
            if ((free - next).sqrMagnitude > 0.0001f)
                slideTimer = 0f;
            next = free;
        }

        // un golpe tampoco lo mete adentro de otro enemigo ni del jugador: si choca un cuerpo, el empuje se corta
        Vector2 bodyNext = ApplyBodyRules(from, next, false, out bool bumped);
        if (bumped)
        {
            next = bodyNext;
            slideTimer = 0f;
            if (steerAroundRocks && BodyInsideRock(next))
                next = from;
        }

        // un golpe nunca lo puede dejar sobre un vacío ni fuera de la malla: se frena en el borde
        if (!IsSafeGround(next))
        {
            next = from;
            slideTimer = 0f;
        }

        rb.linearVelocity = Vector2.zero;
        rb.MovePosition(next);
        Velocity = (next - from) / Mathf.Max(0.0001f, Time.fixedDeltaTime);
        SyncAgent(next);
        separation = Vector2.zero;
    }

    private void ApplyPlanarStep(Vector2 steered, float speedOverride, bool reportWallHits)
    {
        rb.linearVelocity = Vector2.zero;

        Vector2 from = rb.position;

        // si ya está sobre un vacío o fuera de la malla (por lo que sea), vuelve al piso firme más cercano
        if (TryRescueToSafeGround(from, out Vector2 rescued))
        {
            separation = Vector2.zero;
            wasBlocked = false;
            PlaceAt(rescued);
            return;
        }

        if (steerAroundRocks)
        {
            Vector2 freed = ExtrudeFromRocks(from);
            if ((freed - from).sqrMagnitude > 0.0001f)
            {
                Vector2 push = separation;
                separation = Vector2.zero;
                if (push.sqrMagnitude > 0.0001f)
                {
                    Vector2 aside = Vector2.ClampMagnitude(push, 0.2f);
                    Vector2 pushed = freed + aside;
                    if (!TryGetOverlappedRock(pushed, RockProbeRadius, out _))
                        freed = pushed;
                }

                rb.MovePosition(freed);
                Velocity = Vector2.zero;
                wasBlocked = true;
                return;
            }
        }

        Vector2 extra = separation * 0.85f;
        separation = Vector2.zero;
        if (extra.magnitude > 0.22f)
            extra = extra.normalized * 0.22f;

        if (steered.sqrMagnitude < 0.0001f || speedOverride <= 0f)
        {
            if (extra.sqrMagnitude < 0.0001f)
            {
                wasBlocked = false;

                // quieto igual se corre si otro enemigo se le metió encima o si el jugador lo está empujando
                Vector2 settled = ApplyBodyRules(from, from, true, out bool moved);
                if (moved && IsValidBodyPosition(settled))
                {
                    rb.MovePosition(settled);
                    SyncAgent(settled);
                }

                Velocity = Vector2.zero;
                return;
            }

            steered = extra.normalized;
            speedOverride = extra.magnitude / Mathf.Max(0.0001f, Time.fixedDeltaTime);
            extra = Vector2.zero;
        }

        Vector2 desired = from + steered.normalized * speedOverride * Time.fixedDeltaTime + extra;
        Vector2 next = desired;
        Vector2 normal = Vector2.zero;
        bool blocked = false;
        bool handled = false;

        if (DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady)
            handled = DungeonNavMesh.ClampStep(from, desired, out next, out normal, out blocked);

        if (!handled)
            blocked = PhysicsClamp(from, desired, out next, out normal);

        else if (bounceOffPhysicsObstacles && reportWallHits
                 && PhysicsClamp(from, next, out Vector2 physNext, out Vector2 physNormal))
        {
            Vector2 moveDir = (next - from).sqrMagnitude > 0.000001f
                ? (next - from).normalized
                : steered.normalized;

            // Solo cuenta si la piedra está de frente. Si la roza de costado, sigue de largo.
            if (Vector2.Dot(physNormal, -moveDir) > 0.5f)
            {
                next = physNext;
                normal = Cardinal(physNormal); // el caracol vive en 4 direcciones: normal limpia
                blocked = true;
            }
        }
        // no meterse en otros enemigos ni en el jugador, y dejarse empujar un poco por el jugador
        next = ApplyBodyRules(from, next, true, out _);

        if (steerAroundRocks && !reportWallHits)
            next = KeepBodyOffObstacles(from, next, speedOverride);

        if (steerAroundRocks && BodyInsideRock(next))
            next = from;

        // nunca da un paso hacia un vacío ni afuera de la malla
        if (!IsSafeGround(next))
            next = from;

        rb.MovePosition(next);
        Velocity = (next - from) / Mathf.Max(0.0001f, Time.fixedDeltaTime);
        SyncAgent(next);

        if (reportWallHits && blocked && !wasBlocked && normal.sqrMagnitude > 0.0001f)
        {
            EnemyBehaviour behaviour = GetComponent<EnemyBehaviour>();
            if (behaviour != null)
                behaviour.OnWallHit(normal);
        }

        wasBlocked = blocked;
    }

    // ---------------- CUERPOS ----------------

    /// <summary>
    /// Aplica las reglas de cuerpos a un paso: separarse de otros enemigos, no avanzar dentro del jugador y,
    /// si 'allowPlayerPush', dejarse empujar por el jugador. El resultado se vuelve a recortar a la malla.
    /// </summary>
    private Vector2 ApplyBodyRules(Vector2 from, Vector2 next, bool allowPlayerPush, out bool changed)
    {
        Vector2 result = ResolveEnemyOverlaps(next);
        result = ResolvePlayer(from, result);
        if (allowPlayerPush)
            result = AddPlayerPush(result);

        changed = (result - next).sqrMagnitude > 0.000001f;
        return changed ? ClampToMesh(from, result) : next;
    }

    /// <summary>Entre dos enemigos comunes cada uno se corre la mitad; frente a un jefe o al topo, el común se corre todo.</summary>
    private Vector2 ResolveEnemyOverlaps(Vector2 next)
    {
        if (isHeavy || !HasSolidBody())
            return next;

        Vector2 center = next + bodyOffset;
        Vector2 correction = Vector2.zero;

        for (int i = 0; i < activeBodies.Count; i++)
        {
            EnemyMovement other = activeBodies[i];
            if (other == null || other == this || !other.HasSolidBody())
                continue;

            float minDist = (collisionRadius + other.collisionRadius) * EnemySpacingFactor;
            Vector2 delta = center - other.BodyCenter;
            float sqr = delta.sqrMagnitude;
            if (sqr >= minDist * minDist)
                continue;

            float dist = Mathf.Sqrt(sqr);
            Vector2 away = dist > 0.0001f ? delta / dist : FallbackDirection();
            float share = other.isHeavy ? 1f : 0.5f;
            correction += away * (minDist - dist) * share;
        }

        if (correction.sqrMagnitude < 0.000001f)
            return next;

        return next + Vector2.ClampMagnitude(correction, MaxEnemyCorrection);
    }

    /// <summary>
    /// El enemigo no avanza dentro del cuerpo del jugador: llega hasta el borde y se desliza alrededor.
    /// Solo frena SU movimiento: si es el jugador el que se le acerca, de eso se encarga AddPlayerPush.
    /// </summary>
    private Vector2 ResolvePlayer(Vector2 from, Vector2 next)
    {
        if (isHeavy || !HasSolidBody() || !PlayerBlocksEnemies())
            return next;

        Vector2 playerCenter = PlayerCenter;
        float minDist = collisionRadius + playerRadius + PlayerSkin;
        Vector2 fromCenter = from + bodyOffset;
        Vector2 nextCenter = next + bodyOffset;
        float oldDist = Vector2.Distance(fromCenter, playerCenter);

        Vector2 delta = nextCenter - playerCenter;
        float newDist = delta.magnitude;
        if (newDist >= minDist && oldDist >= minDist)
            return next;

        // Quedaron encimados de verdad (por ejemplo, el dash terminó adentro del enemigo): el enemigo se corre de a poco.
        if (oldDist < minDist && OverlapsPlayerColliders())
        {
            Vector2 escape = oldDist > 0.0001f ? (fromCenter - playerCenter) / oldDist : FallbackDirection();
            return from + escape * UnstuckFromPlayerSpeed * Time.fixedDeltaTime;
        }

        float allowed = Mathf.Min(minDist, oldDist);
        if (newDist >= allowed)
            return next;

        Vector2 dir = newDist > 0.0001f
            ? delta / newDist
            : (oldDist > 0.0001f ? (fromCenter - playerCenter) / oldDist : FallbackDirection());
        return playerCenter + dir * allowed - bodyOffset;
    }

    /// <summary>Si el jugador camina contra este enemigo (y lo está tocando), lo corre despacio en esa dirección.</summary>
    private Vector2 AddPlayerPush(Vector2 next)
    {
        if (isHeavy || playerPushSpeed <= 0f || !PlayerBlocksEnemies() || playerMovement == null)
            return next;

        if (playerMovement.IsActionLocked)
            return next;

        Vector2 input = playerMovement.MoveDirection;
        if (input.sqrMagnitude < 0.01f)
            return next;

        Vector2 toMe = (next + bodyOffset) - PlayerCenter;
        float dist = toMe.magnitude;
        if (dist < 0.0001f || dist > collisionRadius + playerRadius + 0.1f)
            return next;

        if (!TouchingPlayer())
            return next;

        Vector2 dir = toMe / dist;
        float pressing = Vector2.Dot(input.normalized, dir);
        if (pressing < 0.3f)
            return next;

        return next + dir * playerPushSpeed * pressing * Time.fixedDeltaTime;
    }

    private Vector2 ClampToMesh(Vector2 from, Vector2 to)
    {
        if (DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady
            && DungeonNavMesh.ClampStep(from, to, out Vector2 clamped, out _, out _))
            return clamped;

        return PhysicsClamp(from, to, out Vector2 physClamped, out _) ? physClamped : to;
    }

    private bool IsValidBodyPosition(Vector2 position)
    {
        if (steerAroundRocks && BodyInsideRock(position))
            return false;

        return IsSafeGround(position);
    }

    private Vector2 BodyCenter => (rb != null ? rb.position : (Vector2)transform.position) + bodyOffset;

    private bool HasSolidBody()
    {
        if (bodyColliders == null)
            return false;

        for (int i = 0; i < bodyColliders.Length; i++)
        {
            Collider2D col = bodyColliders[i];
            if (col != null && col.enabled && !col.isTrigger && col.gameObject.activeInHierarchy)
                return true;
        }

        return false;
    }

    private Collider2D[] CollectSolidColliders()
    {
        Collider2D[] all = GetComponents<Collider2D>();
        List<Collider2D> solids = new List<Collider2D>(all.Length);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && !all[i].isTrigger)
                solids.Add(all[i]);
        }

        return solids.ToArray();
    }

    // El collider puede no estar centrado en el pivot del sprite: el "centro del cuerpo" es el del collider.
    private Vector2 ComputeBodyOffset()
    {
        if (bodyColliders == null || bodyColliders.Length == 0)
            return Vector2.zero;

        Bounds bounds = bodyColliders[0].bounds;
        for (int i = 1; i < bodyColliders.Length; i++)
        {
            if (bodyColliders[i] != null)
                bounds.Encapsulate(bodyColliders[i].bounds);
        }

        Vector2 origin = rb != null ? rb.position : (Vector2)transform.position;
        return (Vector2)bounds.center - origin;
    }

    // Dos cuerpos exactamente en el mismo punto: cada enemigo sale para un lado distinto (según su id)
    private Vector2 FallbackDirection()
    {
        float angle = (GetInstanceID() & 1023) * 0.35f;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
    }

    private bool OverlapsPlayerColliders()
    {
        if (bodyColliders == null || playerColliders == null)
            return false;

        for (int i = 0; i < bodyColliders.Length; i++)
        {
            Collider2D mine = bodyColliders[i];
            if (mine == null || !mine.enabled)
                continue;

            for (int p = 0; p < playerColliders.Length; p++)
            {
                Collider2D theirs = playerColliders[p];
                if (theirs == null || !theirs.enabled)
                    continue;

                ColliderDistance2D distance = Physics2D.Distance(mine, theirs);
                if (distance.isValid && distance.isOverlapped)
                    return true;
            }
        }

        return false;
    }

    private bool TouchingPlayer()
    {
        if (bodyColliders == null || playerColliders == null)
            return false;

        for (int i = 0; i < bodyColliders.Length; i++)
        {
            Collider2D mine = bodyColliders[i];
            if (mine == null || !mine.enabled)
                continue;

            for (int p = 0; p < playerColliders.Length; p++)
            {
                Collider2D theirs = playerColliders[p];
                if (theirs == null || !theirs.enabled)
                    continue;

                ColliderDistance2D distance = Physics2D.Distance(mine, theirs);
                if (distance.isValid && distance.distance <= PushContactDistance)
                    return true;
            }
        }

        return false;
    }

    // ---------------- JUGADOR (compartido por todos los enemigos) ----------------

    private static Vector2 PlayerCenter => playerBody.position + playerOffset;

    /// <summary>El jugador cuenta como cuerpo sólido salvo durante el dash (lo atraviesa) o muerto.</summary>
    private static bool PlayerBlocksEnemies()
    {
        if (!TryGetPlayer())
            return false;

        if (playerDash != null && playerDash.IsDashing)
            return false;

        if (playerHealth != null && playerHealth.IsDead)
            return false;

        for (int i = 0; i < playerColliders.Length; i++)
        {
            Collider2D col = playerColliders[i];
            if (col != null && col.enabled && col.gameObject.activeInHierarchy)
                return true;
        }

        return false;
    }

    private static bool TryGetPlayer()
    {
        if (playerBody != null)
            return true;

        // Si no hay jugador, se vuelve a buscar como mucho una vez por segundo
        if (Time.unscaledTime < nextPlayerSearch)
            return false;
        nextPlayerSearch = Time.unscaledTime + 1f;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return false;

        Rigidbody2D body = player.GetComponent<Rigidbody2D>();
        if (body == null)
            return false;

        Collider2D[] all = player.GetComponents<Collider2D>();
        List<Collider2D> solids = new List<Collider2D>(all.Length);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && !all[i].isTrigger)
                solids.Add(all[i]);
        }

        if (solids.Count == 0)
            return false;

        Bounds bounds = solids[0].bounds;
        for (int i = 1; i < solids.Count; i++)
            bounds.Encapsulate(solids[i].bounds);

        playerColliders = solids.ToArray();
        playerRadius = Mathf.Max(bounds.extents.x, bounds.extents.y);
        playerOffset = (Vector2)bounds.center - body.position;
        playerDash = player.GetComponent<PlayerDash>();
        playerMovement = player.GetComponent<PlayerMovement>();
        playerHealth = player.GetComponent<PlayerHealth>();
        playerBody = body;
        return true;
    }

    /// <summary>
    /// NUEVO: barre el cuerpo de 'from' a 'to' contra piedras, bolsas y paredes (colliders sólidos, no triggers).
    /// Si choca algo, devuelve en 'stop' el punto justo antes del choque. Los tiles de vacío no cuentan acá:
    /// de esos se encarga IsSafeGround.
    /// </summary>
    private bool TryCastAgainstSolids(Vector2 from, Vector2 to, out Vector2 stop)
    {
        stop = to;
        if (obstacleLayers.value == 0)
            return false;

        Vector2 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.0001f)
            return false;

        Vector2 dir = delta / distance;
        float radius = SlideProbeRadius;
        int count = Physics2D.CircleCast(from, radius, dir, obstacleFilter, SlideHitBuffer, distance + SlideSkin);

        float nearest = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            Collider2D col = SlideHitBuffer[i].collider;
            if (col == null || col.isTrigger)
                continue;
            if (col.transform == transform || col.transform.IsChildOf(transform))
                continue;
            if (IsVoidCollider(col) || RoomNavMeshBuild.NameContains(col.gameObject.name, "floor"))
                continue;

            float hitDistance = SlideHitBuffer[i].distance;

            // Ya arrancaba tocando ese collider: solo frena si el golpe lo mete MÁS adentro (si lo aleja, que se vaya)
            if (hitDistance <= 0.0001f)
            {
                Vector2 awayFromIt = from - col.ClosestPoint(from);
                if (awayFromIt.sqrMagnitude > 0.000001f && Vector2.Dot(awayFromIt, dir) >= 0f)
                    continue;
            }

            nearest = Mathf.Min(nearest, hitDistance);
        }

        if (nearest == float.MaxValue)
            return false;

        stop = from + dir * Mathf.Max(0f, nearest - SlideSkin);
        return true;
    }

    // NUEVO: solo los tilemaps de vacío. Las paredes pueden ser tilemaps también y esas SÍ frenan el golpe.
    private static bool IsVoidCollider(Collider2D col)
    {
        string objectName = col.gameObject.name;
        return RoomNavMeshBuild.NameContains(objectName, "void")
               || RoomNavMeshBuild.NameContains(objectName, "vacio")
               || RoomNavMeshBuild.NameContains(objectName, "vacío");
    }

    // ---------------- VACÍOS ----------------

    /// <summary>¿Se puede estar parado acá? No tiene que ser un tile de vacío y tiene que estar sobre la malla.</summary>
    private bool IsSafeGround(Vector2 point)
    {
        RoomPathGrid grid = GetRoomGrid();
        if (grid != null && grid.IsVoidTile(point))
            return false;

        // radio normal del NavMesh + distancia medida solo en X/Y (ignora la altura del bake)
        if (DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady)
        {
            if (!DungeonNavMesh.SampleWalkable(point, out Vector2 onMesh))
                return false;
            if ((onMesh - point).sqrMagnitude > SafeGroundTolerance * SafeGroundTolerance)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Si 'from' no es piso firme, busca el punto firme más cercano (en anillos alrededor) y devuelve true.
    /// Es la red de seguridad: pase lo que pase (golpe, empujón, separación entre enemigos), nadie queda sobre el vacío.
    /// </summary>
    private bool TryRescueToSafeGround(Vector2 from, out Vector2 rescued)
    {
        rescued = from;
        if (IsSafeGround(from))
            return false;

        for (float radius = 0.2f; radius <= 3f; radius += 0.2f)
        {
            for (int i = 0; i < 12; i++)
            {
                float angle = i * 30f * Mathf.Deg2Rad;
                Vector2 candidate = from + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                if (!IsSafeGround(candidate))
                    continue;

                if (DungeonNavMesh.SampleWalkable(candidate, out Vector2 onMesh) && IsSafeGround(onMesh))
                    candidate = onMesh;

                rescued = candidate;
                return true;
            }
        }

        return false; // no encontró nada cerca: no se lo mueve (mejor quieto que más lejos)
    }

    private void PlaceAt(Vector2 position)
    {
        rb.linearVelocity = Vector2.zero;
        rb.MovePosition(position);
        Velocity = Vector2.zero;
        SyncAgent(position);
    }

    private RoomPathGrid GetRoomGrid()
    {
        if (!roomGridSearched)
        {
            roomGrid = RoomPathGrid.ForQuick(transform);
            roomGridSearched = true;
        }

        return roomGrid;
    }

    /// <summary>Colliders del terreno (tiles de vacío). No son piedras: el enemigo no tiene que "salir" de ellos empujándose.</summary>
    private static bool IsTerrainCollider(Collider2D col)
    {
        if (col is TilemapCollider2D || col is CompositeCollider2D)
            return true;

        string objectName = col.gameObject.name;
        return RoomNavMeshBuild.NameContains(objectName, "void")
               || RoomNavMeshBuild.NameContains(objectName, "vacio")
               || RoomNavMeshBuild.NameContains(objectName, "vacío");
    }

    // ------------------------------------------------

    private bool BodyInsideRock(Vector2 position)
    {
        return TryGetOverlappedRock(position, RockProbeRadius, out _);
    }

    /// <summary>
    /// Saca el centro de la piedra a un punto libre de la malla. ClosestPoint no sirve
    /// adentro del collider: devuelve el mismo punto y el cuerpo se queda clavado.
    /// </summary>
    private Vector2 ExtrudeFromRocks(Vector2 position)
    {
        if (!steerAroundRocks || obstacleLayers.value == 0)
            return position;

        for (int pass = 0; pass < 3; pass++)
        {
            if (!TryGetOverlappedRock(position, RockProbeRadius, out Collider2D rock))
                return position;

            // ese centro puede quedar en cualquier lado y empujaba al enemigo en la dirección equivocada.
            // Ahora se usa el punto del borde más cercano; el centro queda solo de respaldo.
            Vector2 away = position - rock.ClosestPoint(position);
            if (away.sqrMagnitude < 0.0001f)
                away = position - (Vector2)rock.bounds.center;
            if (away.sqrMagnitude < 0.0001f)
                away = Vector2.up;
            away.Normalize();
            Vector2 side = new Vector2(-away.y, away.x);

            Vector2[] dirs =
            {
                away,
                (away + side).normalized,
                (away - side).normalized,
                side,
                -side
            };

            bool freed = false;
            for (int d = 0; d < dirs.Length && !freed; d++)
            {
                for (float distance = 0.08f; distance <= bodyRadius * 3.2f; distance += 0.08f)
                {
                    Vector2 candidate = position + dirs[d] * distance;
                    if (TryGetOverlappedRock(candidate, RockProbeRadius, out _))
                        continue;

                    if (!IsSafeGround(candidate))
                        continue;

                    if (DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady)
                    {
                        // Ahora radio normal + distancia plana.
                        if (!DungeonNavMesh.SampleWalkable(candidate, out Vector2 onMesh)
                            || (onMesh - candidate).sqrMagnitude > 0.3f * 0.3f)
                            continue;
                        if (TryGetOverlappedRock(onMesh, RockProbeRadius, out _))
                            continue;
                        candidate = onMesh;
                    }

                    position = candidate;
                    freed = true;
                    break;
                }
            }

            if (!freed)
            {
                // lo iba arrastrando frame a frame hasta afuera del mapa (el bug de la rata y el vacío).
                Vector2 pushed = position + away * (bodyRadius + 0.05f);
                return IsSafeGround(pushed) ? pushed : position;
            }
        }

        return position;
    }

    private bool TryGetOverlappedRock(Vector2 position, float radius, out Collider2D rock)
    {
        rock = null;
        if (obstacleLayers.value == 0)
            return false;

        int count = Physics2D.OverlapCircle(position, radius, obstacleFilter, overlapBuffer);
        for (int i = 0; i < count; i++)
        {
            Collider2D col = overlapBuffer[i];
            if (col == null || col.isTrigger)
                continue;
            if (col.transform == transform || col.transform.IsChildOf(transform))
                continue;
            if (IsTerrainCollider(col))
                continue;

            rock = col;
            return true;
        }

        return false;
    }

    /// <summary>
    /// La malla esta bakeada con un radio diminuto, y la rata es mucho mas ancha.
    /// El camino puede pasar pegado a la piedra: este paso empuja el cuerpo afuera
    /// y, si el frente esta ocupado, lo desliza por el costado hacia la esquina.
    /// </summary>
    private Vector2 KeepBodyOffObstacles(Vector2 from, Vector2 next, float speedOverride)
    {
        if (obstacleLayers.value == 0)
            return next;

        float travel = Mathf.Max(0.04f, speedOverride * Time.fixedDeltaTime);
        float probe = RockProbeRadius;

        // Solo si el centro ya esta adentro de la piedra. Si apenas la roza, se desliza por el costado.
        if (TryGetOverlappedRock(from, bodyRadius * 0.35f, out Collider2D rock))
        {
            Vector2 away = from - (Vector2)rock.ClosestPoint(from);
            if (away.sqrMagnitude < 0.0001f)
                away = from - (Vector2)rock.bounds.center;
            if (away.sqrMagnitude < 0.0001f)
                away = Vector2.up;

            Vector2 pushed = from + away.normalized * travel;
            return IsSafeGround(pushed) ? pushed : from;
        }

        Vector2 step = next - from;
        float distance = step.magnitude;
        if (distance < 0.0001f)
            return next;

        Vector2 dir = step / distance;
        int hits = Physics2D.CircleCast(from, probe, dir, obstacleFilter, AvoidanceHitBuffer, distance + 0.04f);
        if (hits <= 0)
            return next;

        Vector2 hitNormal = AvoidanceHitBuffer[0].normal;
        if (hitNormal.sqrMagnitude < 0.0001f)
            hitNormal = -dir;

        Vector2 tangent = new Vector2(-hitNormal.y, hitNormal.x);
        Vector2 prefer = pendingGoalValid ? pendingGoal - from : dir;
        if (Vector2.Dot(tangent, prefer) < 0f)
            tangent = -tangent;
        if (wallSlideSign < 0)
            tangent = -tangent;

        tangent.Normalize();
        if (SlideIsClear(from, tangent, travel, probe))
            return from + tangent * travel;

        tangent = -tangent;
        wallSlideSign = -wallSlideSign;
        if (SlideIsClear(from, tangent, travel, probe))
            return from + tangent * travel;

        return from;
    }

    private bool SlideIsClear(Vector2 from, Vector2 dir, float distance, float probe)
    {
        int hits = Physics2D.CircleCast(from, probe * 0.92f, dir, obstacleFilter, AvoidanceHitBuffer, distance);
        return hits <= 0;
    }

    private bool TryAgentDirection(Vector2 desiredDirection, float speedOverride, out Vector2 steered)
    {
        steered = desiredDirection;
        float magnitude = desiredDirection.magnitude;
        if (magnitude < 0.0001f || !EnsureAgentOnMesh())
            return false;

        Vector2 from = rb.position;
        Vector2 goal = hasExplicitGoal
            ? explicitGoal
            : from + (desiredDirection / magnitude) * 2.4f;

        if (!DungeonNavMesh.TryProject(goal, out Vector3 goalOnMesh))
            return false;

        agent.speed = Mathf.Max(0.1f, speedOverride);
        agent.SetDestination(goalOnMesh);

        Vector3 steer = agent.desiredVelocity;
        if (steer.sqrMagnitude < 0.04f && agent.hasPath)
            steer = agent.steeringTarget - agent.nextPosition;

        Vector2 planar = new Vector2(steer.x, steer.y);
        if (planar.sqrMagnitude < 0.0001f)
            return false;

        steered = planar.normalized * magnitude;
        return true;
    }

    private bool EnsureAgentOnMesh()
    {
        if (agent == null || rb == null)
            return false;

        if (DungeonNavMesh.Instance == null || !DungeonNavMesh.Instance.IsReady)
        {
            if (agent.enabled)
                agent.enabled = false;
            return false;
        }

        if (!agent.enabled)
        {
            float baked = DungeonNavMesh.Instance != null ? DungeonNavMesh.Instance.AgentRadius : 0.02f;
            agent.radius = Mathf.Max(0.01f, baked * 0.9f);
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            agent.updatePosition = false;
            agent.updateRotation = false;
            agent.updateUpAxis = false;
            agent.enabled = true;
        }

        if (!agent.isOnNavMesh)
        {
            if (!DungeonNavMesh.TryProject(rb.position, out Vector3 onMesh) || !agent.Warp(onMesh))
            {
                agent.enabled = false;
                return false;
            }
        }

        return agent.isOnNavMesh;
    }

    private void SyncAgent(Vector2 planar)
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh)
            return;

        if (DungeonNavMesh.TryProject(planar, out Vector3 onMesh))
            agent.nextPosition = onMesh;
    }

    private bool PhysicsClamp(Vector2 from, Vector2 to, out Vector2 clamped, out Vector2 normal)
    {
        clamped = to;
        normal = Vector2.zero;

        Vector2 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.0001f || obstacleLayers.value == 0)
            return false;

        Vector2 dir = delta / distance;
        int hitCount = Physics2D.CircleCast(from, PhysicsProbeRadius, dir, obstacleFilter, AvoidanceHitBuffer, distance);
        if (hitCount <= 0)
            return false;

        float allowed = Mathf.Max(0f, AvoidanceHitBuffer[0].distance - 0.02f);
        clamped = from + dir * allowed;
        normal = AvoidanceHitBuffer[0].normal;
        return true;
    }

    public void MoveTowards(Vector2 worldTarget)
    {
        MoveTowards(worldTarget, speed);
    }

    public void MoveTowards(Vector2 worldTarget, float speedOverride)
    {
        Vector2 from = rb != null ? rb.position : (Vector2)transform.position;
        Vector2 toTarget = worldTarget - from;
        if (toTarget.sqrMagnitude < 0.0001f)
        {
            Move(Vector2.zero, speedOverride, true);
            return;
        }

        if (toTarget.magnitude <= 0.45f && DungeonNavMesh.HasClearLine(from, worldTarget))
        {
            Move(toTarget.normalized, speedOverride, false);
            return;
        }

        hasExplicitGoal = true;
        explicitGoal = worldTarget;
        Move(toTarget.normalized, speedOverride, true);
        hasExplicitGoal = false;
    }

    public void Face(Vector2 direction)
    {
        if (direction.sqrMagnitude < 0.0001f) return;

        Vector2 facing = directionalSheets ? Cardinal(direction) : direction.normalized;
        lastFacingDirection = facing.normalized;

        ApplyFacingFlip(facing);

        if (animator != null)
        {
            animator.SetFloat("X", lastFacingDirection.x);
            animator.SetFloat("Y", lastFacingDirection.y);
        }
    }

    private void ApplyFacingFlip(Vector2 direction)
    {
        if (spriteRenderer == null || Mathf.Abs(direction.x) < 0.01f)
            return;

        // La rata tiene hoja propia para cada lado. Espejarla la deja mirando al revés.
        if (directionalSheets)
        {
            spriteRenderer.flipX = false;
            return;
        }

        spriteRenderer.flipX = direction.x > 0f;
    }

    private void UpdateStuckTracking(Vector2 desiredDirection)
    {
        Vector2 currentPos = rb != null ? rb.position : (Vector2)transform.position;

        stuckWindowTimer += Time.deltaTime;

        if (stuckWindowTimer < stuckTimeWindow)
            return;

        bool wasTryingToMove = desiredDirection.magnitude > 0.1f;
        float traveled = Vector2.Distance(currentPos, stuckWindowStartPos);

        if (wasTryingToMove && traveled < stuckDistanceThreshold)
        {
            escapeTimer = escapeDuration;
            escapeAngleJitter = UnityEngine.Random.Range(60f, 150f) * (UnityEngine.Random.value < 0.5f ? 1f : -1f);
            if (steerAroundRocks)
                wallSlideSign = -wallSlideSign;

            Vector2 side = RotateVector(desiredDirection.sqrMagnitude > 0.01f
                ? desiredDirection.normalized
                : lastFacingDirection, escapeAngleJitter);
            Vector2 probe = currentPos + side.normalized * 1.1f;
            if (DungeonNavMesh.SampleWalkable(probe, out Vector2 walkable, 1.4f))
            {
                cachedPathStep = walkable;
                lastPathGoal = walkable;
            }
        }

        stuckWindowStartPos = currentPos;
        stuckWindowTimer = 0f;
    }

    private Vector2 ApplyPathfinding(Vector2 desiredDirection)
    {
        float magnitude = desiredDirection.magnitude;
        if (magnitude < 0.0001f)
            return desiredDirection;

        Vector2 from = rb != null ? rb.position : (Vector2)transform.position;
        Vector2 goal = hasExplicitGoal
            ? explicitGoal
            : from + (desiredDirection / magnitude) * 2.4f;

        if (DungeonNavMesh.TryGetNextCorner(from, goal, out Vector2 navStep))
        {
            cachedPathStep = navStep;
            lastPathGoal = goal;
            Vector2 toNav = navStep - from;
            if (toNav.sqrMagnitude >= 0.04f)
                return toNav.normalized * magnitude;

            return desiredDirection;
        }

        RoomPathGrid grid = RoomPathGrid.For(transform);
        if (grid == null)
            return desiredDirection;

        if (grid.HasClearLine(from, goal, avoidanceRadius * 0.85f))
        {
            cachedPathStep = goal;
            lastPathGoal = goal;
            return desiredDirection;
        }

        if (Time.time >= nextRepathTime || (goal - lastPathGoal).sqrMagnitude > 0.85f)
        {
            if (grid.TryGetLookAhead(from, goal, 1.15f, out Vector2 step))
                cachedPathStep = step;
            else
                cachedPathStep = goal;

            lastPathGoal = goal;
            nextRepathTime = Time.time + 0.18f;
        }

        Vector2 toStep = cachedPathStep - from;
        if (toStep.sqrMagnitude < 0.04f)
            return desiredDirection;

        return toStep.normalized * magnitude;
    }

    private Vector2 SmoothDirection(Vector2 desiredDirection)
    {
        if (desiredDirection.sqrMagnitude < 0.0001f)
        {
            hasSmoothedDirection = false;
            return desiredDirection;
        }

        Vector2 target = desiredDirection.normalized;
        if (!hasSmoothedDirection || smoothedDirection.sqrMagnitude < 0.0001f)
        {
            smoothedDirection = target;
            hasSmoothedDirection = true;
            return desiredDirection;
        }

        smoothedDirection = Vector3.Slerp(smoothedDirection, target, 1f - Mathf.Exp(-9f * Time.deltaTime));
        if (smoothedDirection.sqrMagnitude < 0.0001f)
            smoothedDirection = target;
        else
            smoothedDirection.Normalize();

        return smoothedDirection * desiredDirection.magnitude;
    }

    private bool IsImmediatelyBlocked(Vector2 desiredDirection)
    {
        if (desiredDirection.sqrMagnitude < 0.0001f || obstacleLayers.value == 0)
            return false;

        Vector2 origin = rb != null ? rb.position : (Vector2)transform.position;
        int hitCount = Physics2D.CircleCast(
            origin,
            avoidanceRadius,
            desiredDirection.normalized,
            obstacleFilter,
            AvoidanceHitBuffer,
            0.38f);

        return hitCount > 0;
    }

    private Vector2 ApplyObstacleAvoidance(Vector2 desiredDirection)
    {
        float magnitude = desiredDirection.magnitude;
        if (magnitude < 0.0001f || obstacleLayers.value == 0)
            return desiredDirection;

        Vector2 baseDirection = desiredDirection / magnitude;

        if (escapeTimer > 0f)
        {
            escapeTimer -= Time.deltaTime;
            baseDirection = RotateVector(baseDirection, escapeAngleJitter);
        }

        Vector2 origin = rb != null ? rb.position : (Vector2)transform.position;

        Vector2 bestDirection = Vector2.zero;
        float bestClearance = -1f;

        foreach (float angle in AvoidanceProbeAngles)
        {
            Vector2 probeDirection = RotateVector(baseDirection, angle);

            int hitCount = Physics2D.CircleCast(origin, avoidanceRadius, probeDirection, obstacleFilter, AvoidanceHitBuffer, avoidanceLookahead);
            if (hitCount == 0)
                return probeDirection * magnitude;

            float clearance = AvoidanceHitBuffer[0].distance;
            if (clearance > bestClearance)
            {
                bestClearance = clearance;
                bestDirection = probeDirection;
            }
        }

        if (bestDirection.sqrMagnitude > 0.0001f)
            return bestDirection * magnitude * 0.75f;

        return desiredDirection * 0.35f;
    }

    private static Vector2 RotateVector(Vector2 vector, float degrees)
    {
        if (degrees == 0f) return vector;

        float radians = degrees * Mathf.Deg2Rad;
        float cos = Mathf.Cos(radians);
        float sin = Mathf.Sin(radians);

        return new Vector2(
            vector.x * cos - vector.y * sin,
            vector.x * sin + vector.y * cos
        );
    }

    private void UpdateAnimator(Vector2 direction)
    {
        if (animator == null) return;

        float currentSpeed = direction.magnitude;

        float animationPlaybackSpeed = currentSpeed > 0.01f ? 1f : 0f;
        animator.SetFloat("AnimSpeed", animationPlaybackSpeed);

        if (direction.sqrMagnitude > 0.0001f)
        {
            Vector2 facing = direction;
            // El blend 2D mezcla las cuatro caminatas si el vector es diagonal, y el cuerpo
            // parece no girar hasta que el eje es casi puro. En la rata se elige un solo eje.
            if (directionalSheets)
                facing = Cardinal(direction);

            lastFacingDirection = facing.normalized;
            ApplyFacingFlip(facing);
        }

        animator.SetFloat("X", lastFacingDirection.x);
        animator.SetFloat("Y", lastFacingDirection.y);
    }

    private static Vector2 Cardinal(Vector2 direction)
    {
        if (Mathf.Abs(direction.x) >= Mathf.Abs(direction.y))
            return direction.x >= 0f ? Vector2.right : Vector2.left;

        return direction.y >= 0f ? Vector2.up : Vector2.down;
    }

    // ¿Puede avanzar 'distance' en esa dirección sin chocar una piedra ni salirse de la malla?
    // Lo usa el caracol para no elegir una dirección que lo estampa enseguida.
    public bool HasClearPath(Vector2 direction, float distance)
    {
        if (direction.sqrMagnitude < 0.0001f)
            return false;

        Vector2 from = rb != null ? rb.position : (Vector2)transform.position;
        Vector2 dir = direction.normalized;

        if (obstacleLayers.value != 0)
        {
            int hits = Physics2D.CircleCast(from, PhysicsProbeRadius, dir, obstacleFilter, AvoidanceHitBuffer, distance);
            if (hits > 0)
                return false;
        }

        if (DungeonNavMesh.Instance != null && DungeonNavMesh.Instance.IsReady
            && !DungeonNavMesh.HasClearLine(from, from + dir * distance))
            return false;

        return true;
    }
}