using UnityEngine;
using UnityEngine.Events;
using TMPro;

[System.Serializable]
public class ObjectiveDialogue
{
    [Tooltip("Use these lines while this objective is the active one.")]
    public string objectiveID;

    [TextArea(2, 4)]
    public string[] lines;
}


public class QuestNPCInteraction : MonoBehaviour
{
    [Header("NPC Settings")]
    [SerializeField] private string npcName = "NPC";
    [SerializeField] private float interactionRange = 3f;
    [SerializeField] private KeyCode interactionKey = KeyCode.E;
    [SerializeField] private Transform player;

    [Tooltip("Untick for objects that must stay put when talked to (like a gate). When unticked, the object will NOT rotate toward the player.")]
    [SerializeField] private bool facePlayerOnInteract = true;

    [Header("Dialogue Settings")]
    [SerializeField] private GameObject dialoguePanel;
    [SerializeField] private TMP_Text dialogueText;

    [Tooltip("Seconds the player must wait between E presses, so they can't spam through the dialogue.")]
    [SerializeField] private float advanceCooldown = 0.5f;
    private float nextAdvanceTime;

    [Tooltip("Name shown when a line starts with [P].")]
    [SerializeField] private string playerName = "You";
    [SerializeField] private string playerNameColor = "#4DA6FF";

    [TextArea(2, 4)]
    [SerializeField] private string[] dialogueLines;
    [SerializeField] private string[] finishedBuyingLines;

    [Header("Dialogue By Quest Progress")]
    [SerializeField] private ObjectiveDialogue[] objectiveDialogues;

    [Tooltip("Shown when this NPC needs an item and the player doesn't have it.")]
    [TextArea(2, 4)]
    [SerializeField] private string[] missingItemLines;

    [Tooltip("Shown after this NPC's quest is finished.")]
    [TextArea(2, 4)]
    [SerializeField] private string[] completedQuestLines;

    [Tooltip("Shown when the player talks to this NPC before the quest is available: either the NPC that starts it hasn't been talked to yet, or (on an NPC that starts a quest) the prerequisite quests aren't finished. Also shown when 'Unlock After Objective ID' isn't completed yet.")]
    [TextArea(2, 4)]
    [SerializeField] private string[] questNotStartedLines;

    [Tooltip("Shown when the player talks to this NPC again after already receiving her reward item.")]
    [TextArea(2, 4)]
    [SerializeField] private string[] alreadyReceivedLines;

    [Tooltip("Shown while this NPC's quest is active but no objective entry matches.")]
    [TextArea(2, 4)]
    [SerializeField] private string[] inProgressLines;

    [Tooltip("Shown whenever the player talks to this NPC again after the first conversation, if no quest-specific lines apply. Example: 'You can go to Rosa now.'")]
    [TextArea(2, 4)]
    [SerializeField] private string[] repeatLines;

    // True while ANY NPC dialogue is open. The player movement script
    // checks this to block movement until the dialogue is finished.
    public static bool IsInDialogue { get; private set; }
    // Lets other scripts (like CutsceneTrigger) lock the player and block NPC talking.
    public static void SetCutsceneLock(bool locked)
    {
        cutsceneActive = locked;
        IsInDialogue = locked;
    }

    public static void ResetDialogueState()
    {
        cutsceneActive = false;
        IsInDialogue = false;
    }

    // Any line that starts with this is spoken by the player.
    private const string PlayerPrefix = "[P]";

    private string[] currentLines;
    private int currentDialogueIndex;
    private bool dialogueActive;

    [Header("Quest Settings")]
    [SerializeField] private string questID;
    [SerializeField] private bool startsQuest;
    [SerializeField] private string objectiveID;
    [SerializeField] private string deliveryObjectiveID;

    [Header("Side Quest Settings (Optional)")]
    [Tooltip("Optional side quest started when interacting with this NPC during her main quest objective (temporarily pausing the Main Quest).")]
    [SerializeField] private string sideQuestID;

