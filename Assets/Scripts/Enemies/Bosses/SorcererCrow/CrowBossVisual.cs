using UnityEngine;

/// <summary>
/// Reproduce un cuadro por vez del cuervo. El resto del jefe no cambia de mecánica.
/// </summary>
public class CrowBossVisual : MonoBehaviour
{
    const float IdleFps = 8f;
    const float ActionFps = 10f;
    const float BodyScale = 2.7f;

    SpriteRenderer body;
    Sprite[] frames = System.Array.Empty<Sprite>();
    float time;
    float fps = IdleFps;
    bool loop = true;
    bool possessed;

    public bool IsIdle { get; private set; }

    public void Initialize(SpriteRenderer renderer)
    {
        body = renderer;
        CrowSprites.Ensure();
        if (!CrowSprites.HasBody)
            return;

        transform.localScale = Vector3.one * BodyScale;
        PlayIdle(false);
    }

    public void SetPossessed(bool value)
    {
        possessed = value;
        if (IsIdle)
            PlayIdle(value);
    }

    public void PlayIdle(bool phaseTwo)
    {
        possessed = phaseTwo;
        IsIdle = true;
        Play(phaseTwo ? CrowSprites.Idle2 : CrowSprites.Idle1, IdleFps, true);
    }

    public float PlayIntro()
    {
        return PlayOnce(CrowSprites.Intro);
    }

    public float PlayShootIntro()
    {
        return PlayOnce(possessed ? CrowSprites.ShootIntro2 : CrowSprites.ShootIntro1);
    }

    public void PlayShoot()
    {
        IsIdle = false;
        Play(possessed ? CrowSprites.Shoot2 : CrowSprites.Shoot1, ActionFps, true);
    }

    public float PlayScream()
    {
        return PlayOnce(possessed ? CrowSprites.Scream2 : CrowSprites.Scream1);
    }

    public float PlayFistOpen()
    {
        return PlayOnce(possessed ? CrowSprites.FistOpen2 : CrowSprites.FistOpen1);
    }

    public void PlayFistIdle()
    {
        IsIdle = false;
        Play(possessed ? CrowSprites.FistIdle2 : CrowSprites.FistIdle1, ActionFps, true);
    }

    public float PlayFistClose()
    {
        return PlayOnce(possessed ? CrowSprites.FistClose2 : CrowSprites.FistClose1);
    }

    public float PlayFakeDeath()
    {
        return PlayOnce(CrowSprites.FakeDeath);
    }

    public float PlayPhase2Intro()
    {
        return PlayOnce(CrowSprites.Phase2Intro);
    }

    public float PlayDeath()
    {
        return PlayOnce(CrowSprites.Death);
    }

    float PlayOnce(Sprite[] clip)
    {
        IsIdle = false;
        Play(clip, ActionFps, false);
        if (clip == null || clip.Length == 0)
            return 0.4f;
        return clip.Length / ActionFps;
    }

    void Play(Sprite[] clip, float rate, bool loops)
    {
        if (clip == null || clip.Length == 0)
            clip = possessed ? CrowSprites.Idle2 : CrowSprites.Idle1;

        frames = clip;
        fps = Mathf.Max(1f, rate);
        loop = loops && frames != null && frames.Length > 1;
        time = 0f;
        Apply();
    }

    void Update()
    {
        if (body == null || frames == null || frames.Length == 0)
            return;

        time += Time.deltaTime;
        Apply();
    }

    void Apply()
    {
        int index = Mathf.FloorToInt(time * fps);
        if (loop)
            index %= frames.Length;
        else
            index = Mathf.Min(index, frames.Length - 1);

        Sprite sprite = frames[index];
        if (sprite == null)
            return;

        body.flipX = false;
        body.sprite = sprite;
    }
}
