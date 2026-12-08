using System;
using System.Collections.Generic;
using StarterAssets;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Manages the Echolocation player ability:
/// - Unlocks permanently once "joselina_bell_quest" (Joselina_Bell_Quest) is completed in M4.
/// - Works in both M4 (once unlocked) and M5 when pressing key [B] for 5 seconds.
/// - Cannot activate while Scavenge is currently active (and blocks Scavenge while Echolocation is active).
/// - Plays "Assets/Prefabs/BgMusic/EcholocationSound" on activation.
/// - Darkens and desaturates the whole environment (colors muted, not removed) via a global volume
///   owned by <see cref="ScavengeAbilityController"/>'s shared vision rig.
/// - Soldiers that the camera can see directly get a bright red outline (depth tested, base camera).
///   Soldiers hidden behind obstacles automatically switch to a solid/glowing red silhouette that is
///   drawn through walls (depth-cleared overlay camera). Switches back as soon as they are visible again.
/// - Temporarily scales every soldier's (GuardPatrol) NavMeshAgent speed to 0.75x (non-stacking,
///   exact original speeds restored on expiry). Player speed, AI, detection, attacks and animations are untouched.
/// </summary>
public class EcholocationAbilityController : MonoBehaviour
{
    public const string UnlockQuestID = "joselina_bell_quest";
    public const string UnlockedPrefKey = "Echolocation_AbilityUnlocked";
    public const KeyCode EcholocationKey = KeyCode.B;
    public const float DefaultDurationSeconds = 5.0f;
    public const float SoldierSpeedMultiplier = 0.75f;

    private const float OcclusionCheckInterval = 0.06f;

    private sealed class SoldierHighlightEntry
    {
        public GameObject soldierRoot;
        public readonly List<Renderer> sourceRenderers = new List<Renderer>();

        // Directly-visible mode: red outline hull on the soldier's own layer (rendered by the base camera, depth tested).
        public readonly List<GameObject> outlineObjects = new List<GameObject>();
        public readonly List<Renderer> outlineRenderers = new List<Renderer>();

        // Hidden mode: solid red silhouette on the overlay layer (drawn through obstacles).
        public readonly List<GameObject> silhouetteObjects = new List<GameObject>();
        public readonly List<Renderer> silhouetteRenderers = new List<Renderer>();

        public bool occluded;
        public Animator animator;
        public AnimatorCullingMode savedAnimatorCullingMode;
        public bool animatorCullingOverridden;
    }

    private static EcholocationAbilityController instance;
    private static bool sceneHookRegistered;
    private static bool unlockedInSessionOrSave;

    private static readonly Dictionary<Mesh, Mesh> SkinnedSmoothMeshCache = new Dictionary<Mesh, Mesh>();
    private static readonly Dictionary<Mesh, Mesh> StaticSmoothMeshCache = new Dictionary<Mesh, Mesh>();
    private static readonly RaycastHit[] RayBuffer = new RaycastHit[24];

    public static EcholocationAbilityController Instance => instance;
    public static bool IsEcholocationActive => instance != null && instance.isActive;

    private bool isActive;
    private float remainingDuration;
    private float occlusionTimer;
    private QuestManager subscribedQuestManager;
    private Transform playerRoot;

    private readonly Dictionary<GameObject, SoldierHighlightEntry> soldierEntries =
        new Dictionary<GameObject, SoldierHighlightEntry>();

    private readonly List<GuardPatrol> slowedGuards = new List<GuardPatrol>();

    private Material sharedSilhouetteMaterial;
    private Material sharedOutlineMaterial;
    private Material runtimeSilhouetteMaterial;
    private Material runtimeOutlineMaterial;

