using UnityEngine;

/// <summary>
/// Una sola animación a la vez en el cuerpo del sapo.
/// El tornado solo se muestra durante el ataque de remolino, nunca encima del idle.
/// </summary>
public class ToadBossVisual : MonoBehaviour
{
    const float IdleFps = 8f;
    const float BossScale = 2.4f;
    const float VomitFps = 12f;
    const float TornadoIntroFps = 12f;
    const float TornadoFps = 10f;

    SpriteRenderer body;
    Sprite[] frames = System.Array.Empty<Sprite>();
    float time;
    float fps = IdleFps;
    bool loop = true;
    bool holdLast;
    Vector2 facing = Vector2.down;

    public void Initialize(SpriteRenderer bodyRenderer, Transform mouthPoint)
    {
        body = bodyRenderer;
        ToadSprites.Ensure();
        transform.localScale = Vector3.one * BossScale;
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name == "Tornado")
                Destroy(child.gameObject);
        }
        if (mouthPoint != null && mouthPoint.parent == transform)
            mouthPoint.localPosition = new Vector3(0f, 0.1f, 0f);

        PlayIdle();
    }

    public void SetFacing(Vector2 direction)
    {
        if (direction.sqrMagnitude > 0.0001f)
            facing = direction;
    }

    public void PlayIdle()
    {
        Play(ToadSprites.Idle, IdleFps, true, false);
    }

    public void PlayHop(Vector2 direction, float duration)
    {
        SetFacing(direction);
        Sprite[] hop = HopFrames();
        float rate = hop.Length / Mathf.Max(0.2f, duration);
        Play(hop, rate, false, true);
    }

    public void PlayVomit()
    {
        Play(ToadSprites.VomitBody, VomitFps, false, false);
    }

    public float PlayTornadoIntro()
    {
        Sprite[] intro = ToadSprites.TornadoIntro;
        Play(intro, TornadoIntroFps, false, true);
        if (intro == null || intro.Length == 0)
            return 0.4f;
        return intro.Length / TornadoIntroFps;
    }

    public void PlayTornadoLoop()
    {
        Play(ToadSprites.Tornado, TornadoFps, true, false);
    }

    public void PlayDeath()
    {
        enabled = false;
    }

    void Play(Sprite[] clip, float rate, bool loops, bool stayOnLastFrame)
    {
        frames = clip != null && clip.Length > 0 ? clip : ToadSprites.Idle;
        fps = Mathf.Max(1f, rate);
        loop = loops && frames != null && frames.Length > 1;
        holdLast = stayOnLastFrame;
        time = 0f;
        ApplyFrame();
    }

    Sprite[] HopFrames()
    {
        if (facing.y > 0.5f && ToadSprites.JumpBack != null && ToadSprites.JumpBack.Length > 0)
            return ToadSprites.JumpBack;
        if (facing.x > 0.5f && ToadSprites.JumpRight != null && ToadSprites.JumpRight.Length > 0)
            return ToadSprites.JumpRight;
        if (facing.x < -0.5f && ToadSprites.JumpLeft != null && ToadSprites.JumpLeft.Length > 0)
            return ToadSprites.JumpLeft;
        if (ToadSprites.JumpFront != null && ToadSprites.JumpFront.Length > 0)
            return ToadSprites.JumpFront;
        return ToadSprites.Idle;
    }

    void Update()
    {
        if (body == null || frames == null || frames.Length == 0)
            return;

        time += Time.deltaTime;
        ApplyFrame();
    }

    void ApplyFrame()
    {
        if (body == null || frames == null || frames.Length == 0)
            return;

        int index = Mathf.FloorToInt(time * fps);
        if (loop)
            index = index % frames.Length;
        else if (index >= frames.Length)
        {
            if (holdLast)
                index = frames.Length - 1;
            else
            {
                PlayIdle();
                return;
            }
        }

        Sprite sprite = frames[Mathf.Clamp(index, 0, frames.Length - 1)];
        if (sprite != null)
        {
            body.flipX = false;
            body.sprite = sprite;
        }
    }
}
