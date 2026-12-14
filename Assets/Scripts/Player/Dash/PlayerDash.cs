using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(PlayerInput))]
public class PlayerDash : MonoBehaviour
{
    [Header("Dash Settings")]
    [SerializeField] private float dashSpeed = 25f;
    [SerializeField] private float dashDuration = 0.25f;
    [SerializeField] private float dashCooldown = 1.0f;

    [Header("References")]
    [SerializeField] private PlayerMovement playerMovement;
    [SerializeField] private Rigidbody2D rb;
    [SerializeField] private Animator animator;
    [SerializeField] private QuickAttack quickAttack;
    [SerializeField] private AreaAttack areaAttack;

    [SerializeField] private AudioSource sfxSource;

    // NUEVO: si el dash termina encimado con un enemigo, se espera a que se separen antes de volver a chocar con el.
    // Este es el tiempo maximo de espera: despues se restaura igual y la fisica lo saca.
    private const float RestoreTimeout = 0.8f;

    private InputAction dashAction;
    private float lastDashTime = -999f;
    private bool isDashing = false;
    private Collider2D[] playerColliders;
    private readonly System.Collections.Generic.List<Collider2D> ignoredEnemyColliders = new System.Collections.Generic.List<Collider2D>();
    private Coroutine restoreRoutine; // NUEVO

    public bool IsDashing => isDashing;

    public float CooldownRemaining
    {
        get
        {
            float remaining = dashCooldown - (Time.time - lastDashTime);
            return Mathf.Max(0f, remaining);
        }
    }

    public float CooldownNormalized
    {
        get
        {
            if (dashCooldown <= 0f) return 1f;
            return 1f - (CooldownRemaining / dashCooldown);
        }
    }

    public bool CanDash => CooldownRemaining <= 0f && !isDashing && !IsAnyAttackActive() && !GamePause.IsGameplayFrozen
        && (playerMovement == null || !playerMovement.IsActionLocked);

    private bool IsAnyAttackActive()
    {
        return (quickAttack != null && quickAttack.IsAttacking)
            || (areaAttack != null && areaAttack.IsAttacking);
    }

    private void Awake()
    {
        dashAction = GetComponent<PlayerInput>().actions["Dash"];

        if (playerMovement == null)
            playerMovement = GetComponent<PlayerMovement>();

        if (rb == null)
            rb = GetComponent<Rigidbody2D>();

        if (animator == null)
            animator = GetComponent<Animator>();

        if (quickAttack == null)
            quickAttack = GetComponent<QuickAttack>();

        if (areaAttack == null)
            areaAttack = GetComponent<AreaAttack>();

        playerColliders = GetComponentsInChildren<Collider2D>();
    }

    private void OnEnable()
    {
        GamePause.GameplayFrozen += CancelDash;
    }

    private void OnDisable()
    {
        GamePause.GameplayFrozen -= CancelDash;

        // NUEVO: al desactivarse (por ejemplo al morir) las corrutinas se cortan: se restauran los choques de una
        restoreRoutine = null;
        RestoreAllEnemyCollisions();
    }

    private void Update()
    {
        PlayerHealth health = GetComponent<PlayerHealth>();
        if (health != null && health.IsDead)
            return;

        if (GamePause.IsGameplayFrozen) return;

        if (WasDashPressed())
            TryDash();
    }

    public void OnDash(InputAction.CallbackContext context)
    {
        if (!context.performed) return;
        if (GamePause.IsGameplayFrozen) return;
        TryDash();
    }

    private bool WasDashPressed()
    {
        if (dashAction != null && dashAction.WasPerformedThisFrame())
            return true;

        if (Keyboard.current == null)
            return false;

        return Keyboard.current.leftShiftKey.wasPressedThisFrame
            || Keyboard.current.rightShiftKey.wasPressedThisFrame;
    }

    private void TryDash()
    {
        if (!CanDash) return;
        PerformDash();
    }

    private void PerformDash()
    {
        Vector2 dashDirection = playerMovement.MoveDirection;

        if (dashDirection == Vector2.zero)
            dashDirection = playerMovement.LastFacingDirection;

        if (dashDirection == Vector2.zero)
            dashDirection = Vector2.down;

        dashDirection.Normalize();

        lastDashTime = Time.time;
        isDashing = true;
        IgnoreEnemyCollisions(); // CAMBIADO: antes IgnoreEnemyCollisions(true)

        if (animator != null)
        {
            animator.SetBool("IsDashing", true);
        }

        AudioManager.PlaySfx(GameSfx.Dash, sfxSource != null ? sfxSource.clip : null);
        GameMetrics.AbilityUsed("dash");


        StartCoroutine(DashCoroutine(dashDirection));
    }

