using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

public class SceneLoader : MonoBehaviour
{
    [Header("Optional Loading UI")]
    public GameObject loadingOverlay; // Optional: show a "Loading..." label while async runs

    // Guard flag prevents double-clicks from triggering multiple concurrent scene loads
    private bool isLoading = false;

    // Connect each Chapter button's OnClick() to this method
    // and type "M1", "M2", "M3", "M4", or "M5" in the Inspector string field.
    public void LoadChapter(string sceneName)
    {
        if (isLoading) return; // Ignore extra clicks while already loading

        // Verify the scene actually exists in Build Profiles before attempting to load
        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"[SceneLoader] Scene '{sceneName}' is not in File > Build Profiles!");
            return;
        }

        StartCoroutine(LoadSceneCleanly(sceneName));
    }

    private IEnumerator LoadSceneCleanly(string sceneName)
    {
        isLoading = true;

        // 1. Always restore normal time and cursor state before leaving a menu
        Time.timeScale = 1f;

        if (loadingOverlay != null)
            loadingOverlay.SetActive(true);

        // 2. LoadSceneMode.Single (the default) unloads the current scene completely
        //    so diorama meshes, terrain, and NPCs don't linger in RAM.
        AsyncOperation operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);

        // Wait until the new scene finishes loading and activating
        while (!operation.isDone)
        {
            yield return null;
        }

        // 3. Optional: Force garbage collection of unreferenced assets after heavy scene swaps
        Resources.UnloadUnusedAssets();
    }
}
