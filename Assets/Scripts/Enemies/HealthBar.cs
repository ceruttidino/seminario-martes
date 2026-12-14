using System.Collections;
using UnityEngine;

/// <summary>
/// Barra de vida chica sobre el enemigo. La crea EnemyHealth en runtime (no hace falta prefab ni Canvas).
/// - Oculta por defecto; aparece al recibir daño.
/// - Queda visible 'visibleTime' segundos desde el ultimo golpe y despues hace fade out.
/// - En cada golpe el relleno flashea blanco, baja animado hasta la vida actual y vuelve a rojo.
/// No es hija del enemigo a proposito: asi DamageFlash, SetAlpha, flips y el loop de sortingOrder
/// de EnemyHealth no la tocan. Sigue al dueño en LateUpdate y se destruye sola cuando el dueño desaparece.
/// </summary>
public class EnemyHealthBar : MonoBehaviour
{
    [System.Serializable]
    public class Settings
    {
        [Header("Tamaño (unidades de mundo)")]
        public Vector2 size = new Vector2(0.8f, 0.1f);
        public float borderThickness = 0.025f;

        [Header("Posicion")]
        [Tooltip("true: calcula la altura con el borde superior de los sprites del enemigo.")]
        public bool autoHeight = true;
        [Tooltip("Separacion extra sobre la cabeza (o altura total si autoHeight = false).")]
        public float heightOffset = 0.15f;

        [Header("Tiempos")]
        public float visibleTime = 4f;
        public float fadeOutTime = 0.5f;
        public float flashTime = 0.08f;
        public float drainTime = 0.3f;

        [Header("Colores")]
        public Color fillColor = new Color(0.85f, 0.1f, 0.1f);
        public Color flashColor = Color.white;
        public Color backgroundColor = new Color(0.1f, 0.1f, 0.1f);
        public Color borderColor = Color.black;

        [Header("Sprite de borde (opcional)")]
        [Tooltip("Marco con el centro transparente. Configurar Borders en el Sprite Editor y Mesh Type = Full Rect. Vacio = rectangulo generado por codigo.")]
        public Sprite borderSprite;
        [Tooltip("true: el marco se dibuja encima del relleno (para marcos huecos). false: detras, como fondo.")]
        public bool borderOnTop = true;
        [Tooltip("Tinte del sprite de borde. Blanco = colores originales del sprite.")]
        public Color borderSpriteTint = Color.white;

        [Header("Render")]
        public int sortingOrder = 500;
    }

    private static Sprite pixel;

    private Transform owner;
    private Settings settings;
    private float yOffset;

    private SpriteRenderer borderSr, backSr, fillSr;
    private Transform fillTf;

    private float displayed = 1f;   // fraccion que se ve ahora (0..1)
    private float target = 1f;      // fraccion real
    private Color fillCurrent;
    private float hideTimer;
    private float alpha;
    private Coroutine hitRoutine;

    // ---------- Creacion ----------

    public static EnemyHealthBar Create(Transform owner, Settings settings, float yOffset, int sortingLayerID, float startFraction)
    {
        var go = new GameObject($"{owner.name}_HealthBar");
        var bar = go.AddComponent<EnemyHealthBar>();
        bar.Init(owner, settings, yOffset, sortingLayerID, startFraction);
        return bar;
    }

    private void Init(Transform owner, Settings s, float yOffset, int sortingLayerID, float startFraction)
    {
        this.owner = owner;
        settings = s;
        this.yOffset = yOffset;

        float w = s.size.x, h = s.size.y, b = s.borderThickness;

        if (s.borderSprite != null)
            borderSr = MakeSlicedBorder(s.borderSprite, w + b * 2f, h + b * 2f, sortingLayerID,
                                        s.borderOnTop ? s.sortingOrder + 3 : s.sortingOrder);
        else
            borderSr = MakeRect("Border", w + b * 2f, h + b * 2f, s.borderColor, sortingLayerID, s.sortingOrder);

        backSr = MakeRect("Background", w, h, s.backgroundColor, sortingLayerID, s.sortingOrder + 1);
        fillSr = MakeRect("Fill", w, h, s.fillColor, sortingLayerID, s.sortingOrder + 2);
        fillTf = fillSr.transform;

        displayed = target = Mathf.Clamp01(startFraction);
        fillCurrent = s.fillColor;
        alpha = 0f;

        UpdateFill();
        ApplyVisuals();
        FollowOwner();
    }

