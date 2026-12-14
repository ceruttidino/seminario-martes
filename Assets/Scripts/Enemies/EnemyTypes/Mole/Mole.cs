using System.Collections;
using UnityEngine;

public class Mole : MonoBehaviour
{
    [Header("Steal")]
    [SerializeField] private LayerMask player;
    [SerializeField] private float yoinkRange = 2f;
    [SerializeField] private bool canStealScrap;
    [SerializeField] private int ammountScrapStolen;
    [SerializeField] private bool canStealKey;

    [Header("Timing")]
    [SerializeField] private float spawnDuration = 0.5f;
    [SerializeField] private float hitDelay = 0.2f;
    [SerializeField] private float attackCooldown = 1.5f; // desde que pega hasta que puede volver a atacar
    [SerializeField] private float checkInterval = 0.1f;  // cada cuánto chequea si el player está cerca
    [SerializeField] private bool attackOnce = false;     // true = emboscada de un solo golpe

    [Header("Animation")]
    [SerializeField] private Animator animator;
    [SerializeField] private SpriteRenderer sr;
    [SerializeField] private bool leftClipFacesLeft = true;

    private static readonly int AttackX = Animator.StringToHash("AttackX");
    private static readonly int AttackY = Animator.StringToHash("AttackY");
    private static readonly int AttackTrig = Animator.StringToHash("Attack");

    private void Start()
    {
        StartCoroutine(AttackRoutine());
    }

    private IEnumerator AttackRoutine()
    {
        yield return new WaitForSeconds(spawnDuration);

        WaitForSeconds wait = new WaitForSeconds(checkInterval);

        while (true)
        {
            Collider2D target = Physics2D.OverlapCircle(transform.position, yoinkRange, player);

            if (target == null)
            {
                yield return wait;
                continue;
            }

            PlayAttackAnim(target.transform.position);

            yield return new WaitForSeconds(hitDelay);
            Steal();

            if (attackOnce) yield break;

            yield return new WaitForSeconds(attackCooldown);
        }
    }

    private void PlayAttackAnim(Vector2 targetPos)
    {
        Vector2 dir = targetPos - (Vector2)transform.position;

        Vector2 snapped = Mathf.Abs(dir.x) > Mathf.Abs(dir.y)
            ? new Vector2(Mathf.Sign(dir.x), 0)
            : new Vector2(0, Mathf.Sign(dir.y));

        animator.SetFloat(AttackX, snapped.x);
        animator.SetFloat(AttackY, snapped.y);

        if (snapped.x > 0) sr.flipX = leftClipFacesLeft;
        else if (snapped.x < 0) sr.flipX = !leftClipFacesLeft;
        else sr.flipX = false;

        animator.SetTrigger(AttackTrig);
    }

    private void Steal()
    {
        lastHitTime = Time.time;
        Collider2D hit = Physics2D.OverlapCircle(transform.position, yoinkRange, player);
        if (hit == null) return;

        PlayerHealth health = hit.GetComponentInParent<PlayerHealth>();
        if (health != null && health.CurrentHealth > 1)
            health.PlayerGetHurt();

        if (canStealScrap)
        {
            PlayerScrap scrap = hit.GetComponentInParent<PlayerScrap>();
            if (scrap != null)
            {
                int amountToSteal = Mathf.Min(ammountScrapStolen, scrap.CurrentScrap);
                scrap.TrySpendScrap(amountToSteal, "mole");
            }
        }

        if (canStealKey)
        {
            PlayerKeys keys = hit.GetComponentInParent<PlayerKeys>();
            if (keys != null && keys.CurrentKeys > 0)
                keys.UseKey();
        }
    }

    private bool playerInRange;
    private float lastHitTime = -999f;

    private void OnDrawGizmos()
    {
        if (Application.isPlaying)
            playerInRange = Physics2D.OverlapCircle(transform.position, yoinkRange, player) != null;

        if (Application.isPlaying && Time.time - lastHitTime < 0.15f)
            Gizmos.color = Color.white;   // flash en el momento del golpe
        else if (playerInRange)
            Gizmos.color = Color.red;     // player dentro del rango
        else
            Gizmos.color = Color.yellow;  // esperando

        Gizmos.DrawWireSphere(transform.position, yoinkRange);
    }
}