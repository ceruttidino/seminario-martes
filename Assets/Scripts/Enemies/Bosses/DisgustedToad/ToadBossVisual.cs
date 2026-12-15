using UnityEngine;

/// <summary>
/// Sprites del sapo. El jefe le avisa con los mismos nombres que ya usaba el Animator
/// (InAir, Land, SlimeTell, Spit, TongueOut, Whirlwind).
/// </summary>
public class ToadBossVisual : MonoBehaviour
{
    const float IdleFps = 8f;
    const float BossScale = 2.4f;

    SpriteRenderer body;
    Transform mouth;
    SpriteRenderer tornado;
    float idleTime;
    float landUntil;
    float spitUntil;
    bool inAir;
    bool vomitPrep;
    bool whirlwind;
    Vector2 facing = Vector2.down;

    public void Initialize(SpriteRenderer bodyRenderer, Transform mouthPoint)
    {
        body = bodyRenderer;
        mouth = mouthPoint;
        ToadSprites.Ensure();

        transform.localScale = Vector3.one * BossScale;
        if (mouth != null && mouth.parent == transform)
            mouth.localPosition = new Vector3(0f, -0.12f, 0f);

        if (ToadSprites.Tornado != null)
        {
            GameObject spin = new GameObject("Tornado");
            spin.transform.SetParent(transform, false);
            tornado = spin.AddComponent<SpriteRenderer>();
            tornado.sprite = ToadSprites.Tornado;
            tornado.sortingOrder = body != null ? body.sortingOrder + 2 : 12;
            tornado.enabled = false;
            spin.transform.localScale = Vector3.one * 1.35f;
        }

        ApplySprite();
    }

    public void SetFacing(Vector2 direction)
    {
        if (direction.sqrMagnitude > 0.0001f)
            facing = direction;
    }

    public void OnAnimBool(string parameter, bool value)
    {
        if (parameter == "InAir")
            inAir = value;
    }

    public void OnAnimTrigger(string parameter)
    {
        switch (parameter)
        {
            case "Land":
                landUntil = Time.time + 0.22f;
                break;
            case "SlimeTell":
                vomitPrep = true;
                break;
            case "Spit":
                vomitPrep = false;
                spitUntil = Time.time + 0.35f;
                break;
            case "Whirlwind":
                SetWhirlwind(true);
                break;
        }
    }

    public void SetWhirlwind(bool active)
    {
        whirlwind = active;
        if (tornado != null)
            tornado.enabled = active;
    }

    public void PlayDeath()
    {
        SetWhirlwind(false);
        enabled = false;
    }

    void Update()
    {
        if (whirlwind && tornado != null)
            tornado.transform.Rotate(0f, 0f, -420f * Time.deltaTime);

        if (!inAir && Time.time >= landUntil && Time.time >= spitUntil && !vomitPrep && !whirlwind)
            idleTime += Time.deltaTime;

        ApplySprite();
    }

    void ApplySprite()
    {
        if (body == null)
            return;

        body.flipX = false;
        Sprite sprite = PickSprite();
        if (sprite != null)
            body.sprite = sprite;
    }

    Sprite PickSprite()
    {
        if (inAir && ToadSprites.JumpAir != null)
            return ToadSprites.JumpAir;

        if (Time.time < landUntil && ToadSprites.JumpLand != null)
            return ToadSprites.JumpLand;

        if (Time.time < spitUntil && ToadSprites.VomitOpen != null)
            return ToadSprites.VomitOpen;

        if (vomitPrep && ToadSprites.VomitPrep != null)
            return ToadSprites.VomitPrep;

        if (facing.y > 0.5f && ToadSprites.Back != null)
            return ToadSprites.Back;

        if (facing.x < -0.5f && ToadSprites.Left != null)
            return ToadSprites.Left;

        if (facing.x > 0.5f && ToadSprites.Right != null)
            return ToadSprites.Right;

        Sprite[] idle = ToadSprites.Idle;
        if (idle == null || idle.Length == 0)
            return null;

        int frame = Mathf.FloorToInt(idleTime * IdleFps) % idle.Length;
        return idle[frame];
    }
}
