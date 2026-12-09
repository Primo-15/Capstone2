using System;
using System.Collections;
using System.Collections.Generic;
using StarterAssets;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

[Serializable]
public class LampBellStation
{
    public string label;
    public Transform lamp;
    public Transform bell;
    public Collider activationZone;

    [NonSerialized] public readonly List<Renderer> lampOutlineRenderers = new List<Renderer>();
    [NonSerialized] public AudioSource bellAudioSource;
}

/// <summary>
/// Controls Joselina's second side quest in M4 ("joselina_bell_quest"):
/// 1. Smoothly transitions the camera to CameraLamp at dialogue Element 3 and back at Element 8.
/// 2. Highlights lamps with a white glowing outline during CameraLamp preview and each round's sequence.
/// 3. Plays LowPitch directly to the player (2D) at dialogue Element 5 and HighPitch (2D) at dialogue Element 7.
/// 4. Runs the 3-consecutive-round randomized Lamp & Bell memory challenge (0/3 -> 3/3, resetting on wrong bell)
///    with full 3D spatial audio emitted directly from each physical bell object.
/// </summary>
public class LampBellChallengeController : MonoBehaviour
{
    public const string DefaultBellQuestID = "joselina_bell_quest";
    public const string ChallengeObjectiveID = "identify_low_pitch_bell";
    public const string ReturnObjectiveID = "return_to_Joselina_bell";

    private enum ChallengeState
    {
        Idle,
        PlayingSequence,
        WaitingForSelection,
        BetweenRounds,
        Completed
    }

    public static LampBellChallengeController Instance { get; private set; }

    [Header("Quest Configuration")]
    [SerializeField] private string bellQuestID = DefaultBellQuestID;
    [SerializeField] private string challengeObjectiveID = ChallengeObjectiveID;
    [SerializeField] private int requiredConsecutiveRounds = 3;

    [Header("Camera Transition (Side Quest Completion Lines)")]
    [SerializeField] private Transform cameraLamp;
    [SerializeField] private int cameraLampStartElement = 3;
    [SerializeField] private int lowPitchDialogueElement = 5;
    [SerializeField] private int highPitchDialogueElement = 7;
    [SerializeField] private int cameraRestoreElement = 8;
    [SerializeField] private float cameraBlendDuration = 0.8f;

    [Header("Audio Clips (Assets/Prefabs/Bell)")]
    [SerializeField] private AudioClip lowPitchClip;
    [SerializeField] private AudioClip highPitchClip;

    [Header("Lamp Highlight")]
    [SerializeField] private Material lampOutlineMaterial;
    [SerializeField] private float lampGlowDuration = 3.0f;
    [SerializeField] private float activationInterval = 4.0f;
    [SerializeField] private float roundTransitionDelay = 2.0f;

    [Header("Fixed Lamp, Bell, and Activation Zone Sequence (4 Stations)")]
    [SerializeField] private LampBellStation[] stations = new LampBellStation[4];

    private static readonly Dictionary<Mesh, Mesh> SmoothMeshCache = new Dictionary<Mesh, Mesh>();

    private ChallengeState state = ChallengeState.Idle;
    private int consecutiveCorrectCount;
    private int currentRoundLowPitchIndex = -1;
    private int zoneOccupiedAtRoundStart = -1;
    private bool stayedInStartZoneDuringSequence;
    private int blockedZoneUntilExit = -1;

    private Transform playerTransform;
    private AudioSource dialoguePreviewAudioSource;
    private Material runtimeFallbackOutlineMaterial;

    // Camera transition state
    private Camera controlledCamera;
    private Behaviour cinemachineBrain;
    private Vector3 savedCameraPosition;
    private Quaternion savedCameraRotation;
    private bool isUsingCameraLamp;
    private Coroutine cameraBlendCoroutine;
    private Coroutine dialogueLampPreviewCoroutine;
    private Coroutine roundSequenceCoroutine;

    // Subtle status feedback message
    private string feedbackMessage = string.Empty;
    private float feedbackTimer;
    private Color feedbackColor = Color.white;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        SmoothMeshCache.Clear();
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (lowPitchClip == null)
            lowPitchClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Prefabs/Bell/LowPitch.MP3");

        if (highPitchClip == null)
            highPitchClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Prefabs/Bell/HighPitch.MP3");