    [Tooltip("Objective ID in the side quest that completes when the player returns to this NPC.")]
    [SerializeField] private string sideQuestReturnObjectiveID;

    [Tooltip("Dialogue shown if the player talks to this NPC before finishing the side quest collection objective.")]
    [TextArea(2, 4)]
    [SerializeField] private string[] sideQuestInProgressLines;

    [Tooltip("Dialogue shown when the player returns to complete the side quest (and afterwards).")]
    [TextArea(2, 4)]
    [SerializeField] private string[] sideQuestCompletionLines;

    [Header("Second Side Quest Settings (Optional)")]
    [Tooltip("Optional second side quest unlocked after sideQuestID is completed (e.g. Joselina's Lamp and Bell Challenge in M4).")]
    [SerializeField] private string secondSideQuestID;

    [Tooltip("Objective ID in the second side quest that completes when the player returns to this NPC.")]
    [SerializeField] private string secondSideQuestReturnObjectiveID;

    [Tooltip("Dialogue shown if the player talks to this NPC before finishing the second side quest challenge.")]
    [TextArea(2, 4)]
    [SerializeField] private string[] secondSideQuestInProgressLines;

    [Tooltip("Dialogue shown when the player returns to complete the second side quest (e.g. 'Goodjob, Isay!').")]
    [TextArea(2, 4)]
    [SerializeField] private string[] secondSideQuestCompletionLines;

    [Tooltip("Optional controller handling CameraLamp transitions, lamp outlines, dialogue bell cues, and the 3-round challenge.")]
    [SerializeField] private LampBellChallengeController lampBellChallenge;

    [Tooltip("Abilities tutorial image (Assets/Prefabs/AbilitiesTip) shown after completing the second side quest dialogue.")]
    [SerializeField] private Texture2D abilitiesTipTexture;

    [Header("Dialogue Requirements")]
    [SerializeField] private bool requiresAlingElenaInteraction;
    [SerializeField] private string alingElenaObjectiveID;
    [SerializeField] private string requiredItemForDialogue;

    [Tooltip("Optional. This NPC's real conversation (and her objective) stays locked until this objective is completed. Until then she only says her 'Quest Not Started Lines'. Example: on Joselina, put talk_to_member1.")]
    [SerializeField] private string unlockAfterObjectiveID;

    [Header("Item Settings")]
    [SerializeField] private string rewardItemID;
    [SerializeField] private string requiredItemID;

    [Tooltip("Tick this to stop this NPC from showing Repeat Lines (or the first-conversation lines) once the delivery objective is done.")]
    [SerializeField] private bool noRepeatAfterDelivery;

    [Tooltip("Optional. A CHILD model (e.g. the knife on the ground) to hide once this NPC gives the reward item. Don't assign this NPC's own object.")]
    [SerializeField] private GameObject objectToHideOnReward;

    [Tooltip("Fires once, right after this NPC successfully receives the required item. Hook up GateController.Open here to open the gate.")]
    [SerializeField] private UnityEvent onRequiredItemReceived;

    [Header("Cutscene")]
    [Tooltip("Optional. Plays once, right after the FIRST conversation with this NPC finishes.")]
    [SerializeField] private CameraPanCutscene cutsceneAfterFirstTalk;

    [Header("Dialogue Cinematic")]
    [Tooltip("Optional. Loops the cinematic camera shots while the conversation continues. Starts when the line below is shown and stops when the dialogue ends.")]
    [SerializeField] private DialogueCinematic dialogueCinematic;

    [Tooltip("Index of the line (in Dialogue Lines) that starts the cinematic. Element 12 = 12.")]
    [SerializeField] private int cinematicStartLine = 12;

    private bool cinematicRunning;

    private bool cutscenePlayed;
    private bool playCutsceneAfterDialogue;
    private bool startSecondSideQuestAfterDialogue;
    private bool showAbilitiesTipAfterDialogue;

    // True while a cutscene is running, so nobody can start a dialogue.
    private static bool cutsceneActive;

