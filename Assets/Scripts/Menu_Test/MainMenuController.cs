using UnityEngine;
using UnityEngine.SceneManagement;

// ': MonoBehaviour' tells Unity this script can be attached to a GameObject (like MainMenu_Canvas).
public class MainMenuController : MonoBehaviour
{
    // [Header("...")] is a Unity visual helper. It does NOT affect gameplay;
    // it simply draws a bold title in the Inspector to keep your slots organized.
    [Header("Menu Panels")]

    // Writing 'public GameObject ...' tells Unity to create an empty drag-and-drop slot
    // in the Inspector. You drag your UI panels from the Hierarchy into these slots
    // so the script knows which panel to turn on or off.
    public GameObject mainButtonsPanel;
    public GameObject chaptersPanel;
    public GameObject aboutPanel;
    public GameObject settingsPanel;

    [Header("Buttons")]
    // Another drag-and-drop slot specifically for your 'Continue_Menu' object
    // so we can hide it completely if the player hasn't played yet.
    public GameObject continueButtonObj;

    // Start() is a special Unity function that runs automatically ONE TIME
    // on the exact frame the Main Menu scene loads.
    void Start()
    {
        if (!SaveSystem.HasSave())
        {
            if (continueButtonObj != null)
            {
                continueButtonObj.SetActive(false);
            }
        }
        if(!SaveSystem.IsGameCompleted())
        {
            if (chaptersPanel != null)
            {
                chaptersPanel.SetActive(false);
            }
        }
    }

    // --- BUTTON FUNCTIONS ---

    public void StartNewGame()
    {
        PlayerPrefs.SetInt("SavedChapter", 1);
        PlayerPrefs.Save();

        SceneManager.LoadScene("M1");
    }

    public void ContinueGame()
    {
        // Reads the last saved chapter number (defaults to 1 if nothing is found).
        int savedChapter = PlayerPrefs.GetInt("SavedChapter", 1);

        // Combines the letter "M" with the saved number (e.g., "M" + 3 = "M3") and loads that scene.
        SceneManager.LoadScene("M" + savedChapter);
    }

    // Called by your Chapter selection buttons.
    // The '(string sceneName)' part creates a text box in the button's On Click() event
    // where you can type "M1", "M2", "M3", etc. directly in the Inspector.
    public void LoadChapter(string sceneName)
    {
        SceneManager.LoadScene(sceneName);
    }

    // --- SUB-PANEL NAVIGATION ---
    // Instead of loading a whole new scene for sub-menus, we simply hide the main buttons
    // and reveal the chosen panel sitting on top of the same 3D diorama.

    public void OpenChapters()
    {
        mainButtonsPanel.SetActive(false); // Hides START GAME, CONTINUE, etc.
        if (chaptersPanel != null) chaptersPanel.SetActive(true); // Shows Chapters panel
    }

    public void OpenAbout()
    {
        mainButtonsPanel.SetActive(false);
        if (aboutPanel != null) aboutPanel.SetActive(true);
    }

    public void OpenSettings()
    {
        mainButtonsPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(true);
    }

    // Called by any "Back" button inside Chapters, About, or Settings:
    public void BackToMain()
    {
        // Hides all sub-panels safely, then brings the main buttons back.
        if (chaptersPanel != null) chaptersPanel.SetActive(false);
        if (aboutPanel != null) aboutPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(false);
        mainButtonsPanel.SetActive(true);
    }

    // Called when clicking QUIT GAME:
    public void QuitGame()
    {
        // Closes the built game application (note: Unity ignores this inside the Editor preview).
        if (Application.isEditor)
        {
            // If you're testing in the Unity Editor, this will stop play mode instead of quitting the Editor.
            UnityEditor.EditorApplication.isPlaying = false;
        }
        else
        {
            // If you're running the built game, this will quit the application.
            Application.Quit();
        }
    }
}
