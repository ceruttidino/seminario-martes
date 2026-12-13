using System.Collections;
using UnityEngine;

// Feedback cuando un enemigo le pega al player. Va en el root del player. PlayerHealth lo llama desde TakeDamage.
//
// Antes: un shake chico + el DamageFlash parpadeando en rojo + este script prendiendo y apagando el sprite,
// todo al mismo tiempo durante 1.5 s. Las dos titilaciones se pisaban y el rojo (que MULTIPLICA el color del
// sprite) en un personaje oscuro se veía casi igual que el sprite normal: no se entendía qué había pasado.
//
// Ahora el golpe tiene 3 momentos bien separados:
//  1) IMPACTO (~0.15 s): hit stop + el mapache se pone de un color SÓLIDO (silueta) + viñeta roja en los bordes
//     de la pantalla + shake fuerte con empujón de cámara + knockback.
//  2) INVULNERABILIDAD: un solo parpadeo, semitransparente, durante los iFrames ("ahora no te pueden pegar").
//  3) Vuelve a la normalidad.
public class PlayerHurtFeedback : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerMovement playerMovement;
    [SerializeField] private SpriteRenderer spriteRenderer;
    [Tooltip("Capas de enemigos (y de proyectiles enemigos): se usan para saber desde dónde vino el golpe")]
    [SerializeField] private LayerMask enemyLayer;

    [Header("Impacto")]
    [Tooltip("Más largo que cuando pegás vos: recibir daño tiene que sentirse grave")]
    [SerializeField] private float hitStopDuration = 0.12f;
    [Tooltip("0.55 casi no se notaba (el shake usa trauma²). 0.8 se lee claro sin marear.")]
    [SerializeField] private float shakeTrauma = 0.8f;
    [SerializeField] private float cameraKick = 0.25f;

    [Header("Golpe mortal")]
    [SerializeField] private float lethalHitStopDuration = 0.15f;
    [SerializeField] private float lethalShakeTrauma = 1f;

    [Header("Flash de impacto (silueta de color sólido)")]
    [Tooltip("Color de la silueta. Al ser sólido (no multiplicado) se lee aunque el sprite sea oscuro.")]
    [SerializeField] private Color flashColor = new Color(1f, 0.22f, 0.22f, 1f);
    [Tooltip("Cuánto dura la silueta, en tiempo REAL (así cubre el hit stop y un poquito más)")]
    [SerializeField] private float flashTime = 0.15f;
    [Tooltip("Material con shader 'GUI/Text Shader'. Usá el MISMO que tenés en el HitReaction de los enemigos. Vacío = lo crea solo (en un build puede fallar).")]
    [SerializeField] private Material flashMaterial;

    [Header("Viñeta roja en los bordes de la pantalla")]
    [SerializeField] private bool vignetteEnabled = true;
    [SerializeField] private Color vignetteColor = new Color(0.8f, 0.03f, 0.03f, 1f);
    [SerializeField, Range(0f, 1f)] private float vignetteAlpha = 0.6f;
    [SerializeField] private float vignetteDuration = 0.45f;
    [SerializeField, Range(0f, 1f)] private float lethalVignetteAlpha = 0.85f;
    [SerializeField] private float lethalVignetteDuration = 1.2f;

    [Header("Knockback")]
    [SerializeField] private float knockbackDistance = 0.6f;
    [SerializeField] private float knockbackDuration = 0.15f;
    [Tooltip("Radio donde se busca al enemigo/proyectil más cercano para calcular el empuje")]
    [SerializeField] private float sourceSearchRadius = 2.5f;

    [Header("Parpadeo (invulnerabilidad)")]
    [SerializeField] private bool blinkEnabled = true;
    [SerializeField] private float blinkInterval = 0.1f;
    [Tooltip("Opacidad en la parte 'apagada' del parpadeo. Antes el sprite desaparecía del todo.")]
    [SerializeField, Range(0f, 1f)] private float blinkAlpha = 0.3f;
    // blinkDelay. Ahora el parpadeo arranca solo cuando termina la silueta de impacto.

    [Header("Sonido (opcional)")]
    [Tooltip("Dejalo vacío: PlayerHealth ya reproduce GameSfx.PlayerHit")]
    [SerializeField] private AudioSource hurtAudioSource;
    [SerializeField] private AudioClip[] hurtClips;

    private Coroutine feedbackRoutine;

    // estado guardado mientras dura la silueta, para dejar el sprite como estaba
    private bool isFlashing;
    private Material savedMaterial;
    private Color savedColor;

    private void Awake()
    {
        if (playerMovement == null) playerMovement = GetComponent<PlayerMovement>();
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();

        // mismo fallback que HitReaction
        if (flashMaterial == null)
        {
            Shader shader = Shader.Find("GUI/Text Shader");
            if (shader != null) flashMaterial = new Material(shader);
        }
    }

    private void OnDisable()
    {
        StopFeedback();
    }

    /// <summary>Lo llama PlayerHealth. 'invulnerabilityDuration' = sus iFrames, así el parpadeo dura lo mismo.</summary>
    public void Play(float invulnerabilityDuration, bool lethal)
    {
        CombatFeedback fx = CombatFeedback.Instance;
        Vector2 direction = GetKnockbackDirection();
        EnemySummon.PlayBloodSpray(transform.position, lethal ? 2.3f : 1.15f);

        StopFeedback();

        if (lethal)
        {
            HitStopManager.Play(lethalHitStopDuration);
            if (fx != null)
                fx.AddTrauma(lethalShakeTrauma);

            if (vignetteEnabled)
                ScreenVignetteFlash.Play(vignetteColor, lethalVignetteAlpha, lethalVignetteDuration);

            PlaySound();
            return;
        }

        HitStopManager.Play(hitStopDuration);
        if (fx != null)
        {
            fx.AddTrauma(shakeTrauma);
            fx.Kick(direction, cameraKick);
        }

        if (vignetteEnabled)
            ScreenVignetteFlash.Play(vignetteColor, vignetteAlpha, vignetteDuration);

        if (playerMovement != null && playerMovement.enabled && direction != Vector2.zero && knockbackDistance > 0f)
            playerMovement.ApplyKnockback(direction, knockbackDistance, knockbackDuration);

        PlaySound();

        if (isActiveAndEnabled)
            feedbackRoutine = StartCoroutine(FeedbackRoutine(invulnerabilityDuration, blinkEnabled));
    }

    // 1) silueta sólida  2) parpadeo semitransparente hasta que terminan los iFrames
    private IEnumerator FeedbackRoutine(float invulnerabilityDuration, bool blink)
    {
        BeginSolidFlash();

        // Tiempo real: el hit stop frena el tiempo del juego y la silueta tiene que verse igual
        float t = 0f;
        while (t < flashTime)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }

        EndSolidFlash();

        if (blink && spriteRenderer != null)
        {
            // Tiempo de juego: los iFrames de PlayerHealth también usan Time.time
            float elapsed = flashTime;
            bool dim = true;
            while (elapsed < invulnerabilityDuration)
            {
                SetAlpha(dim ? blinkAlpha : 1f);
                dim = !dim;
                yield return new WaitForSeconds(blinkInterval);
                elapsed += blinkInterval;
            }

            SetAlpha(1f);
        }

        feedbackRoutine = null;
    }

    private void BeginSolidFlash()
    {
        if (spriteRenderer == null || flashMaterial == null || isFlashing) return;

        savedMaterial = spriteRenderer.sharedMaterial;
        savedColor = spriteRenderer.color;
        isFlashing = true;

        spriteRenderer.sharedMaterial = flashMaterial;
        spriteRenderer.color = flashColor;
    }

    private void EndSolidFlash()
    {
        if (!isFlashing || spriteRenderer == null) return;

        spriteRenderer.sharedMaterial = savedMaterial;
        spriteRenderer.color = savedColor;
        isFlashing = false;
    }

    // cambia solo la opacidad (así respeta el tinte verde del veneno, si lo hay)
    private void SetAlpha(float alpha)
    {
        if (spriteRenderer == null) return;

        Color c = spriteRenderer.color;
        c.a = alpha;
        spriteRenderer.color = c;
    }

    private void StopFeedback()
    {
        if (feedbackRoutine != null) StopCoroutine(feedbackRoutine);
        feedbackRoutine = null;

        EndSolidFlash();

        if (spriteRenderer != null)
        {
            spriteRenderer.enabled = true;
            SetAlpha(1f);
        }
    }

    private Vector2 GetKnockbackDirection()
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, sourceSearchRadius, enemyLayer);
        Collider2D nearest = null;
        float best = float.MaxValue;

        foreach (Collider2D hit in hits)
        {
            float d = ((Vector2)hit.transform.position - (Vector2)transform.position).sqrMagnitude;
            if (d < best)
            {
                best = d;
                nearest = hit;
            }
        }

        if (nearest == null) return Vector2.zero;
        return (Vector2)transform.position - (Vector2)nearest.transform.position;
    }

    private void PlaySound()
    {
        if (hurtAudioSource == null || hurtClips == null || hurtClips.Length == 0) return;

        hurtAudioSource.pitch = Random.Range(0.95f, 1.05f);
        hurtAudioSource.PlayOneShot(hurtClips[Random.Range(0, hurtClips.Length)]);
    }
}
