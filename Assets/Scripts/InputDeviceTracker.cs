using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Recuerda si lo ultimo que uso el jugador fue el joystick o el teclado/mouse.
/// Sirve para mostrar el icono correcto en los carteles (la "F" o el boton Cuadrado).
/// No hace falta ponerlo en ninguna escena: se inicializa solo al arrancar el juego.
/// </summary>
public static class InputDeviceTracker
{
    public static bool UsingGamepad { get; private set; }

    /// <summary>Se dispara cuando el jugador cambia de teclado a joystick o al reves.</summary>
    public static event System.Action Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        // Sin teclado conectado (por ejemplo en consola) arranca en modo joystick
        UsingGamepad = Keyboard.current == null && Gamepad.current != null;

        InputSystem.onActionChange -= OnActionChange;
        InputSystem.onActionChange += OnActionChange;
    }

    // Cada vez que se usa una accion del asset, se fija de que dispositivo vino
    private static void OnActionChange(object obj, InputActionChange change)
    {
        if (change != InputActionChange.ActionPerformed)
            return;

        if (!(obj is InputAction action) || action.activeControl == null)
            return;

        bool gamepad = action.activeControl.device is Gamepad;
        if (gamepad == UsingGamepad)
            return;

        UsingGamepad = gamepad;
        Changed?.Invoke();
    }
}