    private bool hasGivenReward;
    private bool hasTalkedBefore;
    private Animator animator;

    private void Start()
    {
        animator = GetComponent<Animator>();
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (dialoguePanel != null)
            dialoguePanel.SetActive(false);
    }

    private void Update()
    {

        if (player == null)
            return;

        // No talking while a cutscene is playing.
        if (cutsceneActive)
            return;

        float distance = Vector3.Distance(
            player.position,
            transform.position
        );

        if (distance > interactionRange)
        {
            if (dialogueActive)
                EndDialogue();

            return;
        }

        if (MapVideoController.IsVideoPlaying || M1DisclaimerUI.IsDisclaimerOpen || PlayerStatsHUD.IsTooltipOpen)
            return;

        if (Input.GetKeyDown(interactionKey))
        {
            // Ignore E presses that come too soon after the last one,
            // so the player can't mash through the whole conversation.
            // (unscaledTime keeps working even if the game is paused.)
            if (Time.unscaledTime < nextAdvanceTime)
                return;

            nextAdvanceTime = Time.unscaledTime + advanceCooldown;

            // E advances the dialogue instead of repeating
            // the quest interaction.
            if (dialogueActive)
            {
                NextDialogue();
                return;
            }

            FacePlayer();

            // Pick the lines BEFORE Interact(), because Interact()
            // can advance the quest and change the active objective.
            string[] linesToShow = ChooseLines();

            // "Not available yet" lines don't count as the first real
            // conversation, so the normal lines still play later.
            bool isBlockedDialogue = linesToShow == questNotStartedLines;

            // Run your existing quest and inventory logic.
            Interact();

            // Show the dialogue for this NPC.
            StartDialogue(linesToShow, !isBlockedDialogue);
        }
    }

