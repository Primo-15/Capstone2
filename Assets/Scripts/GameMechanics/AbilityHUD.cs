using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

public enum AbilityKind
{
    Scavenge = 0,
    Echolocation = 1
}

/// <summary>
/// Independent cooldown timers for Scavenge (V) and Echolocation (B).
/// A cooldown only begins after the ability's active duration has ended, lasts 10 seconds, and is
/// tracked per ability so the two never affect each other. Uses scaled time so it pauses with the game.
/// </summary>
public static class AbilityCooldowns
{
    public const float CooldownSeconds = 10f;

    private static readonly float[] cooldownEndTime = new float[2];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ClearAll();
    }

    public static void Begin(AbilityKind kind)
    {
        cooldownEndTime[(int)kind] = Time.time + CooldownSeconds;
    }

    public static float Remaining(AbilityKind kind)
    {
        return Mathf.Clamp(cooldownEndTime[(int)kind] - Time.time, 0f, CooldownSeconds);
    }

    public static bool IsOnCooldown(AbilityKind kind)
    {
        return Remaining(kind) > 0f;
    }

    public static void Clear(AbilityKind kind)
    {
        cooldownEndTime[(int)kind] = 0f;
    }

    public static void ClearAll()
    {
        cooldownEndTime[0] = 0f;
        cooldownEndTime[1] = 0f;
    }
}

/// <summary>
/// Bottom-right ability bar for Scene M4 and Scene M5:
/// - Shows ScavengeIcon and EcholocationIcon once the player has closed the AbilitiesTip tooltip.
/// - The icon becomes slightly darker while its ability is active.
/// - After the active duration ends, a 10-second cooldown runs: a radial wipe over the icon, a shrinking
///   ring around it, and a countdown below it.
/// Built entirely at runtime (no scene edits required), like the M5 hotbar.
/// </summary>
public class AbilityHUD : MonoBehaviour
{
    public const string TooltipDismissedPrefKey = "AbilitiesTip_Dismissed";

    private const float IconDiameter = 96f;
    private const float RingDiameter = 120f;
    private const float DiscDiameter = 110f;
    private const float SlotWidth = 124f;
    private const float SlotHeight = 158f;
    private const float RightMargin = 36f;
    private const float BottomMargin = 26f;
    private const float SlotSpacing = 14f;

    private static AbilityHUD instance;
    private static bool sceneHookRegistered;
    private static bool tooltipDismissed;

    public static AbilityHUD Instance => instance;

    private sealed class Slot
    {
        public AbilityKind kind;
        public string keyLabel;
        public Color accent;
        public RectTransform root;
        public RawImage icon;
        public Image ringFill;
        public Image cooldownPie;
        public Text label;
    }

    private readonly Slot[] slots = new Slot[2];

    private Canvas canvas;
    private Font defaultFont;
    private Sprite circleSprite;
    private Sprite ringSprite;
    private Texture2D circleTexture;
    private Texture2D ringTexture;

