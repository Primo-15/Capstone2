using System.Collections.Generic;
using StarterAssets;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Displays the "Assets/Prefabs/AbilitiesTip" tutorial overlay immediately after Joselina's
/// second side quest ("joselina_bell_quest") completion dialogue finishes in M4:
/// - Freezes player movement, camera look, and gameplay inputs while visible.
/// - Enforces a strict 3-second minimum display duration during which all dismiss inputs are ignored.
/// - After 3 seconds, allows pressing any keyboard, mouse, or controller button to close and resume play.
/// </summary>
[DefaultExecutionOrder(-90)]
public class AbilitiesTipUI : MonoBehaviour
{
    public const float MinimumDisplaySeconds = 3.0f;

    public static AbilitiesTipUI Instance { get; private set; }
    public static bool IsOpen { get; private set; }

    [SerializeField] private Texture2D abilitiesTipTexture;
    [SerializeField] private Sprite abilitiesTipSprite;
    [SerializeField] private string followCameraName = "PlayerFollowCamera";

    private Canvas tooltipCanvas;
    private GameObject backdropObject;
    private Image tooltipImage;
    private Sprite runtimeSprite;

    private float openedAtUnscaledTime;
    private bool waitingForLateUpdateUnlock;
    private bool restoreCursorNextLateUpdate;

