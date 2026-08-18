using UnityEngine;
using TMPro;

/// <summary>
/// Owns all TextMeshPro UI references.
/// Subscribes to AgentEvents and updates display.
/// Contains zero gameplay logic.
/// </summary>
public class TrainingUIManager : MonoBehaviour
{
    // ─────────────────────────────────────────────────────────────
    //  Inspector
    // ─────────────────────────────────────────────────────────────
    [Header("UI Text References")]
    [SerializeField] private TextMeshProUGUI episodeText;
    [SerializeField] private TextMeshProUGUI stepText;
    [SerializeField] private TextMeshProUGUI rewardText;
    [SerializeField] private TextMeshProUGUI statusText;

    [Header("Status Label Config")]
    [SerializeField] private string winLabel      = "✓ WIN";
    [SerializeField] private string timeoutLabel  = "✗ TIMEOUT";
    [SerializeField] private float  statusDisplayDuration = 1.5f;

    [Header("Agent Monitored")]
    [SerializeField] private DodgeAgent targetAgent;

    // ─────────────────────────────────────────────────────────────
    //  Private state
    // ─────────────────────────────────────────────────────────────
    private float statusClearTime = 0f;

    private bool isSubscribed = false;

    void Awake()
    {
        if (targetAgent == null)
        {
            FindTargetAgent();
        }
    }

    void FindTargetAgent()
    {
        // 1. Try to find in the same parent (environment/arena root)
        targetAgent = GetComponentInParent<DodgeAgent>();
        if (targetAgent != null)
        {
            Debug.Log($"[TrainingUIManager] Bound to parent-hierarchy agent: {targetAgent.gameObject.name} in environment: {targetAgent.transform.parent?.name ?? "unknown"}");
            return;
        }

        // 2. Try to find in children
        targetAgent = GetComponentInChildren<DodgeAgent>();
        if (targetAgent != null)
        {
            Debug.Log($"[TrainingUIManager] Bound to child-hierarchy agent: {targetAgent.gameObject.name} in environment: {targetAgent.transform.parent?.name ?? "unknown"}");
            return;
        }

        // 3. Try sibling components
        if (transform.parent != null)
        {
            targetAgent = transform.parent.GetComponentInChildren<DodgeAgent>();
            if (targetAgent != null)
            {
                Debug.Log($"[TrainingUIManager] Bound to sibling agent: {targetAgent.gameObject.name} in environment: {targetAgent.transform.parent?.name ?? "unknown"}");
                return;
            }
        }

        // Fallback: search scene
        DodgeAgent[] agents = FindObjectsByType<DodgeAgent>();
        foreach (var agent in agents)
        {
            if (agent.isDebugAgent)
            {
                targetAgent = agent;
                Debug.Log($"[TrainingUIManager] Bound to fallback debug agent: {targetAgent.gameObject.name} in environment: {targetAgent.transform.parent?.name ?? "unknown"}");
                return;
            }
        }
        if (agents.Length > 0)
        {
            targetAgent = agents[0];
            Debug.Log($"[TrainingUIManager] Defaulting to first found scene agent: {targetAgent.gameObject.name} in environment: {targetAgent.transform.parent?.name ?? "unknown"}");
        }
        else
        {
            Debug.LogWarning("[TrainingUIManager] No DodgeAgent found in the scene.");
        }
    }

    // ─────────────────────────────────────────────────────────────
    //  Lifecycle — subscribe / unsubscribe in OnEnable / OnDisable
    //  to avoid ghost subscriptions if the object is disabled.
    // ─────────────────────────────────────────────────────────────
    void OnEnable()
    {
        Subscribe();
    }

    void OnDisable()
    {
        Unsubscribe();
    }

    void Subscribe()
    {
        if (targetAgent != null && !isSubscribed)
        {
            targetAgent.OnEpisodeStarted += HandleEpisodeStarted;
            targetAgent.OnStepUpdated    += HandleStepUpdated;
            targetAgent.OnRewardChanged  += HandleRewardChanged;
            targetAgent.OnEpisodeEnded   += HandleEpisodeEnded;
            isSubscribed = true;
        }
    }

    void Unsubscribe()
    {
        if (targetAgent != null && isSubscribed)
        {
            targetAgent.OnEpisodeStarted -= HandleEpisodeStarted;
            targetAgent.OnStepUpdated    -= HandleStepUpdated;
            targetAgent.OnRewardChanged  -= HandleRewardChanged;
            targetAgent.OnEpisodeEnded   -= HandleEpisodeEnded;
            isSubscribed = false;
        }
    }

    void Update()
    {
        // Auto-clear status text after its display duration
        if (statusText != null && statusClearTime > 0f && Time.time >= statusClearTime)
        {
            statusText.text = string.Empty;
            statusClearTime = 0f;
        }
    }

    // ─────────────────────────────────────────────────────────────
    //  Event handlers
    // ─────────────────────────────────────────────────────────────
    void HandleEpisodeStarted(int episode)
    {
        string envName = targetAgent != null && targetAgent.transform.parent != null ? targetAgent.transform.parent.name : "unknown";
        float cumReward = targetAgent != null ? targetAgent.CumulativeReward : 0f;
        Debug.Log($"[UI UPDATE] Env: {envName} | Agent: {targetAgent?.name} | Episode started: {episode} | CumReward: {cumReward:F2}");
        SetText(episodeText, $"EP: {episode}");
        SetText(stepText,    "Step: 0");
        SetText(rewardText,  $"Reward: 0.00");
        SetText(statusText,  string.Empty);
        statusClearTime = 0f;
    }

    void HandleStepUpdated(int step)
    {
        string envName = targetAgent != null && targetAgent.transform.parent != null ? targetAgent.transform.parent.name : "unknown";
        Debug.Log($"[UI UPDATE] Env: {envName} | Agent: {targetAgent?.name} | Step updated: {step}");
        SetText(stepText, $"Step: {step}");
    }

    void HandleRewardChanged(float reward, float cumReward)
    {
        string envName = targetAgent != null && targetAgent.transform.parent != null ? targetAgent.transform.parent.name : "unknown";
        Debug.Log($"[UI UPDATE] Env: {envName} | Agent: {targetAgent?.name} | Reward changed: {reward:F2} (Cum: {cumReward:F2})");
        SetText(rewardText, $"Reward: {reward:F2} (Cum: {cumReward:F2})");
    }

    void HandleEpisodeEnded(bool win)
    {
        string envName = targetAgent != null && targetAgent.transform.parent != null ? targetAgent.transform.parent.name : "unknown";
        Debug.Log($"[UI UPDATE] Env: {envName} | Agent: {targetAgent?.name} | Episode ended: Win={win}");
        SetText(statusText, win ? winLabel : timeoutLabel);
        statusClearTime = Time.time + statusDisplayDuration;
    }

    // ─────────────────────────────────────────────────────────────
    //  Helpers
    // ─────────────────────────────────────────────────────────────
    static void SetText(TextMeshProUGUI label, string value)
    {
        if (label != null) label.text = value;
    }
}