    // Ability activation audio (Assets/Prefabs/BgMusic/EcholocationSound.mp3)
    private AudioClip echolocationSoundClip;
    private AudioSource activationAudioSource;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        sceneHookRegistered = false;
        unlockedInSessionOrSave = false;
        SkinnedSmoothMeshCache.Clear();
        StaticSmoothMeshCache.Clear();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void InitializeOnSceneLoad()
    {
        unlockedInSessionOrSave = PlayerPrefs.GetInt(UnlockedPrefKey, 0) == 1;

        if (!sceneHookRegistered)
        {
            sceneHookRegistered = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        HandleSceneEntry(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive)
            return;

        HandleSceneEntry(scene);
    }

    private static void HandleSceneEntry(Scene scene)
    {
        if (!scene.IsValid())
            return;

        // Starting a brand-new story playthrough from M1 resets persistent ability progression.
        if (scene.name == "M1" && !SaveSystem.IsChapterReplayMode && !SaveSystem.HasSave())
        {
            ResetUnlockState();
            return;
        }

        // Run in M4 (to listen for Joselina_Bell_Quest completion) and M5 (to activate Echolocation with B).
        if (scene.name == "M4" || scene.name == "M5")
        {
            EnsureInstance();
        }
    }

    public static void UnlockEcholocation()
    {
        unlockedInSessionOrSave = true;
        if (PlayerPrefs.GetInt(UnlockedPrefKey, 0) != 1)
        {
            PlayerPrefs.SetInt(UnlockedPrefKey, 1);
            PlayerPrefs.Save();
            Debug.Log("[Echolocation] Ability unlocked after completing Joselina_Bell_Quest.");
        }
    }

    public static void ResetUnlockState()
    {
        unlockedInSessionOrSave = false;
        if (PlayerPrefs.HasKey(UnlockedPrefKey))
        {
            PlayerPrefs.DeleteKey(UnlockedPrefKey);
            PlayerPrefs.Save();
        }

        AbilityHUD.ResetProgress();

        if (instance != null && instance.isActive)
        {
            instance.DeactivateEcholocation();
        }
    }

    public static EcholocationAbilityController EnsureInstance()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid() || (active.name != "M4" && active.name != "M5"))
            return null;

        if (instance != null)
            return instance;

        instance = FindFirstObjectByType<EcholocationAbilityController>();
        if (instance != null)
            return instance;

