using UnityEngine;
using UnityEngine.Video;

public class SkipCutscene : MonoBehaviour
{
    [SerializeField] private GameObject skipPromptUI;
    [SerializeField] private GameObject videoCanvasOrOverlay; // Assign the video UI root if separate
    [SerializeField] private VideoPlayer videoPlayer;
    [SerializeField] private MonoBehaviour mapVideoController;

    private bool canSkip = true;

    private void Update()
    {
        if (!canSkip) return;

        if (Input.GetKeyDown(KeyCode.Space))
        {
            Skip();
        }
    }

    public void Skip()
    {
        if (MapVideoController.Instance != null)
        {
            MapVideoController.Instance.SkipCurrentVideo();
            canSkip = false;

            if (skipPromptUI != null)
                skipPromptUI.SetActive(false);

            if (videoPlayer == null && mapVideoController != null)
                videoPlayer = mapVideoController.GetComponentInChildren<VideoPlayer>(true);

            if (videoPlayer != null)
            {
                videoPlayer.Stop();
                if (videoPlayer.targetTexture != null)
                    videoPlayer.targetTexture.Release();
            }

            if (videoCanvasOrOverlay != null)
                videoCanvasOrOverlay.SetActive(false);

            if (mapVideoController != null)
                mapVideoController.enabled = false;

            Time.timeScale = 1f;
            //Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

    }
}
