using UnityEngine;

public class EnemyHealth : MonoBehaviour, IDamageable
{
    [SerializeField] private float maxHealth = 10;
    [SerializeField] private DamageFlash damageFlash;

    [Header("Barra de vida")]
    [Tooltip("Desactivar en los bosses (ya tienen su barra propia).")]
    [SerializeField] private bool showHealthBar = true;
    [SerializeField] private EnemyHealthBar.Settings healthBarSettings = new EnemyHealthBar.Settings();

    private float currentHealth;
    private bool isDead;
    private EnemyHealthBar healthBar;

    private bool canTakeDamage = true;

    public event System.Action OnDeath;
    public event System.Action OnDamaged;

    /// <summary>Alguien intento dañar al enemigo mientras era intocable (SetDamageable(false) o DamageBlocker). La Hormiga lo usa para rebotar al jugador.</summary>
    public event System.Action OnDamageBlocked;

    /// <summary>
    /// Filtro opcional: si devuelve true el daño que llega en ese momento se descarta (sin sangre, sin flash, sin restar vida)
    /// y se dispara OnDamageBlocked. La Hormiga lo usa para ignorar solo los golpes del jugador mientras ataca (el resto de
    /// fuentes de daño, como la explosion del Erizo, sigue funcionando).
    /// </summary>
    public System.Func<bool> DamageBlocker;

    /// <summary>Bosses con fases: si devuelve true la muerte se cancela (el boss repone la vida cuando quiera).</summary>
    public System.Func<bool> DeathInterceptor;

    /// <summary>true: el daño no dispara sangre / flash / sonido (ej: el cuervo cuando esta escondido).</summary>
    public bool SuppressHitFeedback;

    public bool IsDead => isDead;
    public float MaxHealth => maxHealth;
    public float CurrentHealth => currentHealth;
    public bool CanTakeDamage => canTakeDamage;

    private void Awake()
    {
        currentHealth = maxHealth;

        if (damageFlash == null)
            damageFlash = GetComponent<DamageFlash>();

        const int minEnemySort = 2;
        foreach (SpriteRenderer renderer in GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (renderer != null && renderer.sortingOrder < minEnemySort)
                renderer.sortingOrder += minEnemySort;
        }

        if (GetComponent<BossBase>() == null)
        {
            if (GetComponent<EnemyBodyCollision>() == null)
                gameObject.AddComponent<EnemyBodyCollision>();
            if (GetComponent<EnemySeparation>() == null)
                gameObject.AddComponent<EnemySeparation>();
        }
        else if (GetComponent<EnemyBodyCollision>() == null)
        {
            gameObject.AddComponent<EnemyBodyCollision>();
        }

        if (showHealthBar)
            CreateHealthBar();
    }

    private void CreateHealthBar()
    {
        float top = transform.position.y;
        int sortingLayerID = 0;
        bool foundLayer = false;

        foreach (SpriteRenderer r in GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (r == null || r.sprite == null) continue;
            if (!foundLayer) { sortingLayerID = r.sortingLayerID; foundLayer = true; }
            top = Mathf.Max(top, r.bounds.max.y);
        }

        float yOffset = healthBarSettings.autoHeight
            ? (top - transform.position.y) + healthBarSettings.heightOffset
            : healthBarSettings.heightOffset;

        healthBar = EnemyHealthBar.Create(transform, healthBarSettings, yOffset, sortingLayerID, HealthFraction);
    }

    private float HealthFraction => maxHealth > 0f ? currentHealth / maxHealth : 0f;

    private void OnDestroy()
    {
        if (healthBar != null)
            Destroy(healthBar.gameObject);
    }

    private void Start()
    {
        RoomInstance room = GetComponentInParent<RoomInstance>();
        room?.RegisterEnemy(this);
        GameMetrics.EnemySpawned(this);
    }

    public void TakeDamage(float damage)
    {
        if (isDead) return;
        if (!canTakeDamage || (DamageBlocker != null && DamageBlocker()))
        {
            OnDamageBlocked?.Invoke();
            return;
        }

        currentHealth -= damage;
        currentHealth = Mathf.Clamp(currentHealth, 0f, maxHealth);

        OnDamaged?.Invoke();

        if (healthBar != null)
        {
            if (SuppressHitFeedback) healthBar.SetValueSilently(HealthFraction);
            else healthBar.ShowHit(HealthFraction);
        }

        if (!SuppressHitFeedback)
        {
            PlayHurtSfx();

            EnemySummon.PlayBloodHit(transform.position);

            if (damageFlash != null)
                damageFlash.Flash();
        }

        if (currentHealth <= 0)
            Die();
    }

    /// <summary>Repone la vida con un nuevo maximo (fases de los bosses).</summary>
    public void Refill(float newMaxHealth)
    {
        maxHealth = Mathf.Max(1f, newMaxHealth);
        currentHealth = maxHealth;
        if (healthBar != null) healthBar.SetValueSilently(HealthFraction);
    }

    private void Die()
    {
        if (isDead) return;

        if (DeathInterceptor != null && DeathInterceptor())
        {
            GameMetrics.EnemyKilled(this, true);
            return;
        }

        isDead = true;
        PlayDeathSfx();
        if (!WillLeaveCorpse())
            BloodPool.Spawn(transform.position, GetComponentInParent<RoomInstance>()?.transform);
        OnDeath?.Invoke();
        GameMetrics.EnemyKilled(this, false);
        Destroy(gameObject);
    }

    private bool WillLeaveCorpse()
    {
        RatRegeneration regeneration = GetComponent<RatRegeneration>();
        return regeneration != null && regeneration.enabled && regeneration.isRegenerating;
    }

    public void SetCurrentHealth(float value)
    {
        currentHealth = Mathf.Clamp(value, 0f, maxHealth);
        if (healthBar != null) healthBar.SetValueSilently(HealthFraction);
    }

    public void SetDamageable(bool value)
    {
        canTakeDamage = value;
    }

    private void PlayDeathSfx()
    {
        if (GetComponent<DisgustedToadBoss>() != null)
            AudioManager.PlaySfx(GameSfx.ToadDeath);
        else if (GetComponent<SorcererCrowBoss>() != null)
            AudioManager.PlaySfx(GameSfx.CrowDeath);
        else if (GetComponent<MutantSpiderBoss>() != null)
            AudioManager.PlaySfx(GameSfx.SpiderDeath);
        else
            AudioManager.PlayEnemyDeath();
    }

    private void PlayHurtSfx()
    {
        if (GetComponent<BossBase>() != null)
        {
            AudioManager.PlayBossHurt();
            return;
        }

        EnemyBehaviour behaviour = GetComponent<EnemyBehaviour>();
        if (behaviour != null)
            AudioManager.PlayEnemyHurt(behaviour.Type);
    }
}