    private void FacePlayer()
    {
        if (animator != null)
            animator.SetTrigger("Talk");

        // Objects like gates must not turn toward the player.
        if (!facePlayerOnInteract)
            return;

        Vector3 direction = player.position - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude > 0.001f)
        {
            transform.rotation = Quaternion.LookRotation(direction);
        }
    }

    // Decides which lines to show based on quest progress.
    private string[] ChooseLines()
    {
        QuestManager manager = QuestManager.Instance;

        // No quest on this NPC (or no manager): always the default lines.
        if (manager == null || (string.IsNullOrWhiteSpace(questID) && string.IsNullOrWhiteSpace(sideQuestID)))
            return GetDefaultOrRepeatLines();

        // Optional associated side quest handling (e.g. Joselina's Mushroom Quest & Lamp/Bell Quest in M4).
        if (!string.IsNullOrWhiteSpace(secondSideQuestID))
        {
            QuestData activeForSecond = manager.ActiveQuest;

            if (activeForSecond != null &&
                activeForSecond.questID == secondSideQuestID &&
                activeForSecond.objectives != null &&
                manager.CurrentObjectiveIndex < activeForSecond.objectives.Length)
            {
                string activeSecondObj =
                    activeForSecond.objectives[manager.CurrentObjectiveIndex].objectiveID;

                if (!string.IsNullOrWhiteSpace(secondSideQuestReturnObjectiveID) &&
                    activeSecondObj == secondSideQuestReturnObjectiveID &&
                    secondSideQuestCompletionLines != null && secondSideQuestCompletionLines.Length > 0)
                {
                    return secondSideQuestCompletionLines;
                }

                if (secondSideQuestInProgressLines != null && secondSideQuestInProgressLines.Length > 0)
                    return secondSideQuestInProgressLines;
            }
        }

        if (!string.IsNullOrWhiteSpace(sideQuestID))
        {
            QuestData active = manager.ActiveQuest;

            if (active != null &&
                active.questID == sideQuestID &&
                active.objectives != null &&
                manager.CurrentObjectiveIndex < active.objectives.Length)
            {
                string activeSideObjective =
                    active.objectives[manager.CurrentObjectiveIndex].objectiveID;

                if (!string.IsNullOrWhiteSpace(sideQuestReturnObjectiveID) &&
                    activeSideObjective == sideQuestReturnObjectiveID &&
                    sideQuestCompletionLines != null && sideQuestCompletionLines.Length > 0)
                {
                    return sideQuestCompletionLines;
                }

                if (sideQuestInProgressLines != null && sideQuestInProgressLines.Length > 0)
                    return sideQuestInProgressLines;
            }

            if (manager.IsQuestCompleted(sideQuestID))
            {
                // If a second side quest follows and has not been completed or started yet,
                // present sideQuestCompletionLines to introduce and start the second side quest.
                if (!string.IsNullOrWhiteSpace(secondSideQuestID))
                {
                    if (!manager.IsQuestCompleted(secondSideQuestID) &&
                        (active == null || active.questID != secondSideQuestID) &&
                        sideQuestCompletionLines != null && sideQuestCompletionLines.Length > 0)
                    {
                        return sideQuestCompletionLines;
                    }
                }
                else if (sideQuestCompletionLines != null && sideQuestCompletionLines.Length > 0)
                {
                    return sideQuestCompletionLines;
                }
            }
        }

        // The quest is already finished.
        if (manager.IsQuestCompleted(questID) &&
            completedQuestLines != null && completedQuestLines.Length > 0)
            return completedQuestLines;

        QuestData quest = manager.ActiveQuest;

        // This NPC starts a quest, but the quests before it aren't finished.
        if (startsQuest &&
            !manager.IsQuestCompleted(questID) &&
            !(quest != null && quest.questID == questID) &&
            !manager.ArePrerequisitesMet(questID) &&
            questNotStartedLines != null && questNotStartedLines.Length > 0)
            return questNotStartedLines;

        // The quest hasn't started yet (player skipped the NPC that starts it).
        if (!startsQuest &&
            !manager.IsQuestCompleted(questID) &&
            (quest == null || quest.questID != questID) &&
            questNotStartedLines != null && questNotStartedLines.Length > 0)
            return questNotStartedLines;

        // The quest is in progress.
        if (quest != null &&
            quest.questID == questID &&
            manager.CurrentObjectiveIndex < quest.objectives.Length)
        {
            // This NPC is still locked behind an earlier objective
            // (e.g. Joselina before the player has talked to Ricardo).
            // Show the "not available yet" lines instead of her real conversation.
            if (IsLockedByObjective(manager))
            {
                if (questNotStartedLines != null && questNotStartedLines.Length > 0)
                    return questNotStartedLines;

                if (inProgressLines != null && inProgressLines.Length > 0)
                    return inProgressLines;

                return null;
            }

            string currentObjective =
                quest.objectives[manager.CurrentObjectiveIndex].objectiveID;

            // "Do you have it or not?" check.
            if (currentObjective == deliveryObjectiveID &&
                !string.IsNullOrWhiteSpace(requiredItemID) &&
                missingItemLines != null && missingItemLines.Length > 0)
            {
                InventoryManager inventory = InventoryManager.Instance;

                if (inventory != null && !inventory.HasItem(requiredItemID))
                    return missingItemLines;
            }

            // Already gave the reward item: use the "already received" lines.
            if (!string.IsNullOrWhiteSpace(rewardItemID) &&
                alreadyReceivedLines != null && alreadyReceivedLines.Length > 0)
            {
                InventoryManager inv = InventoryManager.Instance;

                if (hasGivenReward || (inv != null && inv.HasItem(rewardItemID)))
                    return alreadyReceivedLines;
            }

            // Lines written for the current objective.
            if (objectiveDialogues != null)
            {
                foreach (ObjectiveDialogue entry in objectiveDialogues)
                {
                    if (entry != null &&
                        entry.lines != null && entry.lines.Length > 0 &&
                        entry.objectiveID == currentObjective)
                        return entry.lines;
                }
            }

            // Quest is active but no entry matched this objective.
            if (inProgressLines != null && inProgressLines.Length > 0)
                return inProgressLines;

            // If this NPC's second side quest was completed and the resumed Main Quest is active
            // without a dedicated objective line for this NPC, keep her completion line ("Goodjob, Isay!").
            if (!string.IsNullOrWhiteSpace(secondSideQuestID) &&
                manager.IsQuestCompleted(secondSideQuestID) &&
                secondSideQuestCompletionLines != null && secondSideQuestCompletionLines.Length > 0)
            {
                return secondSideQuestCompletionLines;
            }
        }

        // Nothing special applies, so use the default (or repeat) lines.
        return GetDefaultOrRepeatLines();
    }

    // First conversation: the normal lines. Every conversation after
    // that: the repeat lines (if any were written in the Inspector).
    private string[] GetDefaultOrRepeatLines()
    {
        // After the delivery objective is done, this NPC has nothing
        // more to say unless a specific line matches (no repeat lines).
        if (noRepeatAfterDelivery && HasPassedDeliveryObjective())
            return null;

        if (hasTalkedBefore && repeatLines != null && repeatLines.Length > 0)
            return repeatLines;

        return dialogueLines;
    }

    // True once the quest has moved past this NPC's delivery objective,
    // or the whole quest is finished.
    private bool HasPassedDeliveryObjective()
    {
        QuestManager manager = QuestManager.Instance;

        if (manager == null ||
            string.IsNullOrWhiteSpace(questID) ||
            string.IsNullOrWhiteSpace(deliveryObjectiveID))
            return false;

        if (manager.IsQuestCompleted(questID))
            return true;

        QuestData quest = manager.ActiveQuest;

        if (quest == null || quest.questID != questID)
            return false;

        for (int i = 0; i < quest.objectives.Length; i++)
        {
            if (quest.objectives[i].objectiveID == deliveryObjectiveID)
                return manager.CurrentObjectiveIndex > i;
        }

        return false;
    }

    // True while this NPC is locked behind "Unlock After Objective ID"
    // and that objective hasn't been completed yet.
    private bool IsLockedByObjective(QuestManager manager)
    {
        if (string.IsNullOrWhiteSpace(unlockAfterObjectiveID))
            return false;

        if (manager == null)
            return false;

        return !HasCompletedObjective(manager, unlockAfterObjectiveID);
    }

    // True if the whole quest is finished, or the quest has moved
    // past the objective with this ID.
    private bool HasCompletedObjective(QuestManager manager, string id)
    {
        if (manager.IsQuestCompleted(questID))
            return true;

        QuestData quest = manager.ActiveQuest;

        if (quest == null || quest.questID != questID)
            return false;

        for (int i = 0; i < quest.objectives.Length; i++)
        {
            if (quest.objectives[i].objectiveID == id)
                return manager.CurrentObjectiveIndex > i;
        }

        return false;
    }

    private void StartDialogue(string[] lines, bool countsAsConversation = true)
    {
        if (requiresAlingElenaInteraction) //requiresAlingElenaInteraction
        {
            QuestManager manager = QuestManager.Instance;

            if (manager == null || manager.ActiveQuest == null)
                return;
        }

        if (lines == null || lines.Length == 0)
            return;

        if (dialoguePanel == null || dialogueText == null)
        {
            Debug.LogWarning(
                npcName + ": Assign the dialogue UI in the Inspector."
            );
            return;
        }

        currentLines = lines;
        currentDialogueIndex = 0;
        dialogueActive = true;
        IsInDialogue = true;

        // The very first real conversation queues the cutscene. It
        // plays when the player finishes reading all the lines.
        if (countsAsConversation &&
            !hasTalkedBefore &&
            !cutscenePlayed &&
            cutsceneAfterFirstTalk != null)
            playCutsceneAfterDialogue = true;

        if (countsAsConversation)
            hasTalkedBefore = true;

        dialoguePanel.SetActive(true);

        ShowCurrentDialogue();
    }

    private void NextDialogue()
    {
        currentDialogueIndex++;

        if (currentLines == null ||
            currentDialogueIndex >= currentLines.Length)
        {
            EndDialogue(completedAllLines: true);
            TryPlayCutscene();
            return;
        }

        ShowCurrentDialogue();
    }

    // Shows the current line. A line that starts with [P] is spoken
    // by the player; every other line is spoken by this NPC.
    private void ShowCurrentDialogue()
    {
        string line = currentLines[currentDialogueIndex].TrimStart();

        bool isPlayerLine = line.StartsWith(
            PlayerPrefix,
            System.StringComparison.OrdinalIgnoreCase
        );

        if (isPlayerLine)
        {
            line = line.Substring(PlayerPrefix.Length).TrimStart();

            dialogueText.text =
                "<color=" + playerNameColor + ">" + playerName + ":</color>\n" + line;
        }
        else
        {
            dialogueText.text = npcName + ":\n" + line;
        }

        TryStartCinematic();
        TryHandleSideQuestCompletionDialogueHooks();
    }

    private void TryHandleSideQuestCompletionDialogueHooks()
    {
        if (currentLines != sideQuestCompletionLines)
            return;

        LampBellChallengeController controller = ResolveLampBellController();
        if (controller != null)
        {
            controller.HandleDialogueLineShown(currentDialogueIndex);
        }
    }

    private LampBellChallengeController ResolveLampBellController()
    {
        if (lampBellChallenge != null)
            return lampBellChallenge;

        if (!string.IsNullOrWhiteSpace(secondSideQuestID))
            lampBellChallenge = LampBellChallengeController.Instance;

        return lampBellChallenge;
    }

    // Starts the looping cinematic when the trigger line is shown.
    // Only applies to the main Dialogue Lines, not repeat/quest lines.
    private void TryStartCinematic()
    {
        if (dialogueCinematic == null || cinematicRunning)
            return;

        if (currentLines != dialogueLines)
            return;

        if (currentDialogueIndex != cinematicStartLine)
            return;

        cinematicRunning = true;
        dialogueCinematic.Begin();
    }

    private void StopCinematic()
    {
        if (!cinematicRunning)
            return;

        cinematicRunning = false;

        if (dialogueCinematic != null && dialogueCinematic.isActiveAndEnabled)
            dialogueCinematic.End();
    }

    private void OnDisable()
    {
        // Safety: never leave the player frozen if this NPC is
        // disabled or the scene changes mid-dialogue.
        if (dialogueActive)
        {
            dialogueActive = false;
            IsInDialogue = false;
        }

        startSecondSideQuestAfterDialogue = false;
        showAbilitiesTipAfterDialogue = false;
        LampBellChallengeController controller = ResolveLampBellController();
        if (controller != null)
            controller.HandleDialogueEnded(startChallengeNow: false);

        StopCinematic();
    }

    private void TryPlayCutscene()
    {
        if (!playCutsceneAfterDialogue || cutsceneAfterFirstTalk == null)
            return;

        playCutsceneAfterDialogue = false;
        cutscenePlayed = true;

        cutsceneActive = true;
        IsInDialogue = true; // keeps the player from moving

        cutsceneAfterFirstTalk.Play(OnCutsceneFinished);
    }

    private void OnCutsceneFinished()
    {
        cutsceneActive = false;
        IsInDialogue = false;
    }

    private void EndDialogue(bool completedAllLines = false)
    {
        bool wasShowingSideQuestCompletion = currentLines == sideQuestCompletionLines;
        bool shouldStartSecondQuest = completedAllLines && startSecondSideQuestAfterDialogue;
        bool shouldShowAbilitiesTip = showAbilitiesTipAfterDialogue;
        startSecondSideQuestAfterDialogue = false;
        showAbilitiesTipAfterDialogue = false;

        dialogueActive = false;
        IsInDialogue = false;

        // Stop the cinematic first so the camera is back on the player
        // before any after-dialogue cutscene starts.
        StopCinematic();

        if (dialoguePanel != null)
            dialoguePanel.SetActive(false);

        if (shouldStartSecondQuest && !string.IsNullOrWhiteSpace(secondSideQuestID))
        {
            QuestManager manager = QuestManager.Instance;
            if (manager != null && !manager.IsQuestCompleted(secondSideQuestID))
            {
                if (manager.ActiveQuest == null || manager.ActiveQuest.questID != secondSideQuestID)
                {
                    bool started = manager.StartQuest(secondSideQuestID);
                    Debug.Log($"{npcName}: StartQuest('{secondSideQuestID}') -> {started}");
                }
            }
        }

        if (wasShowingSideQuestCompletion || shouldStartSecondQuest)
        {
            LampBellChallengeController controller = ResolveLampBellController();
            if (controller != null)
            {
                controller.HandleDialogueEnded(startChallengeNow: shouldStartSecondQuest);
            }
        }

        if (shouldShowAbilitiesTip)
        {
            AbilitiesTipUI.Show(abilitiesTipTexture);
        }
    }

    // True if the active quest's current objective has this ID.
    private bool IsCurrentObjective(QuestManager manager, string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        QuestData quest = manager.ActiveQuest;

        if (quest == null ||
            manager.CurrentObjectiveIndex >= quest.objectives.Length)
            return false;

        return quest.objectives[manager.CurrentObjectiveIndex].objectiveID == id;
    }

    private void Interact()
    {
        QuestManager manager = QuestManager.Instance;

        if (manager == null)
        {
            Debug.LogWarning("QuestManager was not found.");
            return;
        }

        // Handle active second side quest (e.g. returning to Joselina after completing 3/3 bell rounds).
        if (!string.IsNullOrWhiteSpace(secondSideQuestID) &&
            manager.ActiveQuest != null &&
            manager.ActiveQuest.questID == secondSideQuestID)
        {
            if (!string.IsNullOrWhiteSpace(secondSideQuestReturnObjectiveID) &&
                IsCurrentObjective(manager, secondSideQuestReturnObjectiveID))
            {
                manager.SetHoldPausedMainQuest(false);
                if (manager.CompleteCurrentObjective(secondSideQuestReturnObjectiveID))
                {
                    Debug.Log($"{npcName}: Second side quest '{secondSideQuestID}' completed.");
                    if (string.Equals(secondSideQuestID, EcholocationAbilityController.UnlockQuestID, System.StringComparison.OrdinalIgnoreCase))
                    {
                        showAbilitiesTipAfterDialogue = true;
                    }
                }
            }

            return;
        }

        // Handle active associated side quest (e.g. returning to Joselina after collecting all 7 mushrooms).
        if (!string.IsNullOrWhiteSpace(sideQuestID) &&
            manager.ActiveQuest != null &&
            manager.ActiveQuest.questID == sideQuestID)
        {
            if (!string.IsNullOrWhiteSpace(sideQuestReturnObjectiveID) &&
                IsCurrentObjective(manager, sideQuestReturnObjectiveID))
            {
                bool hasNextSideQuest = !string.IsNullOrWhiteSpace(secondSideQuestID) &&
                                        !manager.IsQuestCompleted(secondSideQuestID);

                if (hasNextSideQuest)
                    manager.SetHoldPausedMainQuest(true);

                if (manager.CompleteCurrentObjective(sideQuestReturnObjectiveID))
                {
                    Debug.Log($"{npcName}: Side quest '{sideQuestID}' completed.");
                    if (hasNextSideQuest)
                        startSecondSideQuestAfterDialogue = true;
                }
                else if (hasNextSideQuest)
                {
                    manager.SetHoldPausedMainQuest(false);
                }
            }

            return;
        }

        // If the first side quest is already completed and the second side quest hasn't started yet,
        // qustCompleue the second side quest to begin right after sideQueetionLines finishes.
        if (!string.IsNullOrWhiteSpace(sideQuestID) &&
            manager.IsQuestCompleted(sideQuestID) &&
            !string.IsNullOrWhiteSpace(secondSideQuestID) &&
            !manager.IsQuestCompleted(secondSideQuestID) &&
            (manager.ActiveQuest == null || manager.ActiveQuest.questID != secondSideQuestID))
        {
            startSecondSideQuestAfterDialogue = true;
            return;
        }

        // CASE 1: Start a new quest.
        if (startsQuest && manager.ActiveQuest == null)
        {
            if (!manager.StartQuest(questID))
                return;

            Debug.Log($"{npcName}: A new quest has started!");

            if (!string.IsNullOrWhiteSpace(objectiveID))
                manager.CompleteCurrentObjective(objectiveID);

            return;
        }

        // Verify the active quest.
        if (manager.ActiveQuest == null ||
            manager.ActiveQuest.questID != questID)
        {
            Debug.Log(
                $"{npcName}: I have nothing for you right now. " +
                $"(my questID = '{questID}', active quest = " +
                $"'{(manager.ActiveQuest != null ? manager.ActiveQuest.questID : "none")}')"
            );
            return;
        }

        // Locked behind an earlier objective: talking to this NPC
        // must not advance the quest, give items, or take items yet.
        if (IsLockedByObjective(manager))
        {
            Debug.Log(
                $"{npcName}: Locked until '{unlockAfterObjectiveID}' is completed."
            );
            return;
        }

        // CASE 2: Give an item to the player.
        if (!string.IsNullOrWhiteSpace(rewardItemID))
        {
            InventoryManager inventory = InventoryManager.Instance;

            if (inventory == null)
            {
                Debug.LogWarning("InventoryManager was not found.");
                return;
            }

            if (hasGivenReward || inventory.HasItem(rewardItemID))
            {
                Debug.Log($"{npcName}: You already have that item.");
                return;
            }

            // The inventory only holds one item. If something else is
            // still in it, don't complete the objective for nothing.
            if (inventory.HasItemInInventory)
            {
                Debug.LogWarning(
                    $"{npcName}: Can't give {rewardItemID}. " +
                    $"The inventory is occupied by {inventory.CurrentItemID}."
                );
                return;
            }

            if (manager.CompleteCurrentObjective(objectiveID))
            {
                inventory.AddItem(rewardItemID);
                hasGivenReward = true;

                // Hide the model lying in the world (e.g. the knife).
                if (objectToHideOnReward != null)
                    objectToHideOnReward.SetActive(false);

                Debug.Log($"{npcName}: Here is the {rewardItemID}!");
            }

            return;
        }

        // CASE 3: Receive a required item.
        // Only applies at the delivery step, so the NPC can still be
        // talked to normally (CASE 4) before that.
        if (!string.IsNullOrWhiteSpace(requiredItemID) &&
            IsCurrentObjective(manager, deliveryObjectiveID))
        {
            InventoryManager inventory = InventoryManager.Instance;

            if (inventory == null)
            {
                Debug.LogWarning("InventoryManager was not found.");
                return;
            }

            if (!inventory.HasItem(requiredItemID))
            {
                Debug.Log(
                    $"{npcName}: You need to bring me {requiredItemID}."
                );
                return;
            }

            if (manager.CompleteCurrentObjective(deliveryObjectiveID))
            {
                inventory.RemoveItem(requiredItemID);

                Debug.Log(
                    $"{npcName}: Thank you for the {requiredItemID}!"
                );

                // Let other objects react (e.g. open the gate).
                onRequiredItemReceived?.Invoke();
            }

            return;
        }

        // CASE 4: Complete a normal interaction objective.
        if (!string.IsNullOrWhiteSpace(objectiveID))
        {
            if (manager.CompleteCurrentObjective(objectiveID))
            {
                Debug.Log($"{npcName}: Interaction completed.");

                if (!string.IsNullOrWhiteSpace(sideQuestID) &&
                    !manager.IsQuestCompleted(sideQuestID))
                {
                    manager.StartQuest(sideQuestID);
                }
            }

            return;
        }

        Debug.Log($"{npcName}: Hello!");
    }
}