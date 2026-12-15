using UnityEngine;

/// <summary>
/// Corta los sprites del sapo (Resources/Toad) una sola vez. Las hojas se parten en cuadros del mismo tamaño.
/// </summary>
public static class ToadSprites
{
    const float PixelsPerUnit = 128f;

    public static Sprite[] Idle { get; private set; }
    public static Sprite Back { get; private set; }
    public static Sprite Left { get; private set; }
    public static Sprite Right { get; private set; }
    public static Sprite JumpAir { get; private set; }
    public static Sprite JumpLand { get; private set; }
    public static Sprite VomitPrep { get; private set; }
    public static Sprite VomitOpen { get; private set; }
    public static Sprite[] Tongue { get; private set; }
    public static Sprite Tornado { get; private set; }
    public static Sprite Vomit { get; private set; }

    static bool ready;

    public static void Ensure()
    {
        if (ready)
            return;

        Idle = Slice("Toad/Idle", 128, 128, new Vector2(0.5f, 0.5f));
        Back = Single("Toad/Back");
        Left = Single("Toad/Left");
        Right = Single("Toad/Right");
        JumpAir = Single("Toad/JumpAir");
        JumpLand = Single("Toad/JumpLand");
        VomitPrep = Single("Toad/VomitPrep");
        VomitOpen = Single("Toad/VomitOpen");
        Tongue = Slice("Toad/Tongue", 100, 100, new Vector2(0f, 0.5f));
        Tornado = Single("Toad/Tornado");
        Vomit = Single("Toad/Vomit");
        ready = Idle != null && Idle.Length > 0;
    }

    static Sprite Single(string path)
    {
        Texture2D texture = Resources.Load<Texture2D>(path);
        if (texture == null)
            return null;

        return Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            PixelsPerUnit,
            0,
            SpriteMeshType.FullRect);
    }

    static Sprite[] Slice(string path, int frameWidth, int frameHeight, Vector2 pivot)
    {
        Texture2D texture = Resources.Load<Texture2D>(path);
        if (texture == null || frameWidth <= 0)
            return System.Array.Empty<Sprite>();

        int count = Mathf.Max(1, texture.width / frameWidth);
        Sprite[] frames = new Sprite[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = Sprite.Create(
                texture,
                new Rect(i * frameWidth, 0f, frameWidth, frameHeight),
                pivot,
                PixelsPerUnit,
                0,
                SpriteMeshType.FullRect);
        }

        return frames;
    }
}