        GameObject host = new GameObject("EcholocationAbilitySystem");
        instance = host.AddComponent<EcholocationAbilityController>();
        return instance;
    }

    private void Awake()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid() || (active.name != "M4" && active.name != "M5"))
        {
            enabled = false;
            return;
        }

        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        unlockedInSessionOrSave = unlockedInSessionOrSave || PlayerPrefs.GetInt(UnlockedPrefKey, 0) == 1;
        EnsureHighlightMaterials();
        EnsureActivationAudio();
    }

    private void OnEnable()
    {
        SyncQuestManagerSubscription();
    }

    private void Start()
    {
        SyncQuestManagerSubscription();
    }

    private void OnDisable()
    {
        UnsubscribeQuestManager();
        if (activationAudioSource != null && activationAudioSource.isPlaying)
            activationAudioSource.Stop();
        DeactivateEcholocation();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;

        if (runtimeSilhouetteMaterial != null)
            Destroy(runtimeSilhouetteMaterial);

        if (runtimeOutlineMaterial != null)
            Destroy(runtimeOutlineMaterial);
    }

    private void SyncQuestManagerSubscription()
    {
        QuestManager qm = QuestManager.Instance;
        if (qm == subscribedQuestManager)
        {
            if (qm != null && qm.IsQuestCompleted(UnlockQuestID))
                UnlockEcholocation();
            return;
        }

        UnsubscribeQuestManager();

        if (qm != null)
        {
            subscribedQuestManager = qm;
            subscribedQuestManager.OnQuestCompleted += HandleQuestCompleted;

            if (qm.IsQuestCompleted(UnlockQuestID))
                UnlockEcholocation();
        }
    }

    private void UnsubscribeQuestManager()
    {
        if (subscribedQuestManager != null)
        {
            subscribedQuestManager.OnQuestCompleted -= HandleQuestCompleted;
            subscribedQuestManager = null;
        }
    }

    private void HandleQuestCompleted(QuestData completedQuest)
    {
        if (completedQuest == null)
            return;

        if (string.Equals(completedQuest.questID, UnlockQuestID, StringComparison.OrdinalIgnoreCase))
        {
            UnlockEcholocation();
        }
    }

    public bool IsAvailableInCurrentScene()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid())
            return false;

        QuestManager qm = QuestManager.Instance;
        bool completedInCurrentManager = qm != null && qm.IsQuestCompleted(UnlockQuestID);
        if (completedInCurrentManager)
        {
            UnlockEcholocation();
            return true;
        }

        // In M4, Echolocation unlocks upon completing Joselina_Bell_Quest in M4.
        if (active.name == "M4")
            return false;

        // In M5, Echolocation remains unlocked once earned in M4.
        if (active.name == "M5")
        {
            return unlockedInSessionOrSave ||
                   PlayerPrefs.GetInt(UnlockedPrefKey, 0) == 1 ||
                   (SaveSystem.IsChapterReplayMode && SaveSystem.IsGameCompleted());
        }

        return false;
    }

    private void Update()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid() || (active.name != "M4" && active.name != "M5"))
        {
            if (isActive)
                DeactivateEcholocation();
            return;
        }

        SyncQuestManagerSubscription();

        // Immediately end Echolocation if a cutscene video, scene transition, or game over screen begins.
        if (MapVideoController.IsVideoPlaying ||
            (GameOverScreen.Instance != null && GameOverScreen.Instance.IsGameOver) ||
            (QuestSceneTransition.Instance != null && QuestSceneTransition.Instance.IsTransitioning))
        {
            if (isActive)
                DeactivateEcholocation();
            return;
        }

        if (isActive)
        {
            remainingDuration -= Time.deltaTime;
            if (remainingDuration <= 0f)
            {
                // The 10-second cooldown only starts once the active duration has fully ended.
                DeactivateEcholocation();
                AbilityCooldowns.Begin(AbilityKind.Echolocation);
                return;
            }

            occlusionTimer -= Time.deltaTime;
            if (occlusionTimer <= 0f)
            {
                occlusionTimer = OcclusionCheckInterval;
                UpdateOcclusionStates();
            }
        }

        // Do not trigger new activations while paused, in dialogue, or viewing tooltips/disclaimers.
        if (Time.timeScale <= 0.0001f ||
            QuestNPCInteraction.IsInDialogue ||
            M1DisclaimerUI.IsDisclaimerOpen ||
            PlayerStatsHUD.IsTooltipOpen)
        {
            return;
        }

        if (Input.GetKeyDown(EcholocationKey) && IsAvailableInCurrentScene())
        {
            // Cannot activate Echolocation while already active, on cooldown, or while Scavenge is active.
            if (!isActive &&
                !ScavengeAbilityController.IsScavengeActive &&
                !AbilityCooldowns.IsOnCooldown(AbilityKind.Echolocation))
            {
                ActivateEcholocation();
            }
        }
    }

    public void ActivateEcholocation()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid() || (active.name != "M4" && active.name != "M5"))
            return;

        if (isActive ||
            ScavengeAbilityController.IsScavengeActive ||
            AbilityCooldowns.IsOnCooldown(AbilityKind.Echolocation))
            return;

        EnsureHighlightMaterials();
        EnsureActivationAudio();

        isActive = true;
        remainingDuration = DefaultDurationSeconds;
        occlusionTimer = 0f;

        ScavengeAbilityController visionRig = ScavengeAbilityController.EnsureInstance();
        if (visionRig != null)
        {
            visionRig.RefreshSharedVisionState();
        }

        BuildAndShowSoldierHighlights();
        UpdateOcclusionStates();
        ApplySoldierSlowdown();
        PlayEcholocationActivationSound();
    }

    private void EnsureActivationAudio()
    {
        if (echolocationSoundClip == null && ScavengeAbilityController.Instance != null)
        {
            echolocationSoundClip = ScavengeAbilityController.Instance.EcholocationSoundClip;
        }

        if (echolocationSoundClip == null)
        {
            AcquireableItems anyItem = FindFirstObjectByType<AcquireableItems>(FindObjectsInactive.Include);
            if (anyItem != null && anyItem.EcholocationActivationSound != null)
                echolocationSoundClip = anyItem.EcholocationActivationSound;
        }

#if UNITY_EDITOR
        if (echolocationSoundClip == null)
        {
            echolocationSoundClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Prefabs/BgMusic/EcholocationSound.mp3");
        }
#endif

        if (activationAudioSource == null)
        {
            activationAudioSource = gameObject.GetComponent<AudioSource>();
            if (activationAudioSource == null)
                activationAudioSource = gameObject.AddComponent<AudioSource>();

            activationAudioSource.playOnAwake = false;
            activationAudioSource.loop = false;
            activationAudioSource.spatialBlend = 0f;
        }
    }

    private void PlayEcholocationActivationSound()
    {
        EnsureActivationAudio();
        if (echolocationSoundClip == null || activationAudioSource == null)
            return;

        activationAudioSource.Stop();
        activationAudioSource.volume = MenuSettings.ComputeSfxVolume(1f);
        activationAudioSource.clip = echolocationSoundClip;
        activationAudioSource.Play();
    }

    public void DeactivateEcholocation()
    {
        bool wasActive = isActive;
        isActive = false;
        remainingDuration = 0f;

        RestoreSoldierSpeeds();
        HideAllSoldierHighlights();

        if (wasActive && ScavengeAbilityController.Instance != null)
        {
            ScavengeAbilityController.Instance.RefreshSharedVisionState();
        }
    }

    // ------------------------------------------------------------------
    // Soldier slowdown (0.75x, non-stacking, exact restore)
    // ------------------------------------------------------------------

    private void ApplySoldierSlowdown()
    {
        slowedGuards.Clear();

        GuardPatrol[] guards = FindObjectsByType<GuardPatrol>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < guards.Length; i++)
        {
            GuardPatrol guard = guards[i];
            if (guard == null || guard.gameObject.scene != SceneManager.GetActiveScene())
                continue;

            // SET (not multiply) so repeated activations can never stack.
            guard.SetSpeedMultiplier(SoldierSpeedMultiplier);
            slowedGuards.Add(guard);
        }
    }

    private void RestoreSoldierSpeeds()
    {
        for (int i = 0; i < slowedGuards.Count; i++)
        {
            if (slowedGuards[i] != null)
                slowedGuards[i].SetSpeedMultiplier(1f);
        }

        slowedGuards.Clear();
    }

    // ------------------------------------------------------------------
    // Highlight build / visibility
    // ------------------------------------------------------------------

    private void BuildAndShowSoldierHighlights()
    {
        Material silhouetteMat = GetActiveSilhouetteMaterial();
        Material outlineMat = GetActiveOutlineMaterial();
        if (silhouetteMat == null && outlineMat == null)
            return;

        List<GameObject> soldiers = CollectM5SoldierRoots();
        for (int i = 0; i < soldiers.Count; i++)
        {
            GameObject soldier = soldiers[i];
            if (soldier == null)
                continue;

            if (!soldierEntries.TryGetValue(soldier, out SoldierHighlightEntry entry) || entry == null)
            {
                entry = BuildSoldierHighlightEntry(soldier, silhouetteMat, outlineMat);
                if (entry != null)
                    soldierEntries[soldier] = entry;
            }

            if (entry == null)
                continue;

            if (entry.animator != null && !entry.animatorCullingOverridden)
            {
                entry.savedAnimatorCullingMode = entry.animator.cullingMode;
                entry.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                entry.animatorCullingOverridden = true;
            }

            // Start in "visible" mode; UpdateOcclusionStates() corrects it right away.
            entry.occluded = false;
            SetEntryMode(entry, true, false);
        }
    }

    private void HideAllSoldierHighlights()
    {
        foreach (KeyValuePair<GameObject, SoldierHighlightEntry> kvp in soldierEntries)
        {
            SoldierHighlightEntry entry = kvp.Value;
            if (entry == null)
                continue;

            SetEntryMode(entry, false, false);

            if (entry.animator != null && entry.animatorCullingOverridden)
            {
                entry.animator.cullingMode = entry.savedAnimatorCullingMode;
                entry.animatorCullingOverridden = false;
            }
        }
    }

    private static void SetEntryMode(SoldierHighlightEntry entry, bool outlineOn, bool silhouetteOn)
    {
        for (int i = 0; i < entry.outlineObjects.Count; i++)
        {
            GameObject obj = entry.outlineObjects[i];
            if (obj != null && obj.activeSelf != outlineOn)
                obj.SetActive(outlineOn);
        }

        for (int i = 0; i < entry.outlineRenderers.Count; i++)
        {
            if (entry.outlineRenderers[i] != null)
                entry.outlineRenderers[i].enabled = outlineOn;
        }

        for (int i = 0; i < entry.silhouetteObjects.Count; i++)
        {
            GameObject obj = entry.silhouetteObjects[i];
            if (obj != null && obj.activeSelf != silhouetteOn)
                obj.SetActive(silhouetteOn);
        }

        for (int i = 0; i < entry.silhouetteRenderers.Count; i++)
        {
            if (entry.silhouetteRenderers[i] != null)
                entry.silhouetteRenderers[i].enabled = silhouetteOn;
        }
    }

    /// <summary>
    /// Directly visible soldiers: red outline. Soldiers blocked by walls/trees/buildings: red silhouette.
    /// Uses 3 line-of-sight samples from the camera with hysteresis to avoid flicker.
    /// </summary>
    private void UpdateOcclusionStates()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return;

        ResolvePlayerRoot();
        Vector3 camPos = cam.transform.position;

        foreach (KeyValuePair<GameObject, SoldierHighlightEntry> kvp in soldierEntries)
        {
            SoldierHighlightEntry entry = kvp.Value;
            if (entry == null || entry.soldierRoot == null || !entry.soldierRoot.activeInHierarchy)
                continue;

            int clear = CountClearSamples(entry, camPos);

            bool newOccluded = entry.occluded;
            if (entry.occluded)
            {
                if (clear >= 2)
                    newOccluded = false;
            }
            else if (clear == 0)
            {
                newOccluded = true;
            }

            entry.occluded = newOccluded;
            SetEntryMode(entry, !newOccluded, newOccluded);
        }
    }

    private int CountClearSamples(SoldierHighlightEntry entry, Vector3 camPos)
    {
        bool hasBounds = false;
        Bounds b = default;
        for (int i = 0; i < entry.sourceRenderers.Count; i++)
        {
            Renderer r = entry.sourceRenderers[i];
            if (r == null)
                continue;

            if (!hasBounds)
            {
                b = r.bounds;
                hasBounds = true;
            }
            else
            {
                b.Encapsulate(r.bounds);
            }
        }

        if (!hasBounds)
            b = new Bounds(entry.soldierRoot.transform.position + Vector3.up, new Vector3(0.6f, 1.8f, 0.6f));

        Vector3 c = b.center;
        float h = Mathf.Max(0.5f, b.extents.y);
        Vector3[] samples =
        {
            c + Vector3.up * (h * 0.7f),
            c,
            c - Vector3.up * (h * 0.6f)
        };

        int clear = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            if (IsPointClear(camPos, samples[i], entry.soldierRoot.transform))
                clear++;
        }

        return clear;
    }

    private bool IsPointClear(Vector3 from, Vector3 to, Transform soldierRoot)
    {
        Vector3 dir = to - from;
        float dist = dir.magnitude;
        if (dist < 0.05f)
            return true;

        int count = Physics.RaycastNonAlloc(
            from,
            dir / dist,
            RayBuffer,
            dist - 0.1f,
            ~0,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider col = RayBuffer[i].collider;
            if (col == null)
                continue;

            Transform t = col.transform;

            // Ignore the soldier itself, the player, other soldiers, and invisible helper colliders.
            if (t.IsChildOf(soldierRoot))
                continue;
            if (playerRoot != null && t.IsChildOf(playerRoot))
                continue;
            if (col.GetComponentInParent<GuardPatrol>() != null)
                continue;

            Renderer visual = col.GetComponent<Renderer>();
            if (visual != null && !visual.enabled)
                continue;

            return false;
        }

        return true;
    }

    private void ResolvePlayerRoot()
    {
        if (playerRoot != null)
            return;

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null)
        {
            playerRoot = p.transform;
            return;
        }

        ThirdPersonController tpc = FindFirstObjectByType<ThirdPersonController>();
        if (tpc != null)
            playerRoot = tpc.transform;
    }

    private static List<GameObject> CollectM5SoldierRoots()
    {
        List<GameObject> results = new List<GameObject>();
        Scene activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid() || (activeScene.name != "M4" && activeScene.name != "M5"))
            return results;

        // 1. All GuardPatrol instances in M5
        GuardPatrol[] guards = FindObjectsByType<GuardPatrol>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < guards.Length; i++)
        {
            GuardPatrol guard = guards[i];
            if (guard == null)
                continue;

            TryAddValidSoldierRoot(guard.gameObject, activeScene, results);
        }

        // 2. Direct children under the "Soldiers" root container in M5
        GameObject[] roots = activeScene.GetRootGameObjects();
        for (int r = 0; r < roots.Length; r++)
        {
            GameObject root = roots[r];
            if (root != null && string.Equals(root.name, "Soldiers", StringComparison.OrdinalIgnoreCase))
            {
                for (int c = 0; c < root.transform.childCount; c++)
                {
                    Transform child = root.transform.GetChild(c);
                    if (child != null)
                        TryAddValidSoldierRoot(child.gameObject, activeScene, results);
                }
            }
        }

        return results;
    }

    private static void TryAddValidSoldierRoot(GameObject candidate, Scene expectedScene, List<GameObject> results)
    {
        if (candidate == null || !candidate.activeInHierarchy || candidate.scene != expectedScene)
            return;

        if (results.Contains(candidate))
            return;

        // Explicitly exclude the player, friendly quest NPCs, and items.
        if (candidate.CompareTag("Player") ||
            candidate.GetComponentInParent<ThirdPersonController>() != null ||
            candidate.GetComponentInChildren<QuestNPCInteraction>(true) != null ||
            candidate.GetComponentInChildren<AcquireableItems>(true) != null)
        {
            return;
        }

        if (candidate.GetComponentInChildren<Renderer>(true) == null)
            return;

        results.Add(candidate);
    }

    private SoldierHighlightEntry BuildSoldierHighlightEntry(
        GameObject soldierRoot,
        Material silhouetteMat,
        Material outlineMat)
    {
        if (soldierRoot == null)
            return null;

        Renderer[] allRenderers = soldierRoot.GetComponentsInChildren<Renderer>(true);
        if (allRenderers == null || allRenderers.Length == 0)
            return null;

        SoldierHighlightEntry entry = new SoldierHighlightEntry
        {
            soldierRoot = soldierRoot,
            animator = soldierRoot.GetComponentInChildren<Animator>()
        };

        for (int i = 0; i < allRenderers.Length; i++)
        {
            Renderer r = allRenderers[i];
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                continue;

            if (r.gameObject.layer == ScavengeAbilityController.HighlightLayer ||
                r.gameObject.name.StartsWith("EcholocationHighlight_", StringComparison.Ordinal) ||
                r.gameObject.name.StartsWith("ScavengeHighlight_", StringComparison.Ordinal))
            {
                continue;
            }

            if (r is SkinnedMeshRenderer srcSmr)
            {
                if (srcSmr.sharedMesh == null)
                    continue;

                entry.sourceRenderers.Add(srcSmr);

                Mesh smoothSkinnedMesh = GetOrBuildSkinnedSmoothMesh(srcSmr.sharedMesh);
                int subMeshCount = Mathf.Max(1, smoothSkinnedMesh.subMeshCount);

                if (outlineMat != null)
                {
                    SkinnedMeshRenderer outlineClone = CreateSkinnedHighlightChild(
                        "EcholocationHighlight_Outline",
                        srcSmr,
                        smoothSkinnedMesh,
                        outlineMat,
                        subMeshCount,
                        srcSmr.gameObject.layer);
                    entry.outlineObjects.Add(outlineClone.gameObject);
                    entry.outlineRenderers.Add(outlineClone);
                }

                if (silhouetteMat != null)
                {
                    SkinnedMeshRenderer silhouetteClone = CreateSkinnedHighlightChild(
                        "EcholocationHighlight_Silhouette",
                        srcSmr,
                        smoothSkinnedMesh,
                        silhouetteMat,
                        subMeshCount,
                        ScavengeAbilityController.HighlightLayer);
                    entry.silhouetteObjects.Add(silhouetteClone.gameObject);
                    entry.silhouetteRenderers.Add(silhouetteClone);
                }
            }
            else if (r is MeshRenderer srcMr)
            {
                MeshFilter srcMf = srcMr.GetComponent<MeshFilter>();
                if (srcMf == null || srcMf.sharedMesh == null)
                    continue;

                entry.sourceRenderers.Add(srcMr);

                Mesh smoothStaticMesh = GetOrBuildStaticSmoothMesh(srcMf.sharedMesh);
                int subMeshCount = Mathf.Max(1, smoothStaticMesh.subMeshCount);

                if (outlineMat != null)
                {
                    MeshRenderer outlineClone = CreateStaticHighlightChild(
                        "EcholocationHighlight_Outline",
                        srcMr.transform,
                        smoothStaticMesh,
                        outlineMat,
                        subMeshCount,
                        srcMr.gameObject.layer);
                    entry.outlineObjects.Add(outlineClone.gameObject);
                    entry.outlineRenderers.Add(outlineClone);
                }

                if (silhouetteMat != null)
                {
                    MeshRenderer silhouetteClone = CreateStaticHighlightChild(
                        "EcholocationHighlight_Silhouette",
                        srcMr.transform,
                        smoothStaticMesh,
                        silhouetteMat,
                        subMeshCount,
                        ScavengeAbilityController.HighlightLayer);
                    entry.silhouetteObjects.Add(silhouetteClone.gameObject);
                    entry.silhouetteRenderers.Add(silhouetteClone);
                }
            }
        }

        if (entry.sourceRenderers.Count == 0)
            return null;

        SetEntryMode(entry, false, false);
        return entry;
    }

    private static SkinnedMeshRenderer CreateSkinnedHighlightChild(
        string childName,
        SkinnedMeshRenderer srcSmr,
        Mesh mesh,
        Material mat,
        int subMeshCount,
        int layer)
    {
        GameObject obj = new GameObject(childName);
        obj.layer = layer;
        obj.transform.SetParent(srcSmr.transform, false);
        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.identity;
        obj.transform.localScale = Vector3.one;

        SkinnedMeshRenderer clone = obj.AddComponent<SkinnedMeshRenderer>();
        clone.sharedMesh = mesh;
        clone.bones = srcSmr.bones;
        clone.rootBone = srcSmr.rootBone;
        clone.localBounds = srcSmr.localBounds;
        clone.quality = srcSmr.quality;
        clone.updateWhenOffscreen = true;

        Material[] mats = new Material[subMeshCount];
        for (int m = 0; m < subMeshCount; m++)
            mats[m] = mat;

        clone.sharedMaterials = mats;
        clone.shadowCastingMode = ShadowCastingMode.Off;
        clone.receiveShadows = false;
        clone.lightProbeUsage = LightProbeUsage.Off;
        clone.reflectionProbeUsage = ReflectionProbeUsage.Off;
        clone.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

        return clone;
    }

    private static MeshRenderer CreateStaticHighlightChild(
        string childName,
        Transform parentTransform,
        Mesh mesh,
        Material mat,
        int subMeshCount,
        int layer)
    {
        GameObject obj = new GameObject(childName);
        obj.layer = layer;
        obj.transform.SetParent(parentTransform, false);
        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.identity;
        obj.transform.localScale = Vector3.one;

        MeshFilter mf = obj.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        MeshRenderer mr = obj.AddComponent<MeshRenderer>();
        Material[] mats = new Material[subMeshCount];
        for (int m = 0; m < subMeshCount; m++)
            mats[m] = mat;

        mr.sharedMaterials = mats;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

        return mr;
    }

    /// <summary>
    /// For SkinnedMeshRenderer meshes, assigns welded smooth normals directly to clone.normals
    /// so Unity's bone skinning deforms the smooth normals every frame (the outline shader falls back to normalOS).
    /// </summary>
    private static Mesh GetOrBuildSkinnedSmoothMesh(Mesh source)
    {
        if (source == null)
            return null;

        if (SkinnedSmoothMeshCache.TryGetValue(source, out Mesh cached) && cached != null)
            return cached;

        if (!source.isReadable)
        {
            SkinnedSmoothMeshCache[source] = source;
            return source;
        }

        Vector3[] smoothNormals = ComputeWeldedSmoothNormals(source);
        if (smoothNormals == null)
        {
            SkinnedSmoothMeshCache[source] = source;
            return source;
        }

        Mesh clone = Instantiate(source);
        clone.name = source.name + "_EcholocationSkinnedOutline";
        clone.normals = smoothNormals;

        SkinnedSmoothMeshCache[source] = clone;
        return clone;
    }

    private static Mesh GetOrBuildStaticSmoothMesh(Mesh source)
    {
        if (source == null)
            return null;

        if (StaticSmoothMeshCache.TryGetValue(source, out Mesh cached) && cached != null)
            return cached;

        if (!source.isReadable)
        {
            StaticSmoothMeshCache[source] = source;
            return source;
        }

        Vector3[] smoothNormals = ComputeWeldedSmoothNormals(source);
        if (smoothNormals == null)
        {
            StaticSmoothMeshCache[source] = source;
            return source;
        }

        Mesh clone = Instantiate(source);
        clone.name = source.name + "_EcholocationStaticOutline";
        clone.SetUVs(3, smoothNormals);

        StaticSmoothMeshCache[source] = clone;
        return clone;
    }

    private static Vector3[] ComputeWeldedSmoothNormals(Mesh source)
    {
        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;
        if (vertices == null || normals == null || normals.Length != vertices.Length)
            return null;

        const float quantize = 10000f;
        Dictionary<Vector3Int, Vector3> normalSums = new Dictionary<Vector3Int, Vector3>(vertices.Length);
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3Int key = Vector3Int.RoundToInt(vertices[i] * quantize);
            normalSums.TryGetValue(key, out Vector3 sum);
            normalSums[key] = sum + normals[i];
        }

        Vector3[] smoothNormals = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 s = normalSums[Vector3Int.RoundToInt(vertices[i] * quantize)];
            smoothNormals[i] = s.sqrMagnitude > 1e-8f ? s.normalized : normals[i];
        }

        return smoothNormals;
    }

    private void EnsureHighlightMaterials()
    {
#if UNITY_EDITOR
        // "EcholocationSoldierBody.mat" is the solid red silhouette material (Ligaya/ScavengeStoneBody shader).
        if (sharedSilhouetteMaterial == null)
            sharedSilhouetteMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/EcholocationSoldierBody.mat");
        if (sharedOutlineMaterial == null)
            sharedOutlineMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/EcholocationSoldierOutline.mat");
#endif

        if (sharedSilhouetteMaterial == null && runtimeSilhouetteMaterial == null)
        {
            Shader bodyShader = Shader.Find("Ligaya/ScavengeStoneBody");
            if (bodyShader != null)
            {
                runtimeSilhouetteMaterial = new Material(bodyShader)
                {
                    name = "EcholocationSoldierSilhouette (Runtime)"
                };
                runtimeSilhouetteMaterial.SetColor("_CoreColor", new Color(1.0f, 0.08f, 0.06f, 0.78f));
                runtimeSilhouetteMaterial.SetColor("_RimColor", new Color(1.0f, 0.35f, 0.28f, 1.0f));
                runtimeSilhouetteMaterial.SetFloat("_RimPower", 2.0f);
                runtimeSilhouetteMaterial.SetFloat("_PulseSpeed", 5.0f);
                runtimeSilhouetteMaterial.SetFloat("_PulseAmount", 0.10f);
            }
        }

        if (sharedOutlineMaterial == null && runtimeOutlineMaterial == null)
        {
            Shader outlineShader = Shader.Find("Ligaya/ScavengeStoneOutline");
            if (outlineShader != null)
            {
                runtimeOutlineMaterial = new Material(outlineShader)
                {
                    name = "EcholocationSoldierOutline (Runtime)"
                };
                runtimeOutlineMaterial.SetColor("_OutlineColor", new Color(4.0f, 0.22f, 0.16f, 1.0f));
                runtimeOutlineMaterial.SetFloat("_OutlineWidth", 3.6f);
            }
        }
    }

    private Material GetActiveSilhouetteMaterial()
    {
        return sharedSilhouetteMaterial != null ? sharedSilhouetteMaterial : runtimeSilhouetteMaterial;
    }

    private Material GetActiveOutlineMaterial()
    {
        return sharedOutlineMaterial != null ? sharedOutlineMaterial : runtimeOutlineMaterial;
    }
}
