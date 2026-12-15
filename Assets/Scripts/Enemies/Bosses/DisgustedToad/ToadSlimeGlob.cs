using System.Collections;
using UnityEngine;

public class ToadSlimeGlob : MonoBehaviour
{
    [Tooltip("Hijo con el sprite del moco. Sube en arco; el root viaja por el piso.")]
    [SerializeField] private Transform visual;
    [SerializeField] private float arcHeight = 2.5f;

    SpriteRenderer projectileRenderer;

    private void Awake()
    {
        projectileRenderer = visual != null ? visual.GetComponentInChildren<SpriteRenderer>() : null;
        ToadSprites.Ensure();
        if (projectileRenderer == null)
            return;

        projectileRenderer.color = Color.white;
        if (HasProjectileArt())
            projectileRenderer.sprite = ToadSprites.Projectile[0];
        else
            projectileRenderer.sprite = SlimeArt.Glob();
    }

    public void Launch(Vector3 from, Vector3 to, float flightTime, SlimePuddle puddlePrefab, float puddleRadius, Transform puddleParent)
    {
        StartCoroutine(Fly(from, to, flightTime, puddlePrefab, puddleRadius, puddleParent));
    }

    private IEnumerator Fly(Vector3 from, Vector3 to, float flightTime, SlimePuddle puddlePrefab, float puddleRadius, Transform puddleParent)
    {
        float t = 0f;
        flightTime = Mathf.Max(0.01f, flightTime);
        bool toadArt = HasProjectileArt();

        while (t < flightTime)
        {
            float k = t / flightTime;
            transform.position = Vector3.Lerp(from, to, k);
            if (visual != null)
                visual.localPosition = Vector3.up * (4f * arcHeight * k * (1f - k));

            if (toadArt && projectileRenderer != null)
            {
                int frame = Mathf.FloorToInt(t * 12f) % ToadSprites.Projectile.Length;
                if (ToadSprites.Projectile[frame] != null)
                    projectileRenderer.sprite = ToadSprites.Projectile[frame];
            }
            else if (visual != null)
            {
                visual.Rotate(0f, 0f, 540f * Time.deltaTime);
            }

            t += Time.deltaTime;
            yield return null;
        }

        transform.position = to;
        SlimePuddle.Spawn(puddlePrefab, to, puddleRadius, puddleParent);
        ToadVomitSplash.Spawn(to, puddleParent);
        AudioManager.PlaySfx(GameSfx.ToadSpitPoison);

        if (!toadArt)
        {
            GooFx.Droplets(to, puddleParent, 12, 2f, 4.6f, 0.5f, 9f, SlimeArt.Light, SlimeArt.Base, 0.09f, 0.2f);
            GooFx.Ring(to, puddleParent, new Color(SlimeArt.Bright.r / 255f, SlimeArt.Bright.g / 255f, SlimeArt.Bright.b / 255f, 0.8f), 0.8f, Mathf.Max(1.2f, puddleRadius * 1.6f), 0.4f, 0.55f);
        }

        Destroy(gameObject);
    }

    static bool HasProjectileArt()
    {
        return ToadSprites.Projectile != null && ToadSprites.Projectile.Length > 0 && ToadSprites.Projectile[0] != null;
    }
}

public class ToadVomitSplash : MonoBehaviour
{
    float start;

    public static void Spawn(Vector3 position, Transform parent)
    {
        ToadSprites.Ensure();
        if (ToadSprites.Splash == null || ToadSprites.Splash.Length == 0 || ToadSprites.Splash[0] == null)
            return;

        GameObject go = new GameObject("VomitSplash");
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
        renderer.sprite = ToadSprites.Splash[0];
        renderer.sortingOrder = 6;
        go.AddComponent<ToadVomitSplash>();
    }

    void Awake()
    {
        start = Time.time;
    }

    void Update()
    {
        SpriteRenderer renderer = GetComponent<SpriteRenderer>();
        int frame = Mathf.FloorToInt((Time.time - start) * 10f);
        if (ToadSprites.Splash == null || frame >= ToadSprites.Splash.Length)
        {
            Destroy(gameObject);
            return;
        }

        if (renderer != null && ToadSprites.Splash[frame] != null)
            renderer.sprite = ToadSprites.Splash[frame];
    }
}
