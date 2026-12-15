using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Portal en el piso del que sale el brazo. El cuervo, en su lugar, ya metio la mano en el portal:
/// aca solo se abre el portal, sale el brazo, queda expuesto y se cierra.
/// </summary>
public class CrowArm : MonoBehaviour, IDamageable
{
    private const float StrikeDamageWindow = 0.3f;

    private SorcererCrowBoss owner;
    private Transform armVisual;
    private SpriteRenderer armRenderer;
    private Transform portalVisual;
    private Vector3 portalFullScale;
    private Vector3 armFullScale;
    private BoxCollider2D hitbox;
    private Vector2 strikeBoxCenterLocal;
    private Vector2 strikeBoxSize;

    private float tellTime;
    private int contactDamage;
    private float retractAt = float.PositiveInfinity;
    private float strikeDamageUntil;
    private bool exposed;
    private bool struck;
    private bool retracting;
    private bool playerHurt;

    public bool IsFinished { get; private set; }

    public static CrowArm Spawn(SorcererCrowBoss owner, Vector2 floorPosition, Transform parent, float tellTime, int contactDamage)
    {
        GameObject go = new GameObject("CrowArm");
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0)
            go.layer = enemyLayer;

        go.transform.position = floorPosition;
        if (parent != null)
            go.transform.SetParent(parent, true);

        CrowArm arm = go.AddComponent<CrowArm>();
        arm.Build(owner, tellTime, contactDamage);
        return arm;
    }

    /// <summary>Hora (Time.time) en la que el brazo debe retraerse si nadie lo golpeo antes.</summary>
    public void RetractAt(float time)
    {
        retractAt = time;
    }

    private SpriteRenderer portalRenderer;
    private bool useSheets;

    private void Build(SorcererCrowBoss newOwner, float newTellTime, int newContactDamage)
    {
        owner = newOwner;
        tellTime = Mathf.Max(0.05f, newTellTime);
        contactDamage = newContactDamage;

        CrowSprites.Ensure();
        useSheets = CrowSprites.PortalFistOpen != null && CrowSprites.PortalFistOpen.Length > 0;

        GameObject portal = new GameObject("Portal");
        portal.transform.SetParent(transform, false);
        portalRenderer = portal.AddComponent<SpriteRenderer>();
        portalRenderer.sprite = useSheets ? CrowSprites.PortalFistOpen[0] : CrowArt.Portal();
        portalRenderer.sortingOrder = 4;
        portalVisual = portal.transform;
        float portalScale = useSheets ? 2.05f : 2.6f / Mathf.Max(0.01f, portalRenderer.sprite.bounds.size.x);
        portalFullScale = new Vector3(portalScale, portalScale, 1f);
        portalVisual.localScale = useSheets ? portalFullScale : Vector3.zero;

        GameObject armObject = new GameObject("Arm");
        armObject.transform.SetParent(transform, false);
        armRenderer = armObject.AddComponent<SpriteRenderer>();
        armRenderer.sprite = CrowArt.Arm();
        armRenderer.sortingOrder = 11;
        armRenderer.enabled = !useSheets;
        armVisual = armObject.transform;
        float armScale = 2.4f / Mathf.Max(0.01f, armRenderer.sprite.bounds.size.y);
        armFullScale = new Vector3(armScale, armScale, 1f);
        armVisual.localScale = new Vector3(armFullScale.x, 0f, 1f);

        strikeBoxSize = useSheets ? new Vector2(1.5f, 2.1f) : new Vector2(1.1f, 2.4f);
        strikeBoxCenterLocal = useSheets ? new Vector2(0f, 0.35f) : new Vector2(0f, 1.2f);

        hitbox = gameObject.AddComponent<BoxCollider2D>();
        hitbox.isTrigger = true;
        hitbox.size = strikeBoxSize;
        hitbox.offset = strikeBoxCenterLocal;
        hitbox.enabled = false;

        StartCoroutine(Lifecycle());
    }

    private IEnumerator Lifecycle()
    {
        if (useSheets)
            yield return Play(portalRenderer, CrowSprites.PortalFistOpen, tellTime);
        else
            yield return Animate(tellTime, k => portalVisual.localScale = portalFullScale * k);

        AudioManager.PlaySfx(GameSfx.CrowPortal);
        exposed = true;
        hitbox.enabled = true;
        strikeDamageUntil = Time.time + StrikeDamageWindow;
        if (!useSheets)
        {
            armRenderer.enabled = true;
            yield return Animate(0.12f, k => armVisual.localScale = new Vector3(armFullScale.x, armFullScale.y * k, 1f));
        }

        while (!struck && Time.time < retractAt)
        {
            TryHurtPlayer();
            yield return null;
        }

        exposed = false;
        retracting = true;
        hitbox.enabled = false;
        if (useSheets)
            yield return Play(portalRenderer, CrowSprites.PortalFistClose, 0.45f);
        else
        {
            yield return Animate(0.15f, k => armVisual.localScale = new Vector3(armFullScale.x, armFullScale.y * (1f - k), 1f));
            yield return Animate(0.25f, k => portalVisual.localScale = portalFullScale * (1f - k));
        }

        float remainRed = redUntil - Time.time;
        if (remainRed > 0f)
            yield return new WaitForSeconds(remainRed);

        IsFinished = true;
        Destroy(gameObject);
    }

    private static IEnumerator Play(SpriteRenderer renderer, Sprite[] frames, float duration)
    {
        if (renderer == null || frames == null || frames.Length == 0)
        {
            if (duration > 0f)
                yield return new WaitForSeconds(duration);
            yield break;
        }

        float t = 0f;
        duration = Mathf.Max(0.05f, duration);
        while (t < duration)
        {
            int index = Mathf.Min(frames.Length - 1, Mathf.FloorToInt((t / duration) * frames.Length));
            renderer.sprite = frames[index];
            t += Time.deltaTime;
            yield return null;
        }

        renderer.sprite = frames[frames.Length - 1];
    }

    private static IEnumerator Animate(float duration, Action<float> apply)
    {
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            apply(Mathf.Clamp01(t / duration));
            yield return null;
        }

        apply(1f);
    }

    private void TryHurtPlayer()
    {
        if (playerHurt || contactDamage <= 0 || Time.time > strikeDamageUntil)
            return;

        Vector2 center = (Vector2)transform.position + strikeBoxCenterLocal;
        Collider2D[] hits = Physics2D.OverlapBoxAll(center, strikeBoxSize, 0f, LayerMask.GetMask("Player"));

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i];
            if (hit == null)
                continue;

            GameObject playerObject = hit.attachedRigidbody != null ? hit.attachedRigidbody.gameObject : hit.gameObject;
            if (BossPlayerUtils.DamagePlayer(playerObject, contactDamage))
            {
                playerHurt = true;
                return;
            }
        }
    }

    /// <summary>Lo llaman los ataques del player (rapido / pesado) al golpear el brazo.</summary>
    public void TakeDamage(float damage)
    {
        if (!exposed || struck || retracting)
            return;

        struck = true;
        redUntil = Time.time + 1f;
        StartCoroutine(PaintRed());

        if (owner != null)
            owner.OnArmStruck(damage);
    }

    private float redUntil;

    private IEnumerator PaintRed()
    {
        SpriteRenderer[] renderers = GetComponentsInChildren<SpriteRenderer>(true);
        Color red = new Color(1f, 0.22f, 0.22f, 1f);
        while (Time.time < redUntil)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].color = red;
            }

            yield return null;
        }

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                renderers[i].color = Color.white;
        }
    }
}