    private ThirdPersonController playerController;
    private StarterAssetsInputs playerInputs;
    private CursorAltToggle cursorAltToggle;
#if ENABLE_INPUT_SYSTEM
    private readonly List<PlayerInput> disabledPlayerInputs = new List<PlayerInput>();
#endif
    private readonly List<Behaviour> disabledCameraBehaviours = new List<Behaviour>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        IsOpen = false;
    }

    public static void Show(Texture2D fallbackTexture = null, Sprite fallbackSprite = null)
    {
        Scene activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid())
            return;

        if (Instance == null)
        {
            Instance = FindFirstObjectByType<AbilitiesTipUI>(FindObjectsInactive.Include);
            if (Instance == null)
            {
                GameObject host = new GameObject("AbilitiesTipCanvas");
                SceneManager.MoveGameObjectToScene(host, activeScene);
                Instance = host.AddComponent<AbilitiesTipUI>();
            }
        }

        if (fallbackTexture != null && Instance.abilitiesTipTexture == null)
            Instance.abilitiesTipTexture = fallbackTexture;

        if (fallbackSprite != null && Instance.abilitiesTipSprite == null)
            Instance.abilitiesTipSprite = fallbackSprite;

        Instance.OpenInternal();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        LoadEditorAssetIfNeeded();
        EnsureUI();

        if (backdropObject != null && !IsOpen)
            backdropObject.SetActive(false);
    }

    private void OnDisable()
    {
        if (IsOpen)
        {
            ForceCloseImmediate();
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (runtimeSprite != null)
            Destroy(runtimeSprite);
    }

    private void LoadEditorAssetIfNeeded()
    {
#if UNITY_EDITOR
        if (abilitiesTipSprite == null)
            abilitiesTipSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Prefabs/AbilitiesTip.png");

        if (abilitiesTipTexture == null)
            abilitiesTipTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Prefabs/AbilitiesTip.png");
#endif
    }

    private void EnsureUI()
    {
        if (tooltipCanvas == null)
        {
            tooltipCanvas = GetComponent<Canvas>();
            if (tooltipCanvas == null)
                tooltipCanvas = gameObject.AddComponent<Canvas>();

            tooltipCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            tooltipCanvas.sortingOrder = 950;

            CanvasScaler scaler = GetComponent<CanvasScaler>();
            if (scaler == null)
                scaler = gameObject.AddComponent<CanvasScaler>();

            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null)
                gameObject.AddComponent<GraphicRaycaster>();
        }

        if (backdropObject == null)
        {
            backdropObject = new GameObject("AbilitiesTipOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            backdropObject.transform.SetParent(transform, false);

            RectTransform backRect = backdropObject.GetComponent<RectTransform>();
            backRect.anchorMin = Vector2.zero;
            backRect.anchorMax = Vector2.one;
            backRect.offsetMin = Vector2.zero;
            backRect.offsetMax = Vector2.zero;

            Image backImg = backdropObject.GetComponent<Image>();
            backImg.color = new Color(0f, 0f, 0f, 0.58f);
            backImg.raycastTarget = true;

            GameObject tipObj = new GameObject("AbilitiesTip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            tipObj.transform.SetParent(backdropObject.transform, false);

            RectTransform tipRect = tipObj.GetComponent<RectTransform>();
            tipRect.anchorMin = new Vector2(0.5f, 0.5f);
            tipRect.anchorMax = new Vector2(0.5f, 0.5f);
            tipRect.pivot = new Vector2(0.5f, 0.5f);
            tipRect.anchoredPosition = Vector2.zero;
            tipRect.sizeDelta = new Vector2(1580f, 890f);

            tooltipImage = tipObj.GetComponent<Image>();
            tooltipImage.color = Color.white;
            tooltipImage.type = Image.Type.Simple;
            tooltipImage.preserveAspect = true;
            tooltipImage.raycastTarget = true;
        }

        RefreshSpriteAssignment();
    }

    private void RefreshSpriteAssignment()
    {
        if (tooltipImage == null)
            return;

        LoadEditorAssetIfNeeded();

        Sprite spriteToUse = abilitiesTipSprite;
        if (spriteToUse == null && abilitiesTipTexture != null)
        {
            if (runtimeSprite == null)
            {
                runtimeSprite = Sprite.Create(
                    abilitiesTipTexture,
                    new Rect(0f, 0f, abilitiesTipTexture.width, abilitiesTipTexture.height),
                    new Vector2(0.5f, 0.5f),
                    100f);
                runtimeSprite.name = "AbilitiesTip_RuntimeSprite";
            }
            spriteToUse = runtimeSprite;
        }

        if (spriteToUse != null)
            tooltipImage.sprite = spriteToUse;
    }

    private void OpenInternal()
    {
        EnsureUI();
        RefreshSpriteAssignment();

        IsOpen = true;
        waitingForLateUpdateUnlock = false;
        openedAtUnscaledTime = Time.unscaledTime;

        if (backdropObject != null)
        {
            backdropObject.transform.SetAsLastSibling();
            backdropObject.SetActive(true);
        }

        CacheAndLockPlayer();
        KeepPlayerAndCameraLocked();
    }

    private void Update()
    {
        if (!IsOpen)
            return;

        if (waitingForLateUpdateUnlock)
            return;

        KeepPlayerAndCameraLocked();

        // Enforce strict 3-second minimum display time: ignore all inputs until 3.0s have elapsed.
        float elapsed = Time.unscaledTime - openedAtUnscaledTime;
        if (elapsed < MinimumDisplaySeconds)
            return;

        if (WasAnyDismissButtonPressedThisFrame())
        {
            BeginDismiss();
        }
    }

    private void LateUpdate()
    {
        if (waitingForLateUpdateUnlock)
        {
            waitingForLateUpdateUnlock = false;
            IsOpen = false;
            UnlockPlayerAndRestoreCursor();

            // Once the tutorial tooltip is closed, reveal the Scavenge / Echolocation icons (bottom-right).
            AbilityHUD.NotifyTooltipDismissed();
            return;
        }

        if (IsOpen)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        else if (restoreCursorNextLateUpdate)
        {
            restoreCursorNextLateUpdate = false;
            ApplyGameplayCursorState();
        }
    }

    private void BeginDismiss()
    {
        if (backdropObject != null)
            backdropObject.SetActive(false);

        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);

        // Keep IsOpen true until LateUpdate of this frame so the button press that closed the tooltip
        // cannot simultaneously trigger dialogue, pause menu, jump, or ability activation in Update().
        waitingForLateUpdateUnlock = true;
    }

    private void ForceCloseImmediate()
    {
        waitingForLateUpdateUnlock = false;
        IsOpen = false;

        if (backdropObject != null)
            backdropObject.SetActive(false);

        UnlockPlayerAndRestoreCursor();
    }

    private static bool WasAnyDismissButtonPressedThisFrame()
    {
        if (Input.anyKeyDown)
            return true;

        // Explicit legacy controller button check (JoystickButton0..19)
        for (int b = 0; b <= 19; b++)
        {
            if (Input.GetKeyDown(KeyCode.JoystickButton0 + b))
                return true;
        }

#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
            return true;

        if (Mouse.current != null &&
            (Mouse.current.leftButton.wasPressedThisFrame ||
             Mouse.current.rightButton.wasPressedThisFrame ||
             Mouse.current.middleButton.wasPressedThisFrame))
        {
            return true;
        }

        Gamepad pad = Gamepad.current;
        if (pad != null && WasAnyGamepadButtonPressed(pad))
            return true;
#endif

        return false;
    }

#if ENABLE_INPUT_SYSTEM
    private static bool WasAnyGamepadButtonPressed(Gamepad pad)
    {
        ButtonControl[] buttons =
        {
            pad.buttonSouth,
            pad.buttonEast,
            pad.buttonWest,
            pad.buttonNorth,
            pad.startButton,
            pad.selectButton,
            pad.leftShoulder,
            pad.rightShoulder,
            pad.leftTrigger,
            pad.rightTrigger,
            pad.leftStickButton,
            pad.rightStickButton,
            pad.dpad.up,
            pad.dpad.down,
            pad.dpad.left,
            pad.dpad.right
        };

        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] != null && buttons[i].wasPressedThisFrame)
                return true;
        }

        return false;
    }