    private SpriteRenderer MakeRect(string name, float w, float h, Color c, int layer, int order)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        // El sprite tiene pivot a la izquierda: lo corro media barra para que quede centrado.
        go.transform.localPosition = new Vector3(-w * 0.5f, 0f, 0f);
        go.transform.localScale = new Vector3(w, h, 1f);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetPixel();
        sr.color = c;
        sr.sortingLayerID = layer;
        sr.sortingOrder = order;
        return sr;
    }

    private SpriteRenderer MakeSlicedBorder(Sprite sprite, float w, float h, int layer, int order)
    {
        var go = new GameObject("Border");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.zero; // asume pivot centrado en el sprite

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.drawMode = SpriteDrawMode.Sliced; // estira solo el centro, respeta las esquinas
        sr.size = new Vector2(w, h);
        sr.color = settings.borderSpriteTint;
        sr.sortingLayerID = layer;
        sr.sortingOrder = order;
        return sr;
    }

    private static Sprite GetPixel()
    {
        if (pixel == null)
        {
            var tex = new Texture2D(1, 1) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            pixel = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0f, 0.5f), 1f); // pivot izquierda-centro
        }
        return pixel;
    }

    // ---------- API que usa EnemyHealth ----------

    /// <summary>Golpe: muestra la barra, flash blanco, baja animada y vuelve a rojo.</summary>
    public void ShowHit(float newFraction)
    {
        target = Mathf.Clamp01(newFraction);
        hideTimer = settings.visibleTime;
        alpha = 1f;

        if (hitRoutine != null) StopCoroutine(hitRoutine);
        hitRoutine = StartCoroutine(HitRoutine());
    }

    /// <summary>Cambia el valor sin mostrar nada (regeneracion, Refill, golpes con SuppressHitFeedback).</summary>
    public void SetValueSilently(float newFraction)
    {
        if (hitRoutine != null) { StopCoroutine(hitRoutine); hitRoutine = null; }
        target = displayed = Mathf.Clamp01(newFraction);
        fillCurrent = settings.fillColor;
        UpdateFill();
        ApplyVisuals();
    }

    // ---------- Animacion ----------

    private IEnumerator HitRoutine()
    {
        fillCurrent = settings.flashColor;
        ApplyVisuals();

        if (settings.flashTime > 0f)
            yield return new WaitForSeconds(settings.flashTime);

        float start = displayed;
        float t = 0f;
        while (t < settings.drainTime)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / settings.drainTime);
            k = 1f - (1f - k) * (1f - k); // ease out
            displayed = Mathf.Lerp(start, target, k);
            UpdateFill();
            yield return null;
        }

        displayed = target;
        UpdateFill();
        fillCurrent = settings.fillColor;
        ApplyVisuals();
        hitRoutine = null;
    }

    private void LateUpdate()
    {
        if (owner == null) { Destroy(gameObject); return; }

        FollowOwner();

        if (hideTimer > 0f)
        {
            hideTimer -= Time.deltaTime;
            alpha = 1f;
        }
        else if (alpha > 0f)
        {
            alpha = settings.fadeOutTime > 0f
                ? Mathf.MoveTowards(alpha, 0f, Time.deltaTime / settings.fadeOutTime)
                : 0f;
        }

        ApplyVisuals();
    }

    private void FollowOwner()
    {
        transform.SetPositionAndRotation(owner.position + Vector3.up * yOffset, Quaternion.identity);
    }

    private void UpdateFill()
    {
        fillTf.localScale = new Vector3(settings.size.x * displayed, settings.size.y, 1f);
    }

    private void ApplyVisuals()
    {
        // Si el enemigo esta desactivado (sala inactiva, etc.) la barra no se dibuja.
        bool visible = alpha > 0.001f && owner != null && owner.gameObject.activeInHierarchy;

        borderSr.enabled = backSr.enabled = fillSr.enabled = visible;
        if (!visible) return;

        borderSr.color = WithAlpha(settings.borderSprite != null ? settings.borderSpriteTint : settings.borderColor, alpha);
        backSr.color = WithAlpha(settings.backgroundColor, alpha);
        fillSr.color = WithAlpha(fillCurrent, alpha);
    }

    private static Color WithAlpha(Color c, float a) { c.a *= a; return c; }
}