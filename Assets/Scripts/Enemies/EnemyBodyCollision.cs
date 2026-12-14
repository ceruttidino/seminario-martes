using UnityEngine;

public class EnemyBodyCollision : MonoBehaviour
{
    private void Awake()
    {
        int playerLayer = LayerMask.NameToLayer("Player");
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        bool isBoss = GetComponent<BossBase>() != null;

        Collider2D[] colliders = GetComponents<Collider2D>();
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider2D col = colliders[i];
            if (col == null || col.isTrigger)
                continue;

            // Enemies must collide with each other.
            if (enemyLayer >= 0)
                col.excludeLayers &= ~(1 << enemyLayer);

            // CAMBIADO: antes los enemigos comunes excluian la capa Player y el jugador los atravesaba.
            // Ahora TODOS (comunes y jefes) son solidos para el jugador. Que el enemigo no empuje al jugador
            // al caminar lo resuelve EnemyMovement (se frena al llegar al cuerpo del jugador).
            if (playerLayer >= 0)
                col.excludeLayers &= ~(1 << playerLayer);
        }

        Rigidbody2D rb = GetComponent<Rigidbody2D>();
        if (rb == null)
            return;

        rb.freezeRotation = true;
        rb.gravityScale = 0f;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        if (isBoss)
        {
            rb.mass = 80f;
            return;
        }

        if (rb.mass > 20f)
            rb.mass = 8f;
    }
}