#endif

    private void CacheAndLockPlayer()
    {
        if (playerController == null)
            playerController = FindFirstObjectByType<ThirdPersonController>();

        if (playerController != null)
        {
            if (playerInputs == null)
                playerInputs = playerController.GetComponent<StarterAssetsInputs>();
            if (cursorAltToggle == null)
                cursorAltToggle = playerController.GetComponent<CursorAltToggle>();
        }
        else
        {
            if (playerInputs == null)
                playerInputs = FindFirstObjectByType<StarterAssetsInputs>();
            if (cursorAltToggle == null)
                cursorAltToggle = FindFirstObjectByType<CursorAltToggle>();
        }

        if (playerController != null)
        {
            playerController.StopMovementImmediately();
            playerController.LockCameraPosition = true;
            playerController.enabled = false;
        }

        if (playerInputs != null)
        {
            playerInputs.move = Vector2.zero;
            playerInputs.look = Vector2.zero;
            playerInputs.jump = false;
            playerInputs.sprint = false;
            playerInputs.cursorInputForLook = false;
        }

        if (cursorAltToggle != null && cursorAltToggle.enabled)
        {
            cursorAltToggle.enabled = false;
        }

#if ENABLE_INPUT_SYSTEM
        disabledPlayerInputs.Clear();
        foreach (PlayerInput pi in FindObjectsByType<PlayerInput>(FindObjectsSortMode.None))
        {
            if (pi != null && pi.enabled)
            {
                pi.enabled = false;
                disabledPlayerInputs.Add(pi);
            }
        }
#endif

        disabledCameraBehaviours.Clear();
        GameObject cam = GameObject.Find(followCameraName);
        if (cam != null)
        {
            foreach (Behaviour b in cam.GetComponents<Behaviour>())
            {
                if (b != null && b.enabled && b.GetType().Name == "CinemachineCamera")
                {
                    b.enabled = false;
                    disabledCameraBehaviours.Add(b);
                }
            }
        }
    }

    private void KeepPlayerAndCameraLocked()
    {
        if (playerController == null || playerInputs == null)
            CacheAndLockPlayer();

        if (playerController != null && playerController.enabled)
        {
            playerController.StopMovementImmediately();
            playerController.LockCameraPosition = true;
            playerController.enabled = false;
        }

        if (playerInputs != null)
        {
            playerInputs.move = Vector2.zero;
            playerInputs.look = Vector2.zero;
            playerInputs.jump = false;
            playerInputs.sprint = false;
            playerInputs.cursorInputForLook = false;
        }

        if (cursorAltToggle != null && cursorAltToggle.enabled)
            cursorAltToggle.enabled = false;
    }

    private void UnlockPlayerAndRestoreCursor()
    {
#if ENABLE_INPUT_SYSTEM
        for (int i = 0; i < disabledPlayerInputs.Count; i++)
        {
            if (disabledPlayerInputs[i] != null)
                disabledPlayerInputs[i].enabled = true;
        }
        disabledPlayerInputs.Clear();
#endif

        if (playerInputs != null)
        {
            playerInputs.move = Vector2.zero;
            playerInputs.look = Vector2.zero;
            playerInputs.jump = false;
            playerInputs.sprint = false;
            playerInputs.cursorInputForLook = true;
            playerInputs.cursorLocked = true;
        }

        if (playerController != null)
        {
            playerController.LockCameraPosition = false;
            playerController.enabled = true;
        }

        for (int i = 0; i < disabledCameraBehaviours.Count; i++)
        {
            if (disabledCameraBehaviours[i] != null)
                disabledCameraBehaviours[i].enabled = true;
        }
        disabledCameraBehaviours.Clear();

        if (cursorAltToggle != null)
        {
            cursorAltToggle.enabled = true;
        }

        ApplyGameplayCursorState();
        restoreCursorNextLateUpdate = true;
    }

    private static void ApplyGameplayCursorState()
    {
        Cursor.lockState = CursorLockMode.Confined;
        Cursor.visible = false;
    }
}

