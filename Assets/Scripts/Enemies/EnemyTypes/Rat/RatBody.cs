using System.Collections;
using UnityEngine;

public class RatBody : MonoBehaviour, IDamageable
{
    [SerializeField] private GameObject ratPrefab;

    private float timer;
    private float reducedHealth;
    private bool regenerating;
    private HitShake hitShake;
    private SpriteRenderer[] renderers;
    private Color[] baseColors;

    private void Awake()
    {
        hitShake = GetComponent<HitShake>();
        if (hitShake == null)
            hitShake = gameObject.AddComponent<HitShake>();

        renderers = GetComponentsInChildren<SpriteRenderer>(true);
        baseColors = new Color[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
            baseColors[i] = renderers[i] != null ? renderers[i].color : Color.white;
    }

    private void Update()
    {
        if (regenerating)
            return;

        timer -= Time.deltaTime;
        PulseRed();

        if (timer <= 0f)
            StartCoroutine(RegenerateRoutine());
    }

    private void PulseRed()
    {
        float pulse = 0.35f + 0.65f * Mathf.PingPong(Time.time * 3.2f, 1f);
        Color hot = new Color(1f, 0.18f, 0.16f, 1f);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null || !renderers[i].enabled)
                continue;

            Color from = i < baseColors.Length ? baseColors[i] : Color.white;
            renderers[i].color = Color.Lerp(from, hot, pulse);
        }
    }

    public void Init(float time, float reducedHp)
    {
        timer = time;
        reducedHealth = reducedHp;
    }

    /// <summary>
    /// Oculta el cuerpo durante 'seconds' (y le saca el collider): mientras la rata reproduce su animacion de muerte
    /// el cuerpo todavia no tiene que verse ni poder golpearse. Aparece cuando la rata ya se esta desvaneciendo.
    /// </summary>
    public void HideVisualFor(float seconds)
    {
        if (seconds <= 0f || !isActiveAndEnabled)
            return;

        StartCoroutine(HideVisualRoutine(seconds));
    }

    private IEnumerator HideVisualRoutine(float seconds)
    {
        SpriteRenderer[] renderers = GetComponentsInChildren<SpriteRenderer>(true);
        Collider2D[] colliders = GetComponents<Collider2D>();

        for (int i = 0; i < renderers.Length; i++)
            renderers[i].enabled = false;
        for (int i = 0; i < colliders.Length; i++)
            colliders[i].enabled = false;

        yield return new WaitForSeconds(seconds);

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                renderers[i].enabled = true;
        }

        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null)
                colliders[i].enabled = true;
        }
    }

    private IEnumerator RegenerateRoutine()
    {
        regenerating = true;

        if (hitShake != null)
            hitShake.Play(0.22f, 0.08f);

        yield return new WaitForSeconds(0.22f);

        Regenerate();
        Destroy(gameObject);
    }

    private void Regenerate()
    {
        if (ratPrefab == null)
        {
            Debug.LogError("ratPrefab NO asignado en RatBody");
            return;
        }

        GameObject newRat = Instantiate(ratPrefab, transform.position, Quaternion.identity, transform.parent);

        EnemyHealth health = newRat.GetComponent<EnemyHealth>();
        if (health != null)
        {
            health.SetCurrentHealth(reducedHealth);

            RoomInstance room = GetComponentInParent<RoomInstance>();
            if (room != null)
                health.OnDeath += room.HandleEnemyDeath;
        }

        RegeneratingRat reviveScript = newRat.GetComponent<RegeneratingRat>();
        reviveScript?.BeginRevive();
    }

    public void TakeDamage(float dmg)
    {
        AudioManager.PlayEnemyHurt(EnemyType.Rat);

        RoomInstance room = GetComponentInParent<RoomInstance>();
        if (room != null)
            room.HandleEnemyDeath();

        EnemySummon.PlayBloodSpray(transform.position, 1.35f);
        BloodPool.Spawn(transform.position, GetComponentInParent<RoomInstance>()?.transform);
        Destroy(gameObject);
    }
}
