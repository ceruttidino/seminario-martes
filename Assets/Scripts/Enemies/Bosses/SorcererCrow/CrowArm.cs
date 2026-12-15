using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Portal en el piso + brazo del Cuervo. Un portal se abre donde estaba el jugador (aviso), el brazo sale
/// disparado (si el jugador sigue ahi, le pega) y queda expuesto un tiempo: si el jugador lo golpea, el
/// brazo se retrae y el cuervo recibe el daño. Si nadie lo golpea, se retrae solo.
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
    private Sprite[] fistOpen;
    private Sprite[] fistIdle;
    private Sprite[] fistClose;

    private void Build(SorcererCrowBoss newOwner, float newTellTime, int newContactDamage)
    {
        owner = newOwner;
        tellTime = Mathf.Max(0.05f, newTellTime);
        contactDamage = newContactDamage;

        CrowSprites.Ensure();
        bool phaseTwo = owner != null && owner.IsPossessed;
        fistOpen = phaseTwo ? CrowSprites.FistOpen2 : CrowSprites.FistOpen1;
        fistIdle = phaseTwo ? CrowSprites.FistIdle2 : CrowSprites.FistIdle1;
        fistClose = phaseTwo ? CrowSprites.FistClose2 : CrowSprites.FistClose1;
        bool sheets = fistOpen != null && fistOpen.Length > 0;

        GameObject portal = new GameObject("Portal");
        portal.transform.SetParent(transform, false);
        portalRenderer = portal.AddComponent<SpriteRenderer>();
        portalRenderer.sprite = sheets && CrowSprites.PortalOpen.Length > 0 ? CrowSprites.PortalOpen[0] : CrowArt.Portal();
        portalRenderer.sortingOrder = 1;
        portalVisual = portal.transform;
        float portalScale = sheets ? 1.5f : 2.6f / Mathf.Max(0.01f, portalRenderer.sprite.bounds.size.x);
        portalFullScale = new Vector3(portalScale, portalScale, 1f);
        portalVisual.localScale = sheets ? portalFullScale : Vector3.zero;

        GameObject armObject = new GameObject("Arm");
        armObject.transform.SetParent(transform, false);
        armRenderer = armObject.AddComponent<SpriteRenderer>();
        armRenderer.sprite = sheets ? fistOpen[0] : CrowArt.Arm();
        armRenderer.sortingOrder = 11;
        armVisual = armObject.transform;
        float armScale = sheets ? 1.35f : 2.4f / Mathf.Max(0.01f, armRenderer.sprite.bounds.size.y);
        armFullScale = new Vector3(armScale, armScale, 1f);
        armVisual.localScale = sheets ? armFullScale : new Vector3(armFullScale.x, 0f, 1f);
        if (sheets)
        {
            armRenderer.enabled = false;
            armVisual.localPosition = new Vector3(0f, 0.75f, 0f);
        }

        // Zona donde se lo puede golpear / donde pega al emerger
        float armHeight = 2.4f;
        strikeBoxSize = new Vector2(1.1f, armHeight);
        strikeBoxCenterLocal = new Vector2(0f, armHeight * 0.5f);

        hitbox = gameObject.AddComponent<BoxCollider2D>();
        hitbox.isTrigger = true;
        hitbox.size = strikeBoxSize;
        hitbox.offset = strikeBoxCenterLocal;
        hitbox.enabled = false;

        StartCoroutine(Lifecycle());
    }

    private IEnumerator Lifecycle()
    {
        if (fistOpen != null && fistOpen.Length > 0)
            yield return Play(portalRenderer, CrowSprites.PortalOpen, tellTime);
        else
            yield return Animate(tellTime, k => portalVisual.localScale = portalFullScale * k);

        exposed = true;
        hitbox.enabled = true;
        strikeDamageUntil = Time.time + StrikeDamageWindow;
        armRenderer.enabled = true;
        if (fistOpen != null && fistOpen.Length > 0)
            yield return Play(armRenderer, fistOpen, 0.45f);
        else
            yield return Animate(0.12f, k => armVisual.localScale = new Vector3(armFullScale.x, armFullScale.y * k, 1f));

        float idleTime = 0f;
        while (!struck && Time.time < retractAt)
        {
            TryHurtPlayer();
            if (fistIdle != null && fistIdle.Length > 0)
            {
                idleTime += Time.deltaTime;
                armRenderer.sprite = fistIdle[Mathf.FloorToInt(idleTime * 10f) % fistIdle.Length];
            }
            yield return null;
        }

        exposed = false;
        retracting = true;
        hitbox.enabled = false;
        if (fistClose != null && fistClose.Length > 0)
        {
            yield return Play(armRenderer, fistClose, 0.5f);
            armRenderer.enabled = false;
            yield return Play(portalRenderer, CrowSprites.PortalClose, 0.35f);
        }
        else
        {
            yield return Animate(0.15f, k => armVisual.localScale = new Vector3(armFullScale.x, armFullScale.y * (1f - k), 1f));
            yield return Animate(0.25f, k => portalVisual.localScale = portalFullScale * (1f - k));
        }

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

        if (armRenderer != null)
            armRenderer.color = new Color(1f, 0.55f, 0.55f, 1f);

        if (owner != null)
            owner.OnArmStruck(damage);
    }
}
