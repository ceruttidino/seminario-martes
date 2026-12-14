using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Ponelo en cada panel de menu (pausa, settings, controles, menu principal, game over...).
/// Cuando se juega con joystick, deja seleccionado un boton del panel para poder navegar con el stick o la cruceta
/// y apretar con X. Con mouse no hace nada, asi que el menu se sigue usando igual que antes.
/// </summary>
public class MenuFocus : MonoBehaviour
{
    [Tooltip("Boton (o slider, toggle...) que queda seleccionado al abrir este panel con joystick. Si queda vacio, usa el primero que encuentre.")]
    [SerializeField] private Selectable firstSelected;

    private void OnEnable()
    {
        if (InputDeviceTracker.UsingGamepad)
            SelectFirst();
    }

    private void Update()
    {
        if (!InputDeviceTracker.UsingGamepad)
            return;

        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
            return;

        // Si no hay nada seleccionado (o lo seleccionado se apago, por ejemplo al cambiar de panel),
        // vuelve a seleccionar el primer boton. Asi el joystick nunca queda "perdido".
        GameObject selected = eventSystem.currentSelectedGameObject;
        if (selected == null || !selected.activeInHierarchy)
            SelectFirst();
    }

    private void SelectFirst()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
            return;

        Selectable target = firstSelected;
        if (target == null || !target.IsActive() || !target.IsInteractable())
            target = GetComponentInChildren<Selectable>();

        if (target == null)
            return;

        eventSystem.SetSelectedGameObject(target.gameObject);
    }
}