    private IEnumerator DashCoroutine(Vector2 direction)
    {
        float elapsed = 0f;

        while (elapsed < dashDuration)
        {
            if (GamePause.IsGameplayFrozen)
            {
                CancelDash();
                yield break;
            }

            elapsed += Time.deltaTime;
            rb.linearVelocity = direction * dashSpeed;
            yield return null;
        }

        EndDash(keepMomentum: true);
    }

    private void CancelDash()
    {
        if (!isDashing) return;
        StopAllCoroutines();
        EndDash(keepMomentum: false);
    }

    private void EndDash(bool keepMomentum)
    {
        isDashing = false;
        RestoreEnemyCollisionsWhenClear(); // CAMBIADO: antes IgnoreEnemyCollisions(false) restauraba todo de golpe

        if (animator != null)
            animator.SetBool("IsDashing", false);

        if (rb == null) return;

        if (keepMomentum)
            rb.linearVelocity *= 0.6f;
        else
            rb.linearVelocity = Vector2.zero;
    }

    // CAMBIADO: antes era IgnoreEnemyCollisions(bool). Ahora solo ignora; restaurar lo hacen los metodos de abajo.
    // Si todavia habia colliders esperando a separarse de un dash anterior, se mantienen en la lista (no se pierden).
    private void IgnoreEnemyCollisions()
    {
        if (playerColliders == null) return;

        if (restoreRoutine != null)
        {
            StopCoroutine(restoreRoutine);
            restoreRoutine = null;
        }

        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer < 0) return;

        EnemyHealth[] enemies = FindObjectsByType<EnemyHealth>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < enemies.Length; i++)
        {
            if (enemies[i] == null) continue;

            Collider2D[] enemyCols = enemies[i].GetComponentsInChildren<Collider2D>();
            for (int e = 0; e < enemyCols.Length; e++)
            {
                Collider2D enemyCol = enemyCols[e];
                if (enemyCol == null || enemyCol.isTrigger) continue;
                if (ignoredEnemyColliders.Contains(enemyCol)) continue; // NUEVO

                SetIgnored(enemyCol, true);
                ignoredEnemyColliders.Add(enemyCol);
            }
        }
    }

    // NUEVO
    private void SetIgnored(Collider2D enemyCol, bool ignore)
    {
        for (int p = 0; p < playerColliders.Length; p++)
        {
            Collider2D playerCol = playerColliders[p];
            if (playerCol == null) continue;
            Physics2D.IgnoreCollision(playerCol, enemyCol, ignore);
        }
    }

    // NUEVO: vuelve a chocar con todos los enemigos ya mismo
    private void RestoreAllEnemyCollisions()
    {
        if (playerColliders == null) return;

        for (int i = 0; i < ignoredEnemyColliders.Count; i++)
        {
            Collider2D enemyCol = ignoredEnemyColliders[i];
            if (enemyCol != null)
                SetIgnored(enemyCol, false);
        }

        ignoredEnemyColliders.Clear();
    }

    // NUEVO: vuelve a chocar con cada enemigo recien cuando ya no estan encimados.
    // Si se restaurara con los cuerpos superpuestos, la fisica sacaria al jugador de un tiron.
    private void RestoreEnemyCollisionsWhenClear()
    {
        if (restoreRoutine != null)
            StopCoroutine(restoreRoutine);

        if (!isActiveAndEnabled)
        {
            restoreRoutine = null;
            RestoreAllEnemyCollisions();
            return;
        }

        restoreRoutine = StartCoroutine(RestoreWhenClearRoutine());
    }

    // NUEVO
    private IEnumerator RestoreWhenClearRoutine()
    {
        float elapsed = 0f;

        while (ignoredEnemyColliders.Count > 0)
        {
            bool timedOut = elapsed >= RestoreTimeout;

            for (int i = ignoredEnemyColliders.Count - 1; i >= 0; i--)
            {
                Collider2D enemyCol = ignoredEnemyColliders[i];
                if (enemyCol == null)
                {
                    ignoredEnemyColliders.RemoveAt(i);
                    continue;
                }

                if (!timedOut && OverlapsPlayer(enemyCol))
                    continue;

                SetIgnored(enemyCol, false);
                ignoredEnemyColliders.RemoveAt(i);
            }

            if (ignoredEnemyColliders.Count == 0)
                break;

            yield return new WaitForFixedUpdate();
            elapsed += Time.fixedDeltaTime;
        }

        restoreRoutine = null;
    }

    // NUEVO: ¿algun collider solido del jugador esta superpuesto con este collider del enemigo?
    private bool OverlapsPlayer(Collider2D enemyCol)
    {
        if (!enemyCol.enabled || playerColliders == null)
            return false;

        for (int p = 0; p < playerColliders.Length; p++)
        {
            Collider2D playerCol = playerColliders[p];
            if (playerCol == null || !playerCol.enabled || playerCol.isTrigger)
                continue;

            ColliderDistance2D distance = Physics2D.Distance(playerCol, enemyCol);
            if (distance.isValid && distance.isOverlapped)
                return true;
        }

        return false;
    }
}