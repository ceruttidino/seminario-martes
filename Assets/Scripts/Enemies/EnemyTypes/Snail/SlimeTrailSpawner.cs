using UnityEngine;

// Ahora alimenta una línea de baba continua (SlimeTrail) que sigue al caracol.
// Toda la configuración (grosor, color, duración, daño) se edita acá, en el Inspector del caracol.
public class SlimeTrailSpawner : MonoBehaviour
{
    [Tooltip("De dónde sale la baba respecto al pivot del caracol. Si el pivot está en el centro, bajalo un poco para que salga del 'piso' (ej: 0, -0.15).")]
    [SerializeField] private Vector2 trailOffset = Vector2.zero;

    [SerializeField] private SlimeTrailSettings settings = new SlimeTrailSettings();

    private SlimeTrail trail;

    private Vector2 TrailOrigin => (Vector2)transform.position + trailOffset;

    private void Start()
    {
        EnsureTrail();
    }

    private void Update()
    {
        EnsureTrail();
        trail.Feed(TrailOrigin);
    }

    // la baba vive aparte (como hija de la room, igual que los SlimeTile viejos),
    // así no se mueve con el caracol y sigue ahí si el caracol muere.
    private void EnsureTrail()
    {
        if (trail != null) return;
        trail = SlimeTrail.Create(settings, transform.parent, gameObject);
    }

    // si el caracol muere, la baba que dejó se termina de secar sola y después se borra
    private void OnDestroy()
    {
        if (trail != null)
            trail.Release();
    }
}
