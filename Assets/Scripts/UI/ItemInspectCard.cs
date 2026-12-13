using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Ficha del objeto cercano. Usa el canvas de los corazones, debajo de esa fila,
/// y aparece por distancia al objeto, no cuando el collider de agarre ya lo toca.
/// </summary>
public class ItemInspectCard : MonoBehaviour
{
    const float Range = 4.5f;
    const float FadeSpeed = 6f;

    CanvasGroup group;
    Image icon;
    TMP_Text title;
    TMP_Text body;
    float alpha;
    bool ready;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindAnyObjectByType<ItemInspectCard>() != null)
            return;

        new GameObject("ItemInspectCard").AddComponent<ItemInspectCard>();
    }

    void Awake()
    {
        if (FindObjectsByType<ItemInspectCard>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length > 1)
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
        group = null;
    }

    void Update()
    {
        if (!ready || group == null)
        {
            if (!TryBuild())
                return;
        }

        bool show = TryNearest(out Sprite sprite, out string itemTitle, out string itemBody);
        if (show)
        {
            icon.sprite = sprite;
            icon.enabled = sprite != null;
            title.text = itemTitle;
            body.text = Colorize(itemBody);
        }

        float target = show ? 1f : 0f;
        alpha = Mathf.MoveTowards(alpha, target, FadeSpeed * Time.unscaledDeltaTime);
        group.alpha = alpha;
    }

    bool TryBuild()
    {
        Canvas canvas = RoomAtmosphere.HudCanvas();
        if (canvas == null)
            return false;

        GameObject panel = new GameObject("ItemInspectPanel");
        panel.transform.SetParent(canvas.transform, false);
        panel.transform.SetAsLastSibling();

        RectTransform panelRect = panel.AddComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0f, 1f);
        panelRect.anchorMax = new Vector2(0f, 1f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(24f, -340f);
        panelRect.sizeDelta = new Vector2(460f, 118f);

        Image background = panel.AddComponent<Image>();
        background.sprite = RoomAtmosphere.UiSprite();
        background.type = Image.Type.Sliced;
        background.color = new Color(0.07f, 0.05f, 0.06f, 0.92f);
        background.raycastTarget = false;

        group = panel.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;

        GameObject iconGo = new GameObject("Icon");
        iconGo.transform.SetParent(panel.transform, false);
        RectTransform iconRect = iconGo.AddComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(12f, 0f);
        iconRect.sizeDelta = new Vector2(88f, 88f);
        icon = iconGo.AddComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false;

        title = MakeText(panel.transform, "Title", new Vector2(112f, -12f), new Vector2(332f, 34f), 24, FontStyles.Bold);
        body = MakeText(panel.transform, "Body", new Vector2(112f, -48f), new Vector2(332f, 58f), 18, FontStyles.Normal);
        body.alignment = TextAlignmentOptions.TopLeft;
        ready = true;
        return true;
    }

    static TMP_Text MakeText(Transform parent, string name, Vector2 position, Vector2 size, float fontSize, FontStyles style)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        RectTransform rect = go.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = Color.white;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        TMP_FontAsset font = TMP_Settings.defaultFontAsset;
        if (font != null)
            text.font = font;
        return text;
    }

    static bool TryNearest(out Sprite sprite, out string itemTitle, out string itemBody)
    {
        sprite = null;
        itemTitle = null;
        itemBody = null;

        if (GamePause.IsPaused)
            return false;

        PlayerHealth player = FindAnyObjectByType<PlayerHealth>();
        if (player == null)
            return false;

        Vector2 origin = player.transform.position;
        float best = Range * Range;
        bool found = false;

        UpgradePickup[] upgrades = FindObjectsByType<UpgradePickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < upgrades.Length; i++)
        {
            if (upgrades[i] == null || !upgrades[i].isActiveAndEnabled)
                continue;
            if (!upgrades[i].TryInspect(out Sprite iconSprite, out string name, out string description))
                continue;

            Consider(upgrades[i].transform.position, origin, ref best, ref found, ref sprite, ref itemTitle, ref itemBody, iconSprite, name, description);
        }

        LootPickup[] loots = FindObjectsByType<LootPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < loots.Length; i++)
        {
            if (loots[i] == null || !loots[i].isActiveAndEnabled)
                continue;
            if (!loots[i].TryInspect(out Sprite iconSprite, out string name, out string description))
                continue;

            Consider(loots[i].transform.position, origin, ref best, ref found, ref sprite, ref itemTitle, ref itemBody, iconSprite, name, description);
        }

        ShopItem[] shopItems = FindObjectsByType<ShopItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < shopItems.Length; i++)
        {
            if (shopItems[i] == null || !shopItems[i].isActiveAndEnabled)
                continue;
            if (!shopItems[i].TryInspect(out Sprite iconSprite, out string name, out string description))
                continue;

            Consider(shopItems[i].transform.position, origin, ref best, ref found, ref sprite, ref itemTitle, ref itemBody, iconSprite, name, description);
        }

        return found;
    }

    static void Consider(Vector3 worldPosition, Vector2 origin, ref float best, ref bool found, ref Sprite sprite, ref string itemTitle, ref string itemBody, Sprite iconSprite, string name, string description)
    {
        float distance = ((Vector2)worldPosition - origin).sqrMagnitude;
        if (distance > best)
            return;

        best = distance;
        sprite = iconSprite;
        itemTitle = name;
        itemBody = description;
        found = true;
    }

    static string Colorize(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        return System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?<=^|\s)[+-]",
            match => match.Value == "+" ? "<color=#8DFF9A>+</color>" : "<color=#FF8A8A>-</color>");
    }
}
