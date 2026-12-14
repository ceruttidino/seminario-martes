using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerInteraction : MonoBehaviour
{
    [Header("Configuración de Interacción")]
    public float interactionRadius = 1.5f;
    public LayerMask interactableLayer;
    public Transform interactionPoint;

    private IInteractable currentInteractable;
    private bool interactQueued;

    [Tooltip("OBSOLETO: el cartel de la tecla F ahora lo dibuja cada objeto interactuable (InteractPrompt, con la fuente del juego). Este texto viejo queda apagado.")]
    [SerializeField] private GameObject interactableAdvice;

    private void Awake()
    {
        // El texto "F" que colgaba del jugador usaba la fuente por defecto de TextMeshPro y no la del resto del juego.
        // Ahora el cartel aparece sobre el pozo / puerta / item, asi que el viejo se apaga para no duplicar la letra.
        if (interactableAdvice != null)
            interactableAdvice.SetActive(false);
    }

    private void Update()
    {
        if (GamePause.IsGameplayFrozen)
        {
            interactQueued = false;
            return;
        }

        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null && movement.IsActionLocked)
        {
            interactQueued = false;
            return;
        }

        CheckNearbyInteractables();

        // CAMBIADO: antes leía Keyboard.current.fKey directo
        if (interactQueued && currentInteractable != null)
            currentInteractable.Interact();

        interactQueued = false;
    }

    public void OnInteract(InputAction.CallbackContext context)
    {
        if (context.performed)
            interactQueued = true;
    }

    private void CheckNearbyInteractables()
    {
        Vector2 origin = interactionPoint == null ? (Vector2)transform.position : (Vector2)interactionPoint.position;
        Collider2D[] colliders = Physics2D.OverlapCircleAll(origin, interactionRadius, interactableLayer);

        IInteractable foundInteractable = null;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < colliders.Length; i++)
        {
            Collider2D col = colliders[i];
            if (col == null || !col.enabled)
                continue;

            IInteractable candidate = col.GetComponent<IInteractable>();
            if (candidate == null)
                candidate = col.GetComponentInParent<IInteractable>();
            if (candidate == null)
                continue;

            float distance = Vector2.Distance(origin, col.bounds.ClosestPoint(origin));
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            foundInteractable = candidate;
        }

        if (currentInteractable != foundInteractable)
        {
            if (currentInteractable != null)
                currentInteractable.ShowHighlight(false);

            currentInteractable = foundInteractable;

            if (currentInteractable != null)
                currentInteractable.ShowHighlight(true);
        }
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(interactionPoint == null ? transform.position : interactionPoint.position, interactionRadius);
    }
}
