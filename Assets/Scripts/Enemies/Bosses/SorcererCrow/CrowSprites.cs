using UnityEngine;

/// <summary>
/// Hojas del cuervo en Resources/Crow. Cada ataque usa su propia cantidad de cuadros.
/// </summary>
public static class CrowSprites
{
    const float BodyPpu = 64f;

    public static Sprite[] Idle1 { get; private set; }
    public static Sprite[] Idle2 { get; private set; }
    public static Sprite[] Intro { get; private set; }
    public static Sprite[] Phase2Intro { get; private set; }
    public static Sprite[] ShootIntro1 { get; private set; }
    public static Sprite[] Shoot1 { get; private set; }
    public static Sprite[] ShootIntro2 { get; private set; }
    public static Sprite[] Shoot2 { get; private set; }
    public static Sprite[] Scream1 { get; private set; }
    public static Sprite[] Scream2 { get; private set; }
    public static Sprite[] FakeDeath { get; private set; }
    public static Sprite[] Death { get; private set; }
    public static Sprite[] FistOpen1 { get; private set; }
    public static Sprite[] FistIdle1 { get; private set; }
    public static Sprite[] FistClose1 { get; private set; }
    public static Sprite[] FistOpen2 { get; private set; }
    public static Sprite[] FistIdle2 { get; private set; }
    public static Sprite[] FistClose2 { get; private set; }
    public static Sprite[] RavenHurt { get; private set; }
    public static Sprite[] RavenParry { get; private set; }
    public static Sprite OrbHurt { get; private set; }
    public static Sprite OrbParry { get; private set; }
    public static Sprite PortalIdle { get; private set; }
    public static Sprite[] PortalOpen { get; private set; }
    public static Sprite[] PortalClose { get; private set; }
    public static Sprite[] PortalFistOpen { get; private set; }
    public static Sprite[] PortalFistClose { get; private set; }

    static bool ready;

    public static void Ensure()
    {
        if (ready)
            return;

        Idle1 = Slice("Crow/Idle1", 16, BodyPpu);
        Idle2 = Slice("Crow/Idle2", 16, BodyPpu);
        Intro = Slice("Crow/Intro", 38, BodyPpu);
        Phase2Intro = Slice("Crow/Phase2Intro", 28, BodyPpu);
        ShootIntro1 = Slice("Crow/ShootIntro1", 11, BodyPpu);
        Shoot1 = Slice("Crow/Shoot1", 4, BodyPpu);
        ShootIntro2 = Slice("Crow/ShootIntro2", 9, BodyPpu);
        Shoot2 = Slice("Crow/Shoot2", 4, BodyPpu);
        Scream1 = Slice("Crow/Scream1", 19, BodyPpu);
        Scream2 = Slice("Crow/Scream2", 19, BodyPpu);
        FakeDeath = Slice("Crow/FakeDeath", 8, BodyPpu);
        Death = Slice("Crow/Death", 25, BodyPpu);
        FistOpen1 = Slice("Crow/FistOpen1", 7, BodyPpu);
        FistIdle1 = Slice("Crow/FistIdle1", 5, BodyPpu);
        FistClose1 = Slice("Crow/FistClose1", 10, BodyPpu);
        FistOpen2 = Slice("Crow/FistOpen2", 7, BodyPpu);
        FistIdle2 = Slice("Crow/FistIdle2", 5, BodyPpu);
        FistClose2 = Slice("Crow/FistClose2", 10, BodyPpu);
        RavenHurt = Slice("Crow/RavenHurt", 10, BodyPpu);
        RavenParry = Slice("Crow/RavenParry", 10, BodyPpu);
        OrbHurt = Single("Crow/OrbHurt", 50f);
        OrbParry = Single("Crow/OrbParry", 50f);
        PortalIdle = Single("Crow/PortalIdle", BodyPpu);
        PortalOpen = Slice("Crow/PortalOpen", 7, BodyPpu);
        PortalClose = Slice("Crow/PortalClose", 5, BodyPpu);
        PortalFistOpen = Slice("Crow/PortalFistOpen", 9, BodyPpu);
        PortalFistClose = Slice("Crow/PortalFistClose", 9, BodyPpu);
        ready = Idle1 != null && Idle1.Length > 0;
    }

    public static bool HasBody => Idle1 != null && Idle1.Length > 0;

    static Sprite Single(string path, float pixelsPerUnit)
    {
        Texture2D texture = Resources.Load<Texture2D>(path);
        if (texture == null)
            return null;

        return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), pixelsPerUnit, 0, SpriteMeshType.FullRect);
    }

    static Sprite[] Slice(string path, int frameCount, float pixelsPerUnit)
    {
        Texture2D texture = Resources.Load<Texture2D>(path);
        if (texture == null || frameCount <= 0)
            return System.Array.Empty<Sprite>();

        Sprite[] frames = new Sprite[frameCount];
        for (int i = 0; i < frameCount; i++)
        {
            int x = Mathf.RoundToInt(i * texture.width / (float)frameCount);
            int next = Mathf.RoundToInt((i + 1) * texture.width / (float)frameCount);
            frames[i] = Sprite.Create(
                texture,
                new Rect(x, 0f, Mathf.Max(1, next - x), texture.height),
                new Vector2(0.5f, 0.5f),
                pixelsPerUnit,
                0,
                SpriteMeshType.FullRect);
        }

        return frames;
    }
}
