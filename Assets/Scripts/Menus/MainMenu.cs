using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class MainMenu : MonoBehaviour
{
    [SerializeField] private GameObject menuCanvas;
    [SerializeField] private GameObject settingsCanvas;
    [SerializeField] private Button continueButton;

    private void Start()
    {
        if (continueButton == null && menuCanvas != null)
        {
            foreach (Button button in menuCanvas.GetComponentsInChildren<Button>(true))
            {
                if (button.gameObject.name == "Continue Button")
                {
                    continueButton = button;
                    break;
                }
            }
        }

        if (continueButton != null)
        {
            continueButton.onClick.AddListener(ContinueGame);
            continueButton.interactable = RunSaveSystem.HasSave;
        }
    }

    private void OnDestroy()
    {
        if (continueButton != null)
            continueButton.onClick.RemoveListener(ContinueGame);
    }

    private void Update()
    {
        if (settingsCanvas == null || !settingsCanvas.activeSelf) return;

        Gamepad gamepad = Gamepad.current;
        if (gamepad != null && gamepad.buttonEast.wasPressedThisFrame)
            GoToMainMenu();
    }

    public void StartGame()
    {
        RunSaveSystem.Clear();
        SceneManager.LoadScene("Gym");
    }

    public void ContinueGame()
    {
        if (!RunSaveSystem.RequestContinue())
            return;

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
