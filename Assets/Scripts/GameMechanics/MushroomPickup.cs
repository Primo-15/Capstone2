using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using StarterAssets;

public class MushroomPickup : MonoBehaviour
{
    public const string DefaultQuestID = "joselina_mushroom_quest";
    public const string DefaultObjectiveID = "collect_mushrooms";

    [Header("Quest Settings")]
    [SerializeField] private string questID = DefaultQuestID;
    [SerializeField] private string objectiveID = DefaultObjectiveID;

    [Header("Pickup Settings")]
    [SerializeField] private float pickupRange = 2.8f;
    [SerializeField] private float maxVerticalDelta = 4.5f;
    [SerializeField] private KeyCode pickupKey = KeyCode.E;

    [Header("Prompt UI")]
    [SerializeField] private GameObject promptUI;
    [SerializeField] private bool showOnScreenPrompt = true;
    [SerializeField] private string promptText = "Press [E] to collect Mushroom";

    [Header("Highlight / Outline (visual only)")]
    [SerializeField] private bool enableHighlight = true;
    [SerializeField] private Material outlineMaterial;
    [Tooltip("Hide the outline when solid geometry (terrain, trees, tents, walls) blocks the view between the camera and the mushroom.")]
    [SerializeField] private bool requireLineOfSight = true;
    [SerializeField] private float maxHighlightDistance = 45f;
    [SerializeField] private float lineOfSightInterval = 0.1f;
    [SerializeField] private LayerMask lineOfSightMask = Physics.DefaultRaycastLayers;

    private static readonly List<MushroomPickup> ActiveMushrooms = new List<MushroomPickup>();
    private static readonly Dictionary<Mesh, Mesh> OutlineMeshCache = new Dictionary<Mesh, Mesh>();
    private static readonly RaycastHit[] LineOfSightHits = new RaycastHit[16];
    private static Material fallbackOutlineMaterial;
    private static bool sceneHookRegistered;

    private readonly List<Renderer> highlightRenderers = new List<Renderer>();
    private bool highlightVisible = true;
    private float nextLineOfSightCheck;
    private bool wasHighlightQuestActive;

    private Transform player;
    private Renderer[] cachedRenderers;
    private bool isCollected;
    private bool inRange;

