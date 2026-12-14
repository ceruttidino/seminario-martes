using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public class MainMenu : MonoBehaviour
{
    [SerializeField] private GameObject menuCanvas;
    [SerializeField] private GameObject settingsCanvas;

    private void Update()
    {
        if (settingsCanvas == null || !settingsCanvas.activeSelf) return;

        Gamepad gamepad = Gamepad.current;
        if (gamepad != null && gamepad.buttonEast.wasPressedThisFrame)
            GoToMainMenu();
    }

    public void StartGame()
    {
        SceneManager.LoadScene("Gym");
    }

    public void SettingsMenu()
    {
        menuCanvas.SetActive(false);
        settingsCanvas.SetActive(true);
    }

    public void GoToMainMenu()
    {
        menuCanvas.SetActive(true);
        settingsCanvas.SetActive(false);
    }
    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