        if (lampOutlineMaterial == null)
            lampOutlineMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/LampOutline.mat");
    }
#endif

    private void Awake()
    {
        if (gameObject.scene != SceneManager.GetActiveScene())
        {
            enabled = false;
            return;
        }

        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        AutoResolveSceneReferencesIfNeeded();
        SetupAudioSources();
        SetupLampOutlines();
        SetActiveLampHighlight(-1);
    }

    private void Start()
    {
        FindPlayer();
    }

    private void OnDisable()
    {
        StopChallengeRoutines();
        ForceRestorePlayerCameraImmediate();
        SetActiveLampHighlight(-1);
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (runtimeFallbackOutlineMaterial != null)
            Destroy(runtimeFallbackOutlineMaterial);
    }

    // ------------------------------------------------------------------
    // Dialogue Hooks (Side Quest Completion Lines: Elements 3, 5, 7, 8)
    // ------------------------------------------------------------------

    public void HandleDialogueLineShown(int elementIndex)
    {
        if (elementIndex == cameraLampStartElement)
        {
            EnterCameraLampPerspective();
            StartDialogueLampPreview();
        }
        else if (elementIndex == lowPitchDialogueElement)
        {
            PlayDialoguePreviewSound(lowPitchClip);
        }
        else if (elementIndex == highPitchDialogueElement)
        {
            PlayDialoguePreviewSound(highPitchClip);
        }
        else if (elementIndex == cameraRestoreElement)
        {
            StopDialogueLampPreview();
            RestorePlayerCameraPerspective();
        }
    }

    public void HandleDialogueEnded(bool startChallengeNow)
    {
        StopDialogueLampPreview();

        if (dialoguePreviewAudioSource != null && dialoguePreviewAudioSource.isPlaying)
        {
            dialoguePreviewAudioSource.Stop();
        }

        if (isUsingCameraLamp)
        {
            RestorePlayerCameraPerspective();
        }

        if (startChallengeNow)
        {
            BeginChallenge();
        }
    }

    private void PlayDialoguePreviewSound(AudioClip clip)
    {
        if (clip == null || dialoguePreviewAudioSource == null)
            return;

        dialoguePreviewAudioSource.Stop();
        dialoguePreviewAudioSource.volume = MenuSettings.ComputeSfxVolume(1f);
        dialoguePreviewAudioSource.clip = clip;
        dialoguePreviewAudioSource.Play();
    }

    private void EnterCameraLampPerspective()
    {
        AutoResolveSceneReferencesIfNeeded();
        if (cameraLamp == null)
            return;

        if (controlledCamera == null)
            controlledCamera = Camera.main;

        if (controlledCamera == null)
            return;

        if (!isUsingCameraLamp)
        {
            cinemachineBrain = FindCinemachineBrain(controlledCamera);
            savedCameraPosition = controlledCamera.transform.position;
            savedCameraRotation = controlledCamera.transform.rotation;

            if (cinemachineBrain != null)
                cinemachineBrain.enabled = false;

            isUsingCameraLamp = true;
        }

        if (cameraBlendCoroutine != null)
            StopCoroutine(cameraBlendCoroutine);

        cameraBlendCoroutine = StartCoroutine(
            BlendCameraRoutine(
                controlledCamera.transform.position,
                controlledCamera.transform.rotation,
                cameraLamp.position,
                cameraLamp.rotation,
                cameraBlendDuration,
                reEnableBrainOnComplete: false));
    }

    private void RestorePlayerCameraPerspective()
    {
        if (!isUsingCameraLamp)
            return;

        isUsingCameraLamp = false;

        if (controlledCamera == null)
        {
            if (cinemachineBrain != null)
                cinemachineBrain.enabled = true;
            return;
        }

        if (cameraBlendCoroutine != null)
            StopCoroutine(cameraBlendCoroutine);

        cameraBlendCoroutine = StartCoroutine(
            BlendCameraRoutine(
                controlledCamera.transform.position,
                controlledCamera.transform.rotation,
                savedCameraPosition,
                savedCameraRotation,
                cameraBlendDuration,
                reEnableBrainOnComplete: true));
    }

    private void ForceRestorePlayerCameraImmediate()
    {
        if (cameraBlendCoroutine != null)
        {
            StopCoroutine(cameraBlendCoroutine);
            cameraBlendCoroutine = null;
        }

        if (!isUsingCameraLamp)
            return;

        isUsingCameraLamp = false;

        if (controlledCamera != null)
        {
            controlledCamera.transform.SetPositionAndRotation(savedCameraPosition, savedCameraRotation);
        }

        if (cinemachineBrain != null)
        {
            cinemachineBrain.enabled = true;
        }
    }

    private IEnumerator BlendCameraRoutine(
        Vector3 fromPos,
        Quaternion fromRot,
        Vector3 toPos,
        Quaternion toRot,
        float duration,
        bool reEnableBrainOnComplete)
    {
        float dur = Mathf.Max(0.05f, duration);
        float elapsed = 0f;

        while (elapsed < dur)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / dur);
            float smooth = t * t * (3f - 2f * t);

            if (controlledCamera != null)
            {
                controlledCamera.transform.SetPositionAndRotation(
                    Vector3.Lerp(fromPos, toPos, smooth),
                    Quaternion.Slerp(fromRot, toRot, smooth));
            }

            yield return null;
        }

        if (controlledCamera != null)
        {
            controlledCamera.transform.SetPositionAndRotation(toPos, toRot);
        }

        if (reEnableBrainOnComplete && cinemachineBrain != null)
        {
            cinemachineBrain.enabled = true;
        }

        cameraBlendCoroutine = null;
    }

    private static Behaviour FindCinemachineBrain(Camera cam)
    {
        if (cam == null)
            return null;

        Behaviour[] behaviours = cam.GetComponents<Behaviour>();
        for (int i = 0; i < behaviours.Length; i++)
        {
            Behaviour b = behaviours[i];
            if (b != null && b.GetType().Name == "CinemachineBrain")
                return b;
        }

        return null;
    }

    private void StartDialogueLampPreview()
    {
        StopDialogueLampPreview();
        dialogueLampPreviewCoroutine = StartCoroutine(DialogueLampPreviewRoutine());
    }

    private void StopDialogueLampPreview()
    {
        if (dialogueLampPreviewCoroutine != null)
        {
            StopCoroutine(dialogueLampPreviewCoroutine);
            dialogueLampPreviewCoroutine = null;
        }

        if (state != ChallengeState.PlayingSequence)
        {
            SetActiveLampHighlight(-1);
        }
    }

    private IEnumerator DialogueLampPreviewRoutine()
    {
        // Brief pause while camera blends toward CameraLamp before highlighting Lamp -> Lamp (3)
        yield return new WaitForSecondsRealtime(Mathf.Min(0.45f, cameraBlendDuration * 0.5f));

        while (isUsingCameraLamp)
        {
            for (int i = 0; i < stations.Length; i++)
            {
                if (!isUsingCameraLamp)
                    break;

                SetActiveLampHighlight(i);

                float timer = 0f;
                while (timer < lampGlowDuration && isUsingCameraLamp)
                {
                    timer += Time.unscaledDeltaTime;
                    yield return null;
                }

                SetActiveLampHighlight(-1);

                if (!isUsingCameraLamp)
                    break;

                float gap = 0f;
                while (gap < 0.6f && isUsingCameraLamp)
                {
                    gap += Time.unscaledDeltaTime;
                    yield return null;
                }
            }
        }

        SetActiveLampHighlight(-1);
        dialogueLampPreviewCoroutine = null;
    }

    // ------------------------------------------------------------------
    // 3-Round Randomized Lamp and Bell Challenge
    // ------------------------------------------------------------------

    public void BeginChallenge()
    {
        if (state == ChallengeState.PlayingSequence ||
            state == ChallengeState.WaitingForSelection ||
            state == ChallengeState.BetweenRounds ||
            state == ChallengeState.Completed)
        {
            return;
        }

        AutoResolveSceneReferencesIfNeeded();
        SetupAudioSources();
        SetupLampOutlines();
        FindPlayer();

        consecutiveCorrectCount = 0;
        QuestManager qm = QuestManager.Instance;
        if (qm != null)
        {
            qm.ResetCurrentObjectiveProgress(challengeObjectiveID);
        }

        StartNextRound(initialDelay: 1.0f);
    }

    private void StartNextRound(float initialDelay)
    {
        if (roundSequenceCoroutine != null)
            StopCoroutine(roundSequenceCoroutine);

        roundSequenceCoroutine = StartCoroutine(RunRoundSequenceRoutine(initialDelay));
    }

    private IEnumerator RunRoundSequenceRoutine(float initialDelay)
    {
        state = ChallengeState.PlayingSequence;
        SetActiveLampHighlight(-1);

        // Randomize which single bell (0..3) plays LowPitch this round; the other 3 play HighPitch.
        currentRoundLowPitchIndex = UnityEngine.Random.Range(0, stations.Length);

        FindPlayer();
        zoneOccupiedAtRoundStart = GetPlayerOccupiedStationIndex();
        stayedInStartZoneDuringSequence = zoneOccupiedAtRoundStart >= 0;
        blockedZoneUntilExit = -1;

        if (initialDelay > 0f)
        {
            float delayElapsed = 0f;
            while (delayElapsed < initialDelay)
            {
                UpdateStartZoneExitTracking();
                delayElapsed += Time.deltaTime;
                yield return null;
            }
        }

        for (int i = 0; i < stations.Length; i++)
        {
            // 1. Glow current lamp white for ~3 seconds (only one lamp glows at a time)
            SetActiveLampHighlight(i);

            float glowElapsed = 0f;
            while (glowElapsed < lampGlowDuration)
            {
                UpdateStartZoneExitTracking();
                glowElapsed += Time.deltaTime;
                yield return null;
            }

            // 2. Remove lamp highlight after its 3-second activation period
            SetActiveLampHighlight(-1);

            // 3. Play assigned bell sound on the corresponding bell
            AudioClip assignedClip = (i == currentRoundLowPitchIndex) ? lowPitchClip : highPitchClip;
            PlayStationBellSound(i, assignedClip);

            if (i < stations.Length - 1)
            {
                // 4. Wait ~4 seconds before activating the next lamp and bell
                float intervalElapsed = 0f;
                while (intervalElapsed < activationInterval)
                {
                    UpdateStartZoneExitTracking();
                    intervalElapsed += Time.deltaTime;
                    yield return null;
                }
            }
            else
            {
                // After the 4th bell starts, wait until its sound finishes before allowing selection
                float finalSoundDuration = assignedClip != null
                    ? Mathf.Clamp(assignedClip.length, 1.2f, 4.0f)
                    : 1.5f;

                float waitFinal = 0f;
                while (waitFinal < finalSoundDuration)
                {
                    UpdateStartZoneExitTracking();
                    waitFinal += Time.deltaTime;
                    yield return null;
                }
            }
        }

        // If the player never moved out of the zone they were standing in when this round started,
        // wait for them to step out (or step into another zone) so they don't accidentally auto-select.
        int currentZone = GetPlayerOccupiedStationIndex();
        if (stayedInStartZoneDuringSequence && currentZone == zoneOccupiedAtRoundStart)
        {
            blockedZoneUntilExit = currentZone;
        }
        else
        {
            blockedZoneUntilExit = -1;
        }

        roundSequenceCoroutine = null;
        state = ChallengeState.WaitingForSelection;
        ShowFeedback("Stand in front of the bell that played the Low-Pitched sound.", new Color(1f, 0.92f, 0.55f, 1f), 3.0f);
    }

    private void UpdateStartZoneExitTracking()
    {
        if (!stayedInStartZoneDuringSequence)
            return;

        if (GetPlayerOccupiedStationIndex() != zoneOccupiedAtRoundStart)
        {
            stayedInStartZoneDuringSequence = false;
        }
    }

    private void PlayStationBellSound(int stationIndex, AudioClip clip)
    {
        if (clip == null || stationIndex < 0 || stationIndex >= stations.Length)
            return;

        LampBellStation station = stations[stationIndex];
        if (station == null)
            return;

        if (station.bellAudioSource == null && station.bell != null)
        {
            SetupAudioSources();
        }

        if (station.bellAudioSource == null)
            return;

        ConfigurePhysicalBellAudioSource(station.bellAudioSource);
        station.bellAudioSource.Stop();
        station.bellAudioSource.volume = MenuSettings.ComputeSfxVolume(1f);
        station.bellAudioSource.clip = clip;
        station.bellAudioSource.Play();
    }

    private void Update()
    {
        if (feedbackTimer > 0f)
        {
            feedbackTimer -= Time.deltaTime;
            if (feedbackTimer <= 0f)
                feedbackMessage = string.Empty;
        }

        QuestManager qm = QuestManager.Instance;
        if (qm != null && qm.IsQuestCompleted(bellQuestID))
        {
            if (state != ChallengeState.Completed)
            {
                StopChallengeRoutines();
                SetActiveLampHighlight(-1);
                state = ChallengeState.Completed;
            }
            return;
        }

        // Safety auto-start if joselina_bell_quest is active on the challenge objective while Idle
        if (state == ChallengeState.Idle &&
            !QuestNPCInteraction.IsInDialogue &&
            qm != null &&
            qm.ActiveQuest != null &&
            qm.ActiveQuest.questID == bellQuestID &&
            IsChallengeObjectiveCurrent(qm))
        {
            BeginChallenge();
            return;
        }

        if (state != ChallengeState.WaitingForSelection)
            return;

        if (Time.timeScale <= 0.0001f ||
            QuestNPCInteraction.IsInDialogue ||
            MapVideoController.IsVideoPlaying ||
            PlayerStatsHUD.IsTooltipOpen)
        {
            return;
        }

        if (playerTransform == null)
        {
            FindPlayer();
            if (playerTransform == null)
                return;
        }

        int occupiedIndex = GetPlayerOccupiedStationIndex();
        if (blockedZoneUntilExit >= 0)
        {
            if (occupiedIndex != blockedZoneUntilExit)
                blockedZoneUntilExit = -1;
            else
                return;
        }

        if (occupiedIndex >= 0)
        {
            EvaluatePlayerSelection(occupiedIndex);
        }
    }

    private void EvaluatePlayerSelection(int selectedStationIndex)
    {
        if (state != ChallengeState.WaitingForSelection)
            return;

        state = ChallengeState.BetweenRounds;

        QuestManager qm = QuestManager.Instance;
        bool isCorrect = selectedStationIndex == currentRoundLowPitchIndex;

        if (isCorrect)
        {
            consecutiveCorrectCount++;

            if (qm != null)
            {
                qm.AddObjectiveProgress(challengeObjectiveID, 1);
            }

            if (consecutiveCorrectCount >= requiredConsecutiveRounds)
            {
                state = ChallengeState.Completed;
                SetActiveLampHighlight(-1);
                ShowFeedback(
                    $"Correct! ({requiredConsecutiveRounds}/{requiredConsecutiveRounds}) — Return to Joselina!",
                    new Color(0.45f, 0.95f, 0.6f, 1f),
                    4.5f);
                return;
            }

            ShowFeedback(
                $"Correct! ({consecutiveCorrectCount}/{requiredConsecutiveRounds}) — Prepare for Round {consecutiveCorrectCount + 1}...",
                new Color(0.45f, 0.95f, 0.6f, 1f),
                roundTransitionDelay + 0.5f);

            StartNextRound(initialDelay: roundTransitionDelay);
        }
        else
        {
            consecutiveCorrectCount = 0;

            if (qm != null)
            {
                qm.ResetCurrentObjectiveProgress(challengeObjectiveID);
            }

            ShowFeedback(
                $"Wrong bell! Progress reset (0/{requiredConsecutiveRounds}). Starting new sequence...",
                new Color(1f, 0.45f, 0.45f, 1f),
                roundTransitionDelay + 0.8f);

            StartNextRound(initialDelay: roundTransitionDelay + 0.4f);
        }
    }

    private bool IsChallengeObjectiveCurrent(QuestManager qm)
    {
        if (qm == null || qm.ActiveQuest == null || qm.ActiveQuest.objectives == null)
            return false;

        int idx = qm.CurrentObjectiveIndex;
        if (idx < 0 || idx >= qm.ActiveQuest.objectives.Length)
            return false;

        QuestObjectiveData obj = qm.ActiveQuest.objectives[idx];
        return obj != null && obj.objectiveID == challengeObjectiveID;
    }

    private int GetPlayerOccupiedStationIndex()
    {
        if (playerTransform == null)
            return -1;

        Vector3 playerPos = playerTransform.position;
        Vector3 playerWaist = playerPos + Vector3.up * 0.9f;

        int bestIndex = -1;
        float bestDistSq = float.MaxValue;

        for (int i = 0; i < stations.Length; i++)
        {
            LampBellStation station = stations[i];
            if (station == null || station.activationZone == null)
                continue;

            Collider zone = station.activationZone;
            if (!zone.enabled || !zone.gameObject.activeInHierarchy)
                continue;

            Bounds b = zone.bounds;
            if (Mathf.Abs(playerPos.y - b.center.y) > 2.4f)
                continue;

            bool insideCollider = IsPointInsideCollider(zone, playerPos) || IsPointInsideCollider(zone, playerWaist);

            float dx = playerPos.x - b.center.x;
            float dz = playerPos.z - b.center.z;
            float flatDistSq = dx * dx + dz * dz;
            float effectiveRadius = Mathf.Max(0.85f, Mathf.Max(b.extents.x, b.extents.z) + 0.15f);

            if (insideCollider || flatDistSq <= effectiveRadius * effectiveRadius)
            {
                if (flatDistSq < bestDistSq)
                {
                    bestDistSq = flatDistSq;
                    bestIndex = i;
                }
            }
        }

        return bestIndex;
    }

    private static bool IsPointInsideCollider(Collider col, Vector3 point)
    {
        Vector3 closest = col.ClosestPoint(point);
        return (closest - point).sqrMagnitude < 0.0004f;
    }

    private void StopChallengeRoutines()
    {
        StopDialogueLampPreview();

        if (roundSequenceCoroutine != null)
        {
            StopCoroutine(roundSequenceCoroutine);
            roundSequenceCoroutine = null;
        }
    }

    // ------------------------------------------------------------------
    // Setup & Highlight Helpers
    // ------------------------------------------------------------------

    private void FindPlayer()
    {
        if (playerTransform != null)
            return;

        GameObject pObj = GameObject.FindGameObjectWithTag("Player");
        if (pObj != null && pObj.scene == gameObject.scene)
        {
            playerTransform = pObj.transform;
            return;
        }

        ThirdPersonController tpc = FindFirstObjectByType<ThirdPersonController>();
        if (tpc != null && tpc.gameObject.scene == gameObject.scene)
        {
            playerTransform = tpc.transform;
        }
    }

    private void AutoResolveSceneReferencesIfNeeded()
    {
        if (cameraLamp == null)
        {
            GameObject camObj = GameObject.Find("CameraLamp");
            if (camObj != null)
                cameraLamp = camObj.transform;
        }

        if (stations == null || stations.Length != 4)
        {
            Array.Resize(ref stations, 4);
        }

        string[] lampNames = { "Lamp", "Lamp (1)", "Lamp (2)", "Lamp (3)" };
        string[] bellNames = { "Bell_prop", "Bell_prop (1)", "Bell_prop (2)", "Bell_prop (3)" };
        string[] altBellNames = { "Bell_Prop", "Bell_Prop (1)", "Bell_Prop (2)", "Bell_Prop (3)" };
        string[] zoneNames = { "Cylinder", "Cylinder (1)", "Cylinder (2)", "Cylinder (3)" };

        GameObject lampsRoot = GameObject.Find("Lamps");
        GameObject bellsRoot = GameObject.Find("Bells");
        GameObject zonesRoot = GameObject.Find("BellsActivation");

        for (int i = 0; i < 4; i++)
        {
            if (stations[i] == null)
                stations[i] = new LampBellStation();

            if (string.IsNullOrEmpty(stations[i].label))
                stations[i].label = $"Station {i + 1} ({lampNames[i]} / {bellNames[i]})";

            if (stations[i].lamp == null)
            {
                stations[i].lamp = FindNamedChildOrGlobal(
                    lampsRoot != null ? lampsRoot.transform : null,
                    lampNames[i],
                    i);
            }

            if (stations[i].bell == null)
            {
                Transform bell = FindNamedChildOrGlobal(
                    bellsRoot != null ? bellsRoot.transform : null,
                    bellNames[i],
                    i);
                if (bell == null)
                {
                    bell = FindNamedChildOrGlobal(
                        bellsRoot != null ? bellsRoot.transform : null,
                        altBellNames[i],
                        i);
                }
                stations[i].bell = bell;
            }

            if (stations[i].activationZone == null)
            {
                Transform zoneTrans = FindNamedChildOrGlobal(
                    zonesRoot != null ? zonesRoot.transform : null,
                    zoneNames[i],
                    i);
                if (zoneTrans != null)
                    stations[i].activationZone = zoneTrans.GetComponent<Collider>();
            }
        }
    }

    private static Transform FindNamedChildOrGlobal(Transform parent, string exactName, int fallbackChildIndex)
    {
        if (parent != null)
        {
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c != null && string.Equals(c.name, exactName, StringComparison.OrdinalIgnoreCase))
                    return c;
            }

            if (fallbackChildIndex >= 0 && fallbackChildIndex < parent.childCount)
                return parent.GetChild(fallbackChildIndex);
        }

        GameObject found = GameObject.Find(exactName);
        return found != null ? found.transform : null;
    }

    private void SetupAudioSources()
    {
        if (dialoguePreviewAudioSource == null)
        {
            dialoguePreviewAudioSource = gameObject.GetComponent<AudioSource>();
            if (dialoguePreviewAudioSource == null)
                dialoguePreviewAudioSource = gameObject.AddComponent<AudioSource>();
        }

        // Exception: Dialogue explanation sounds (Element 5 LowPitch & Element 7 HighPitch)
        // play directly to the player (2D non-spatial).
        dialoguePreviewAudioSource.playOnAwake = false;
        dialoguePreviewAudioSource.loop = false;
        dialoguePreviewAudioSource.spatialBlend = 0f;
        dialoguePreviewAudioSource.spatialize = false;

        for (int i = 0; i < stations.Length; i++)
        {
            LampBellStation station = stations[i];
            if (station == null || station.bell == null)
                continue;

            if (station.bellAudioSource == null)
            {
                station.bellAudioSource = station.bell.GetComponent<AudioSource>();
                if (station.bellAudioSource == null)
                    station.bellAudioSource = station.bell.GetComponentInChildren<AudioSource>();
                if (station.bellAudioSource == null)
                    station.bellAudioSource = station.bell.gameObject.AddComponent<AudioSource>();
            }

            ConfigurePhysicalBellAudioSource(station.bellAudioSource);
        }
    }

    private static void ConfigurePhysicalBellAudioSource(AudioSource source)
    {
        if (source == null)
            return;

        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 1f;
        source.spatialize = true;
        source.dopplerLevel = 0f;
        source.spread = 0f;
        source.minDistance = 2.0f;
        source.maxDistance = 50.0f;
        source.rolloffMode = AudioRolloffMode.Custom;
        source.SetCustomCurve(
            AudioSourceCurveType.CustomRolloff,
            new AnimationCurve(
                new Keyframe(0.00f, 1.00f),
                new Keyframe(0.04f, 1.00f),
                new Keyframe(0.16f, 0.70f),
                new Keyframe(0.32f, 0.45f),
                new Keyframe(0.56f, 0.25f),
                new Keyframe(0.80f, 0.10f),
                new Keyframe(1.00f, 0.00f)));
    }

    private Material ResolveLampOutlineMaterial()
    {
        if (lampOutlineMaterial != null)
            return lampOutlineMaterial;

        if (runtimeFallbackOutlineMaterial == null)
        {
            Shader shader = Shader.Find("Ligaya/MushroomOutline");
            if (shader == null)
                return null;

            runtimeFallbackOutlineMaterial = new Material(shader)
            {
                name = "LampOutline (Runtime)"
            };
            runtimeFallbackOutlineMaterial.SetColor("_OutlineColor", new Color(1.25f, 1.25f, 1.25f, 0.98f));
            runtimeFallbackOutlineMaterial.SetFloat("_OutlineWidth", 3.2f);
            runtimeFallbackOutlineMaterial.SetColor("_GlowColor", new Color(1.2f, 1.2f, 1.2f, 1f));
            runtimeFallbackOutlineMaterial.SetFloat("_GlowStrength", 0.45f);
            runtimeFallbackOutlineMaterial.SetFloat("_GlowPower", 2.2f);
        }

        return runtimeFallbackOutlineMaterial;
    }

    private void SetupLampOutlines()
    {
        Material outlineMat = ResolveLampOutlineMaterial();
        if (outlineMat == null)
            return;

        for (int i = 0; i < stations.Length; i++)
        {
            LampBellStation station = stations[i];
            if (station == null || station.lamp == null || station.lampOutlineRenderers.Count > 0)
                continue;

            MeshRenderer[] renderers = station.lamp.GetComponentsInChildren<MeshRenderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                MeshRenderer src = renderers[r];
                if (src == null || src.gameObject.name == "LampHighlightOutline")
                    continue;

                MeshFilter srcFilter = src.GetComponent<MeshFilter>();
                if (srcFilter == null || srcFilter.sharedMesh == null)
                    continue;

                GameObject outlineObj = new GameObject("LampHighlightOutline");
                outlineObj.layer = src.gameObject.layer;
                outlineObj.transform.SetParent(src.transform, false);

                MeshFilter mf = outlineObj.AddComponent<MeshFilter>();
                mf.sharedMesh = GetOrCreateSmoothOutlineMesh(srcFilter.sharedMesh);

                MeshRenderer mr = outlineObj.AddComponent<MeshRenderer>();
                int subMeshCount = Mathf.Max(1, mf.sharedMesh.subMeshCount);
                Material[] mats = new Material[subMeshCount];
                for (int m = 0; m < subMeshCount; m++)
                    mats[m] = outlineMat;

                mr.sharedMaterials = mats;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                mr.enabled = false;

                station.lampOutlineRenderers.Add(mr);
            }
        }
    }

    private void SetActiveLampHighlight(int activeIndex)
    {
        for (int i = 0; i < stations.Length; i++)
        {
            LampBellStation station = stations[i];
            if (station == null)
                continue;

            bool enable = i == activeIndex;
            for (int r = 0; r < station.lampOutlineRenderers.Count; r++)
            {
                if (station.lampOutlineRenderers[r] != null)
                    station.lampOutlineRenderers[r].enabled = enable;
            }
        }
    }

    private static Mesh GetOrCreateSmoothOutlineMesh(Mesh source)
    {
        if (source == null)
            return null;

        if (SmoothMeshCache.TryGetValue(source, out Mesh cached) && cached != null)
            return cached;

        if (!source.isReadable)
        {
            SmoothMeshCache[source] = source;
            return source;
        }

        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;
        if (normals == null || normals.Length != vertices.Length)
        {
            SmoothMeshCache[source] = source;
            return source;
        }

        const float quantize = 10000f;
        Dictionary<Vector3Int, Vector3> sums = new Dictionary<Vector3Int, Vector3>(vertices.Length);
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3Int key = Vector3Int.RoundToInt(vertices[i] * quantize);
            sums.TryGetValue(key, out Vector3 sum);
            sums[key] = sum + normals[i];
        }

        Vector3[] smooth = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 s = sums[Vector3Int.RoundToInt(vertices[i] * quantize)];
            smooth[i] = s.sqrMagnitude > 1e-8f ? s.normalized : normals[i];
        }

        Mesh clone = Instantiate(source);
        clone.name = source.name + "_LampOutline";
        clone.SetUVs(3, smooth);

        SmoothMeshCache[source] = clone;
        return clone;
    }

    private void ShowFeedback(string message, Color color, float duration)
    {
        feedbackMessage = message;
        feedbackColor = color;
        feedbackTimer = duration;
    }

    private void OnGUI()
    {
        if (string.IsNullOrEmpty(feedbackMessage) || feedbackTimer <= 0f)
            return;

        if (QuestNPCInteraction.IsInDialogue || MapVideoController.IsVideoPlaying || Time.timeScale == 0f)
            return;

        GUIStyle style = new GUIStyle(GUI.skin.box);
        style.alignment = TextAnchor.MiddleCenter;
        style.fontSize = 18;
        style.fontStyle = FontStyle.Bold;
        style.wordWrap = true;
        style.normal.textColor = feedbackColor;

        float width = 540f;
        float height = 46f;
        float x = (Screen.width - width) * 0.5f;
        float y = Screen.height - 130f;

        GUI.color = new Color(0f, 0f, 0f, 0.78f);
        GUI.Box(new Rect(x - 2f, y - 2f, width + 4f, height + 4f), GUIContent.none);

        GUI.color = Color.white;
        GUI.Box(new Rect(x, y, width, height), feedbackMessage, style);
    }
}

