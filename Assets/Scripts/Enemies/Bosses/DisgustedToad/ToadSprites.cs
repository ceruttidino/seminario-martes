using UnityEngine;

/// <summary>
/// Hojas del sapo en Resources/Toad. El idle es de 128 px; el resto de las hojas de ataque son de 64 px.
/// </summary>
public static class ToadSprites
{
    public static Sprite[] Idle { get; private set; }
    public static Sprite[] JumpFront { get; private set; }
    public static Sprite[] JumpBack { get; private set; }
    public static Sprite[] JumpLeft { get; private set; }
    public static Sprite[] JumpRight { get; private set; }
    public static Sprite[] VomitBody { get; private set; }
    public static Sprite[] TornadoIntro { get; private set; }
    public static Sprite[] Tornado { get; private set; }
    public static Sprite[] Tongue { get; private set; }
    public static Sprite[] Projectile { get; private set; }
    public static Sprite[] Splash { get; private set; }

    static bool ready;

    public static void Ensure()
    {
        if (ready)
            return;

        Idle = Slice("Toad/Idle", 128, 128, 128f, new Vector2(0.5f, 0.5f));
        JumpFront = Slice("Toad/JumpFront", 64, 64, 64f, new Vector2(0.5f, 0.5f));
        JumpBack = Slice("Toad/JumpBack", 64, 64, 64f, new Vector2(0.5f, 0.5f));
        JumpLeft = Slice("Toad/JumpLeft", 64, 64, 64f, new Vector2(0.5f, 0.5f));
        JumpRight = Slice("Toad/JumpRight", 64, 64, 64f, new Vector2(0.5f, 0.5f));
        VomitBody = SliceCount("Toad/VomitBody", 35, 64f, new Vector2(0.5f, 0.5f));
        TornadoIntro = Slice("Toad/TornadoIntro", 64, 64, 64f, new Vector2(0.5f, 0.5f));
        Tornado = Slice("Toad/Tornado", 64, 64, 64f, new Vector2(0.5f, 0.5f));
        Tongue = Slice("Toad/Tongue", 100, 100, 128f, new Vector2(0f, 0.5f));
        Projectile = new[]
        {
            Single("Toad/Proj1", 64f),
            Single("Toad/Proj2", 64f),
            Single("Toad/Proj3", 64f),
            Single("Toad/Proj4", 64f)
        };
        Splash = new[]
        {
            Single("Toad/Splash1", 64f),
            Single("Toad/Splash2", 64f),
            Single("Toad/Splash3", 64f),
            Single("Toad/Splash4", 64f)
        };
        ready = Idle != null && Idle.Length > 0;
    }

    static Sprite Single(string path, float pixelsPerUnit)
    {
        Texture2D texture = Resources.Load<Texture2D>(path);
        if (texture == null)
            return null;

        return Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            pixelsPerUnit,
            0,
            SpriteMeshType.FullRect);
    }

    static Sprite[] Slice(string path, int frameWidth, int frameHeight, float pixelsPerUnit, Vector2 pivot)
    {
        Texture2D texture = Resources.Load<Texture2D>(path);
        if (texture == null || frameWidth <= 0)
            return System.Array.Empty<Sprite>();

        int count = Mathf.Max(1, texture.width / frameWidth);
        int height = Mathf.Min(frameHeight, texture.height);
        Sprite[] frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = Sprite.Create(
                texture,
                new Rect(i * frameWidth, texture.height - height, frameWidth, height),
                pivot,
                pixelsPerUnit,
                0,
                SpriteMeshType.FullRect);
        }

        return frames;
    }

    static Sprite[] SliceCount(string path, int frameCount, float pixelsPerUnit, Vector2 pivot)
    {
        Texture2D texture = Resources.Load<Texture2D>(path);
        if (texture == null || frameCount <= 0)
            return System.Array.Empty<Sprite>();

        Sprite[] frames = new Sprite[frameCount];
        for (int i = 0; i < frameCount; i++)
        {
            int x = Mathf.RoundToInt(i * texture.width / (float)frameCount);
            int next = Mathf.RoundToInt((i + 1) * texture.width / (float)frameCount);
            int width = Mathf.Max(1, next - x);
            frames[i] = Sprite.Create(
                texture,
                new Rect(x, 0f, width, texture.height),
                pivot,
                pixelsPerUnit,
                0,
                SpriteMeshType.FullRect);
        }

        return frames;
    }
}