    public bool IsCollected => isCollected;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ActiveMushrooms.Clear();
        OutlineMeshCache.Clear();
        fallbackOutlineMaterial = null;
        sceneHookRegistered = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void RegisterSceneHook()
    {
        if (!sceneHookRegistered)
        {
            sceneHookRegistered = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        EnsureMushroomsConfiguredInM4(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive)
            return;

        EnsureMushroomsConfiguredInM4(scene);
    }

    private static void EnsureMushroomsConfiguredInM4(Scene scene)
    {
        if (!scene.IsValid() || scene.name != "M4")
            return;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root == null || root.name != "Nature Environment")
                continue;

            for (int i = 0; i < root.transform.childCount; i++)
            {
                Transform child = root.transform.GetChild(i);
                if (child == null)
                    continue;

                if (child.name.IndexOf("Mushroom", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (child.GetComponentInChildren<Renderer>(true) == null)
                    continue;

                if (child.GetComponent<MushroomPickup>() == null)
                {
                    child.gameObject.AddComponent<MushroomPickup>();
                }
            }
        }
    }

    private void Awake()
    {
        cachedRenderers = GetComponentsInChildren<Renderer>(true);
        SetupHighlight();
    }

    private void OnEnable()
    {
        if (!ActiveMushrooms.Contains(this))
            ActiveMushrooms.Add(this);
    }

    private void OnDisable()
    {
        ActiveMushrooms.Remove(this);
        inRange = false;

        if (promptUI != null)
            promptUI.SetActive(false);
    }

    private void Start()
    {
        FindPlayer();

        if (promptUI != null)
            promptUI.SetActive(false);
    }

    private void FindPlayer()
    {
        if (player != null)
            return;

        GameObject pObj = GameObject.FindWithTag("Player");
        if (pObj != null && pObj.scene == gameObject.scene)
        {
            player = pObj.transform;
            return;
        }

        ThirdPersonController tpc = FindFirstObjectByType<ThirdPersonController>();
        if (tpc != null && tpc.gameObject.scene == gameObject.scene)
        {
            player = tpc.transform;
        }
    }

    private Vector3 GetPickupCenter()
    {
        if (cachedRenderers != null && cachedRenderers.Length > 0)
        {
            bool hasBounds = false;
            Bounds combined = default;

            foreach (Renderer r in cachedRenderers)
            {
                if (r == null || !r.enabled)
                    continue;

                if (!hasBounds)
                {
                    combined = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }

            if (hasBounds)
                return combined.center;
        }

        return transform.position;
    }

    private bool IsCollectionObjectiveActive()
    {
        QuestManager qm = QuestManager.Instance;
        if (qm == null || qm.ActiveQuest == null)
            return false;

        if (qm.ActiveQuest.questID != questID)
            return false;

        int index = qm.CurrentObjectiveIndex;
        if (index < 0 || qm.ActiveQuest.objectives == null || index >= qm.ActiveQuest.objectives.Length)
            return false;

        QuestObjectiveData obj = qm.ActiveQuest.objectives[index];
        return obj != null && obj.objectiveID == objectiveID;
    }

    private float GetHorizontalDistanceToPlayer()
    {
        Vector3 playerPos = player.position;
        Vector3 center = GetPickupCenter();

        if (Mathf.Abs(playerPos.y - center.y) > maxVerticalDelta)
            return float.MaxValue;

        return Vector2.Distance(
            new Vector2(playerPos.x, playerPos.z),
            new Vector2(center.x, center.z)
        );
    }

    private bool IsClosestCandidateInRange(float myDistance)
    {
        for (int i = 0; i < ActiveMushrooms.Count; i++)
        {
            MushroomPickup other = ActiveMushrooms[i];
            if (other == null || other == this || other.isCollected || !other.isActiveAndEnabled)
                continue;

            if (other.gameObject.scene != gameObject.scene || other.player == null)
                continue;

            float otherDist = other.GetHorizontalDistanceToPlayer();
            if (otherDist <= other.pickupRange && otherDist < myDistance - 0.001f)
                return false;
        }

        return true;
    }

    private void Update()
    {
        if (isCollected || gameObject.scene != SceneManager.GetActiveScene())
        {
            SetInRange(false);
            return;
        }

        if (MapVideoController.IsVideoPlaying ||
            M1DisclaimerUI.IsDisclaimerOpen ||
            PlayerStatsHUD.IsTooltipOpen ||
            QuestNPCInteraction.IsInDialogue ||
            Time.timeScale == 0f ||
            !IsCollectionObjectiveActive())
        {
            SetInRange(false);
            return;
        }

        if (player == null)
        {
            FindPlayer();
            if (player == null)
            {
                SetInRange(false);
                return;
            }
        }

        float dist = GetHorizontalDistanceToPlayer();
        bool canPick = dist <= pickupRange && IsClosestCandidateInRange(dist);
        SetInRange(canPick);

        if (inRange && Input.GetKeyDown(pickupKey))
        {
            Collect();
        }
    }

    private void SetInRange(bool value)
    {
        if (inRange == value)
            return;

        inRange = value;
        if (promptUI != null && promptUI.activeSelf != value)
            promptUI.SetActive(value);
    }

    public void Collect()
    {
        if (isCollected)
            return;

        QuestManager qm = QuestManager.Instance;
        if (qm == null)
            return;

        // Mark collected first so this mushroom can never be counted more than once.
        isCollected = true;
        SetInRange(false);

        if (!qm.AddObjectiveProgress(objectiveID, 1))
        {
            isCollected = false;
            return;
        }

        Debug.Log($"[MushroomPickup] Collected mushroom: {name}");
        gameObject.SetActive(false);
    }

    // ------------------------------------------------------------------
    // Highlight / outline (visual only - does not touch pickup or quest logic)
    // ------------------------------------------------------------------

    private Material ResolveOutlineMaterial()
    {
        if (outlineMaterial != null)
            return outlineMaterial;

        if (fallbackOutlineMaterial == null)
        {
            Shader shader = Shader.Find("Ligaya/MushroomOutline");
            if (shader == null)
                return null;

            fallbackOutlineMaterial = new Material(shader) { name = "MushroomOutline (Runtime)" };
        }

        return fallbackOutlineMaterial;
    }

    private void SetupHighlight()
    {
        if (!enableHighlight || cachedRenderers == null)
            return;

        Material mat = ResolveOutlineMaterial();
        if (mat == null)
            return;

        foreach (Renderer r in cachedRenderers)
        {
            MeshRenderer sourceRenderer = r as MeshRenderer;
            if (sourceRenderer == null)
                continue;

            MeshFilter sourceFilter = sourceRenderer.GetComponent<MeshFilter>();
            if (sourceFilter == null || sourceFilter.sharedMesh == null)
                continue;

            GameObject go = new GameObject("HighlightOutline");
            go.layer = sourceRenderer.gameObject.layer;
            go.transform.SetParent(sourceRenderer.transform, false);

            MeshFilter filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = GetOutlineMesh(sourceFilter.sharedMesh);

            MeshRenderer outline = go.AddComponent<MeshRenderer>();
            Material[] mats = new Material[Mathf.Max(1, filter.sharedMesh.subMeshCount)];
            for (int i = 0; i < mats.Length; i++)
                mats[i] = mat;

            outline.sharedMaterials = mats;
            outline.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            outline.receiveShadows = false;
            outline.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            outline.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            outline.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            highlightRenderers.Add(outline);
        }

        // Hidden by default; only shown while the Joselina mushroom quest is active.
        highlightVisible = false;
        foreach (Renderer outline in highlightRenderers)
            outline.enabled = false;

        nextLineOfSightCheck = 0f;
    }

    // Clones the mesh and bakes position-averaged normals into UV3 so the outline has no gaps on hard edges.
    // Falls back to the original mesh (shader then uses the regular normals) if the mesh is not readable.
    private static Mesh GetOutlineMesh(Mesh source)
    {
        if (source == null)
            return null;

        if (OutlineMeshCache.TryGetValue(source, out Mesh cached) && cached != null)
            return cached;

        if (!source.isReadable)
        {
            OutlineMeshCache[source] = source;
            return source;
        }

        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;
        if (normals == null || normals.Length != vertices.Length)
        {
            OutlineMeshCache[source] = source;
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
        clone.name = source.name + "_Outline";
        clone.SetUVs(3, smooth);

        OutlineMeshCache[source] = clone;
        return clone;
    }

    private void LateUpdate()
    {
        UpdateHighlightVisibility();
    }

    private void UpdateHighlightVisibility()
    {
        if (highlightRenderers.Count == 0)
            return;

        if (isCollected || gameObject.scene != SceneManager.GetActiveScene())
        {
            SetHighlightVisible(false);
            return;
        }

        // The outline is only shown while joselina_mushroom_quest is the active quest.
        bool questActive = IsHighlightQuestActive();
        if (!questActive)
        {
            wasHighlightQuestActive = false;
            SetHighlightVisible(false);
            return;
        }

        if (!wasHighlightQuestActive)
        {
            wasHighlightQuestActive = true;
            nextLineOfSightCheck = 0f; // evaluate line of sight immediately when the quest starts
        }

        if (Time.unscaledTime < nextLineOfSightCheck)
            return;

        nextLineOfSightCheck = Time.unscaledTime + Mathf.Max(0.02f, lineOfSightInterval);

        Camera cam = Camera.main;
        if (cam == null || !TryGetVisualBounds(out Bounds bounds))
            return;

        Vector3 camPos = cam.transform.position;
        if (Vector3.Distance(camPos, bounds.center) > maxHighlightDistance)
        {
            SetHighlightVisible(false);
            return;
        }

        SetHighlightVisible(!requireLineOfSight || HasLineOfSight(camPos, bounds));
    }

    private bool IsHighlightQuestActive()
    {
        QuestManager qm = QuestManager.Instance;
        return qm != null && qm.ActiveQuest != null && qm.ActiveQuest.questID == questID;
    }

    private bool TryGetVisualBounds(out Bounds bounds)
    {
        bounds = default;
        bool has = false;

        foreach (Renderer r in cachedRenderers)
        {
            if (r == null || !r.enabled)
                continue;

            if (!has)
            {
                bounds = r.bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        return has;
    }

    private bool HasLineOfSight(Vector3 from, Bounds bounds)
    {
        Vector3 c = bounds.center;
        Vector3 e = bounds.extents;

        // Several sample points so a mushroom partly hidden by grass/rocks still counts as visible,
        // while one fully behind a wall/tree/terrain does not.
        Vector3[] samples =
        {
            c + Vector3.up * (e.y * 0.8f),
            c,
            c + Vector3.right * (e.x * 0.6f),
            c - Vector3.right * (e.x * 0.6f),
            c + Vector3.forward * (e.z * 0.6f),
            c - Vector3.forward * (e.z * 0.6f)
        };

        for (int i = 0; i < samples.Length; i++)
        {
            if (IsPointVisibleFrom(from, samples[i]))
                return true;
        }

        return false;
    }

    private bool IsPointVisibleFrom(Vector3 from, Vector3 point)
    {
        Vector3 toPoint = point - from;
        float distance = toPoint.magnitude;
        if (distance < 0.1f)
            return true;

        int count = Physics.RaycastNonAlloc(
            from,
            toPoint / distance,
            LineOfSightHits,
            distance - 0.05f,
            lineOfSightMask,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider col = LineOfSightHits[i].collider;
            if (col == null || col.transform.IsChildOf(transform))
                continue;

            // The player (and its camera follow target) never counts as an obstacle.
            if (col.GetComponentInParent<ThirdPersonController>() != null)
                continue;

            return false;
        }

        return true;
    }

    private void SetHighlightVisible(bool visible)
    {
        if (highlightVisible == visible)
            return;

        highlightVisible = visible;
        for (int i = 0; i < highlightRenderers.Count; i++)
        {
            if (highlightRenderers[i] != null)
                highlightRenderers[i].enabled = visible;
        }
    }

    private void OnGUI()
    {
        if (isCollected || !inRange || !showOnScreenPrompt || promptUI != null)
            return;

        if (QuestNPCInteraction.IsInDialogue || MapVideoController.IsVideoPlaying || Time.timeScale == 0f)
            return;

        GUIStyle style = new GUIStyle(GUI.skin.box);
        style.alignment = TextAnchor.MiddleCenter;
        style.fontSize = 18;
        style.fontStyle = FontStyle.Bold;
        style.normal.textColor = Color.white;

        float width = 300f;
        float height = 44f;
        float x = (Screen.width - width) * 0.5f;
        float y = Screen.height - 120f;

        GUI.color = new Color(0f, 0f, 0f, 0.75f);
        GUI.Box(new Rect(x - 2f, y - 2f, width + 4f, height + 4f), GUIContent.none);

        GUI.color = Color.white;
        GUI.Box(new Rect(x, y, width, height), promptText, style);
    }
}
