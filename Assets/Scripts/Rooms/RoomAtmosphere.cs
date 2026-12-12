using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Oscurece la sala mientras haya un enemigo vivo. El velo vive en el mismo canvas
/// que los corazones, detrás de ellos, así que la interfaz no se apaga.
/// </summary>
public class RoomAtmosphere : MonoBehaviour
{
    const float DangerAlpha = 0.58f;
    const float FadeSpeed = 1.1f;

    Image veil;
    float alpha;
    bool ready;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindAnyObjectByType<RoomAtmosphere>() != null)
            return;

        new GameObject("RoomAtmosphere").AddComponent<RoomAtmosphere>();
    }

    void Awake()
    {
        if (FindObjectsByType<RoomAtmosphere>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length > 1)
        {
            Destroy(gameObject);
            return;
        }

        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ready = false;
        veil = null;
    }

    void Update()
    {
        if (!ready || veil == null)
        {
            if (!TryBuild())
                return;
        }

        float target = AnyEnemyAlive() ? DangerAlpha : 0f;
        alpha = Mathf.MoveTowards(alpha, target, FadeSpeed * Time.deltaTime);
        Color color = veil.color;
        color.a = alpha;
        veil.color = color;
    }

    bool TryBuild()
    {
        Canvas canvas = HudCanvas();
        if (canvas == null)
            return false;

        GameObject panel = new GameObject("DangerVeil");
        panel.transform.SetParent(canvas.transform, false);
        panel.transform.SetAsFirstSibling();

        RectTransform rect = panel.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        veil = panel.AddComponent<Image>();
        veil.sprite = UiSprite();
        veil.type = Image.Type.Simple;
        veil.color = new Color(0f, 0f, 0f, 0f);
        veil.raycastTarget = false;
        ready = true;
        return true;
    }

    static bool AnyEnemyAlive()
    {
        EnemyHealth[] enemies = FindObjectsByType<EnemyHealth>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < enemies.Length; i++)
        {
            if (enemies[i] != null && enemies[i].isActiveAndEnabled && !enemies[i].IsDead)
                return true;
        }

        RatBody[] bodies = FindObjectsByType<RatBody>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i] != null && bodies[i].isActiveAndEnabled)
                return true;
        }

        return false;
    }

    public static Canvas HudCanvas()
    {
        UpgradePopupUI popup = FindAnyObjectByType<UpgradePopupUI>(FindObjectsInactive.Include);
        if (popup != null)
        {
            Canvas canvas = popup.GetComponentInParent<Canvas>();
            if (canvas != null)
                return canvas;
        }

        PlayerResourcesUI resources = FindAnyObjectByType<PlayerResourcesUI>(FindObjectsInactive.Include);
        if (resources != null)
            return resources.GetComponentInParent<Canvas>();

        return null;
    }

    public static Sprite UiSprite()
    {
        if (cachedUiSprite != null)
            return cachedUiSprite;

        Texture2D texture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[16];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = Color.white;
        texture.SetPixels(pixels);
        texture.Apply();
        cachedUiSprite = Sprite.Create(texture, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 4f);
        return cachedUiSprite;
    }

    static Sprite cachedUiSprite;
}