    // ------------------------------------------------------------------
    // Static lifecycle / progression
    // ------------------------------------------------------------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        sceneHookRegistered = false;
        tooltipDismissed = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void InitializeOnSceneLoad()
    {
        tooltipDismissed = PlayerPrefs.GetInt(TooltipDismissedPrefKey, 0) == 1;

        if (!sceneHookRegistered)
        {
            sceneHookRegistered = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        EnsureInScene(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // M5 is loaded additively under M4 for Joselina's cinematic: ignore it.
        if (mode == LoadSceneMode.Additive)
            return;

        // A fresh scene load (including Try Again / Continue) always starts with ready abilities.
        AbilityCooldowns.ClearAll();
        EnsureInScene(scene);
    }

    private static bool IsAbilityScene(Scene scene)
    {
        return scene.IsValid() && (scene.name == "M4" || scene.name == "M5");
    }

    private static void EnsureInScene(Scene scene)
    {
        if (!IsAbilityScene(scene))
            return;

        if (instance != null)
            return;

        instance = FindFirstObjectByType<AbilityHUD>(FindObjectsInactive.Include);
        if (instance != null)
            return;

        GameObject host = new GameObject("AbilityHUD");
        SceneManager.MoveGameObjectToScene(host, scene);
        instance = host.AddComponent<AbilityHUD>();
    }

    /// <summary>Called by AbilitiesTipUI the moment the player closes the ability tutorial tooltip.</summary>
    public static void NotifyTooltipDismissed()
    {
        tooltipDismissed = true;
        PlayerPrefs.SetInt(TooltipDismissedPrefKey, 1);
        PlayerPrefs.Save();

        EnsureInScene(SceneManager.GetActiveScene());
    }

    /// <summary>Called when a brand-new playthrough resets ability progression.</summary>
    public static void ResetProgress()
    {
        tooltipDismissed = false;
        if (PlayerPrefs.HasKey(TooltipDismissedPrefKey))
        {
            PlayerPrefs.DeleteKey(TooltipDismissedPrefKey);
            PlayerPrefs.Save();
        }

        AbilityCooldowns.ClearAll();
    }

    // ------------------------------------------------------------------
    // Build UI
    // ------------------------------------------------------------------

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        BuildUI();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;

        if (circleSprite != null) Destroy(circleSprite);
        if (ringSprite != null) Destroy(ringSprite);
        if (circleTexture != null) Destroy(circleTexture);
        if (ringTexture != null) Destroy(ringTexture);
    }

    private void BuildUI()
    {
        defaultFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (defaultFont == null)
            defaultFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

        circleTexture = CreateDiscTexture(256, 0f);
        ringTexture = CreateDiscTexture(256, 0.9f);
        circleSprite = Sprite.Create(circleTexture, new Rect(0f, 0f, 256f, 256f), new Vector2(0.5f, 0.5f), 100f);
        ringSprite = Sprite.Create(ringTexture, new Rect(0f, 0f, 256f, 256f), new Vector2(0.5f, 0.5f), 100f);
        circleSprite.name = "AbilityHUD_Circle";
        ringSprite.name = "AbilityHUD_Ring";

        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 110; // below the hotbar (120) and far below the AbilitiesTip tooltip (950)

        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // Echolocation sits in the far bottom-right corner, Scavenge directly to its left.
        slots[(int)AbilityKind.Echolocation] = BuildSlot(
            AbilityKind.Echolocation, "B", new Color(0.35f, 0.78f, 1f, 1f),
            new Vector2(-RightMargin, BottomMargin),
            new Rect(0.07656f, 0.08381f, 0.84375f, 0.87876f));

        slots[(int)AbilityKind.Scavenge] = BuildSlot(
            AbilityKind.Scavenge, "V", new Color(1f, 0.68f, 0.22f, 1f),
            new Vector2(-RightMargin - SlotWidth - SlotSpacing, BottomMargin),
            new Rect(0.04226f, 0.06459f, 0.90112f, 0.90112f));

        canvas.enabled = false;
    }

    private Slot BuildSlot(AbilityKind kind, string keyLabel, Color accent, Vector2 anchoredPosition, Rect iconUv)
    {
        Slot slot = new Slot { kind = kind, keyLabel = keyLabel, accent = accent };

        GameObject rootObj = new GameObject(kind + "Slot", typeof(RectTransform));
        rootObj.transform.SetParent(transform, false);
        slot.root = rootObj.GetComponent<RectTransform>();
        slot.root.anchorMin = new Vector2(1f, 0f);
        slot.root.anchorMax = new Vector2(1f, 0f);
        slot.root.pivot = new Vector2(1f, 0f);
        slot.root.anchoredPosition = anchoredPosition;
        slot.root.sizeDelta = new Vector2(SlotWidth, SlotHeight);

        // Dark backing disc so the gap between the icon and the ring reads cleanly.
        CreateCircleImage(slot.root, "Backing", circleSprite, DiscDiameter, new Color(0.05f, 0.05f, 0.07f, 0.88f));

        // Faint full ring track.
        CreateCircleImage(slot.root, "RingTrack", ringSprite, RingDiameter, new Color(0f, 0f, 0f, 0.55f));

        // Accent ring that unwinds with the cooldown.
        slot.ringFill = CreateCircleImage(slot.root, "RingFill", ringSprite, RingDiameter, accent);
        slot.ringFill.type = Image.Type.Filled;
        slot.ringFill.fillMethod = Image.FillMethod.Radial360;
        slot.ringFill.fillOrigin = (int)Image.Origin360.Top;
        slot.ringFill.fillClockwise = true;
        slot.ringFill.fillAmount = 1f;

        // Circular mask so the square icon art is cropped to a clean circle.
        Image mask = CreateCircleImage(slot.root, "IconMask", circleSprite, IconDiameter, Color.white);
        Mask maskComponent = mask.gameObject.AddComponent<Mask>();
        maskComponent.showMaskGraphic = false;

        GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(RawImage));
        iconObj.transform.SetParent(mask.transform, false);
        RectTransform iconRect = iconObj.GetComponent<RectTransform>();
        iconRect.anchorMin = Vector2.zero;
        iconRect.anchorMax = Vector2.one;
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;

        slot.icon = iconObj.GetComponent<RawImage>();
        slot.icon.uvRect = iconUv;
        slot.icon.color = Color.white;
        slot.icon.raycastTarget = false;
        slot.icon.enabled = false;

        // Radial cooldown wipe over the icon.
        slot.cooldownPie = CreateCircleImage(slot.root, "CooldownWipe", circleSprite, IconDiameter, new Color(0f, 0f, 0f, 0.62f));
        slot.cooldownPie.type = Image.Type.Filled;
        slot.cooldownPie.fillMethod = Image.FillMethod.Radial360;
        slot.cooldownPie.fillOrigin = (int)Image.Origin360.Top;
        slot.cooldownPie.fillClockwise = true;
        slot.cooldownPie.fillAmount = 0f;
        slot.cooldownPie.enabled = false;

        // Countdown / key label below the icon.
        GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(Text));
        labelObj.transform.SetParent(slot.root, false);
        RectTransform labelRect = labelObj.GetComponent<RectTransform>();
        labelRect.anchorMin = new Vector2(0.5f, 0f);
        labelRect.anchorMax = new Vector2(0.5f, 0f);
        labelRect.pivot = new Vector2(0.5f, 0f);
        labelRect.anchoredPosition = Vector2.zero;
        labelRect.sizeDelta = new Vector2(SlotWidth, 32f);

