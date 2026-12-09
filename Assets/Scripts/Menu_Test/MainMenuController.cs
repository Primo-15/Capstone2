using UnityEngine;
using UnityEngine.SceneManagement;

public class MainMenuController : MonoBehaviour
{
    [Header("Menu Panels")]
    public GameObject mainButtonsPanel;
    public GameObject chapterbuttonsPanel; // Drag ChapterButtons_Panel here
    public GameObject aboutPanel;
    public GameObject settingsPanel;

    [Header("Buttons")]
    public GameObject continueButtonObj;   // Drag Continue_Menu button here
    public GameObject chaptersButtonObj;   // Drag Chapters_Menu button here

    void Start()
    {
        // Always ensure sub-panels start closed when the menu loads
        if (chapterbuttonsPanel != null) chapterbuttonsPanel.SetActive(false);
        if (mainButtonsPanel != null) mainButtonsPanel.SetActive(true);

        // Hide CONTINUE button if no save file exists
        if (!SaveSystem.HasSave() && continueButtonObj != null)
        {
            continueButtonObj.SetActive(false);
        }

        // Hide CHAPTERS button on the main list until the game is completed
        if (!SaveSystem.IsGameCompleted() && chaptersButtonObj != null)
        {
            chaptersButtonObj.SetActive(false);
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
        SaveSystem.IsChapterReplayMode = false;

        SaveData data = SaveSystem.Load();

        if (data == null)
        {
            Debug.LogWarning("No save file found.");
            return;
        }

        // Always start the saved map from its beginning.
        data.completedQuestIds.Clear();
        data.hasPosition = false;

        // Preserve remaining hearts when continuing M3 so the player cannot refill hearts via Main Menu.
        if (data.sceneName == "M3")
        {
            int savedHearts = data.m3Hearts > 0 ? data.m3Hearts : PlayerStats.MaxHearts;
            PlayerStats.SetHearts(savedHearts);
        }
        else
        {
            PlayerStats.ResetAll();
        }

        SaveSystem.Pending = data;
        SaveSystem.PendingSpawn = data;

        // Restore empty quest progress.
        if (QuestManager.Instance != null)
            QuestManager.Instance.ApplyPendingSave();

        Debug.Log(
            $"Continuing from the beginning of {data.sceneName}"
        );

        SceneManager.LoadScene(data.sceneName);
        
    }

    public void LoadChapter(string sceneName)
    {
        SceneManager.LoadScene(sceneName);
    }

    // --- SUB-PANEL NAVIGATION ---

    public void OpenChapters()
    {
        mainButtonsPanel.SetActive(false);
        if (chapterbuttonsPanel != null) chapterbuttonsPanel.SetActive(true);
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

    // Assign this to Chapter_BackButton's On Click () event
    public void BackToMain()
    {
        if (chapterbuttonsPanel != null) chapterbuttonsPanel.SetActive(false);
        mainButtonsPanel.SetActive(true);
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