        slot.label = labelObj.GetComponent<Text>();
        slot.label.font = defaultFont;
        slot.label.fontSize = 26;
        slot.label.fontStyle = FontStyle.Bold;
        slot.label.alignment = TextAnchor.MiddleCenter;
        slot.label.horizontalOverflow = HorizontalWrapMode.Overflow;
        slot.label.verticalOverflow = VerticalWrapMode.Overflow;
        slot.label.raycastTarget = false;
        slot.label.text = keyLabel;
        slot.label.color = Color.white;

        Shadow shadow = labelObj.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
        shadow.effectDistance = new Vector2(1.5f, -1.5f);

        rootObj.SetActive(false);
        return slot;
    }

    private static Image CreateCircleImage(Transform parent, string name, Sprite sprite, float diameter, Color color)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image));
        obj.transform.SetParent(parent, false);

        RectTransform rect = obj.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -(RingDiameter - diameter) * 0.5f);
        rect.sizeDelta = new Vector2(diameter, diameter);

        Image image = obj.GetComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>Anti-aliased white disc (innerFraction = 0) or ring (innerFraction > 0) texture.</summary>
    private static Texture2D CreateDiscTexture(int size, float innerFraction)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        float center = (size - 1) * 0.5f;
        float outer = size * 0.5f - 1f;
        float inner = outer * innerFraction;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float d = Mathf.Sqrt(dx * dx + dy * dy);

                float a = Mathf.Clamp01(outer - d + 0.5f);
                if (innerFraction > 0f)
                    a *= Mathf.Clamp01(d - inner + 0.5f);

                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }

    // ------------------------------------------------------------------
    // Per-frame refresh
    // ------------------------------------------------------------------

    private void Update()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!IsAbilityScene(active))
        {
            SetCanvasVisible(false);
            return;
        }

        bool allowedByProgress = tooltipDismissed || active.name == "M5";

        bool suppressed =
            AbilitiesTipUI.IsOpen ||
            MapVideoController.IsVideoPlaying ||
            Time.timeScale <= 0.0001f ||
            (GameOverScreen.Instance != null && GameOverScreen.Instance.IsGameOver) ||
            (QuestSceneTransition.Instance != null && QuestSceneTransition.Instance.IsTransitioning);

        bool anyVisible = false;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            if (slot == null)
                continue;

            bool show = allowedByProgress && IsUnlocked(slot.kind);
            if (slot.root.gameObject.activeSelf != show)
                slot.root.gameObject.SetActive(show);

            if (!show)
                continue;

            anyVisible = true;
            RefreshSlot(slot);
        }

        SetCanvasVisible(anyVisible && !suppressed);
    }

    private void SetCanvasVisible(bool visible)
    {
        if (canvas != null && canvas.enabled != visible)
            canvas.enabled = visible;
    }

    private static bool IsUnlocked(AbilityKind kind)
    {
        if (kind == AbilityKind.Scavenge)
        {
            ScavengeAbilityController scavenge = ScavengeAbilityController.Instance;
            return scavenge != null && scavenge.IsUnlockedInCurrentScene();
        }

        EcholocationAbilityController echo = EcholocationAbilityController.Instance;
        return echo != null && echo.IsAvailableInCurrentScene();
    }

    private static bool IsActive(AbilityKind kind)
    {
        return kind == AbilityKind.Scavenge
            ? ScavengeAbilityController.IsScavengeActive
            : EcholocationAbilityController.IsEcholocationActive;
    }

    private void RefreshSlot(Slot slot)
    {
        if (slot.icon.texture == null)
        {
            Texture2D tex = GetIconTexture(slot.kind);
            if (tex != null)
                slot.icon.texture = tex;
        }
        slot.icon.enabled = slot.icon.texture != null;

        bool active = IsActive(slot.kind);
        float remaining = active ? 0f : AbilityCooldowns.Remaining(slot.kind);
        bool cooling = remaining > 0f;

        // Slightly darker icon while the ability is active.
        Color targetIconColor = active ? new Color(0.55f, 0.55f, 0.55f, 1f) : Color.white;
        float blend = 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime);
        slot.icon.color = Color.Lerp(slot.icon.color, targetIconColor, blend);

        if (cooling)
        {
            float fraction = Mathf.Clamp01(remaining / AbilityCooldowns.CooldownSeconds);

            slot.cooldownPie.enabled = true;
            slot.cooldownPie.fillAmount = fraction;

            slot.ringFill.fillAmount = fraction;
            slot.ringFill.color = new Color(0.78f, 0.78f, 0.82f, 0.95f);

            slot.label.text = Mathf.CeilToInt(remaining) + "s";
            slot.label.color = Color.white;
        }
        else
        {
            slot.cooldownPie.enabled = false;
            slot.ringFill.fillAmount = 1f;
            slot.ringFill.color = active ? Color.Lerp(slot.accent, Color.white, 0.25f) : slot.accent;

            slot.label.text = slot.keyLabel;
            slot.label.color = active ? slot.accent : new Color(0.92f, 0.92f, 0.92f, 0.95f);
        }
    }

    private Texture2D GetIconTexture(AbilityKind kind)
    {
        Texture2D tex = null;

        ScavengeAbilityController scavenge = ScavengeAbilityController.Instance;
        if (scavenge != null)
        {
            tex = kind == AbilityKind.Scavenge ? scavenge.ScavengeIconTexture : scavenge.EcholocationIconTexture;
        }

        if (tex == null)
        {
            AcquireableItems anyItem = FindFirstObjectByType<AcquireableItems>(FindObjectsInactive.Include);
            if (anyItem != null)
                tex = kind == AbilityKind.Scavenge ? anyItem.ScavengeIconTexture : anyItem.EcholocationIconTexture;
        }

#if UNITY_EDITOR
        if (tex == null)
        {
            string path = kind == AbilityKind.Scavenge
                ? "Assets/Prefabs/ScavengeIcon.png"
                : "Assets/Prefabs/EcholocationIcon.png";
            tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
#endif

        return tex;
    }
}

