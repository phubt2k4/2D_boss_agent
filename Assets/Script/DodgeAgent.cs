using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine.InputSystem;

/// <summary>
/// ML-Agents agent responsible for learning to reach the player target
/// while dodging bullets. Contains zero UI logic — all display is
/// delegated through AgentEvents → TrainingUIManager.
/// </summary>
[RequireComponent(typeof(DecisionRequester))]
public class DodgeAgent : Agent
{
    // ─────────────────────────────────────────────────────────────
    //  Inspector
    // ─────────────────────────────────────────────────────────────
    [Header("Movement")]
    public float moveSpeed = 5f;

    [Header("Environment References")]
    public Transform          playerTarget;
    public EnvironmentManager envManager;

    [Header("Reward Config")]
    [Tooltip("Terminal reward for touching the player. Must dominate all other signals.")]
    public float winReward = 5.0f;

    [Tooltip("Penalty applied when episode times out without reaching the target.")]
    public float timeoutPenalty = -1.0f;

    [Tooltip("Penalty per bullet hit. Meaningful but never catastrophic.")]
    public float bulletHitPenalty = -0.3f;

    [Tooltip("Scale applied to per-step approach progress (prevDist − currDist).")]
    public float progressRewardScale = 0.15f;

    [Tooltip("Scale applied to per-step retreat penalty (currDist − prevDist).")]
    public float retreatPenaltyScale = 0.10f;

    [Tooltip("Per-step penalty when nearly idle. Prevents standing still.")]
    public float idlePenaltyPerStep = -0.001f;

    [Header("Arena Bounds (for wall-proximity penalty)")]
    public float arenaHalfX    = 14f;
    public float arenaHalfY    =  9f;
    public float wallBuffer    =  1.5f;
    public float wallZonePenalty = -0.03f;

    [Header("UI & Debug Config")]
    [Tooltip("If true, this agent will report to the Training UI Manager.")]
    public bool isDebugAgent = false;

    // Instance events for local environment statistics
    public event System.Action<int> OnEpisodeStarted;
    public event System.Action<int> OnStepUpdated;
    public event System.Action<float, float> OnRewardChanged; // episodeReward, cumulativeReward
    public event System.Action<bool> OnEpisodeEnded;

    public float CumulativeReward => cumulativeReward;

    // ─────────────────────────────────────────────────────────────
    //  Private state  (gameplay only — no UI state here)
    // ─────────────────────────────────────────────────────────────
    private Rigidbody2D rb;
    private int         localEpisodeCount   = 0;
    private float       localEpisodeReward  = 0f;
    private float       cumulativeReward    = 0f;
    private int         localStepCount      = 0;
    private float       previousDistance;
    private bool        reachedTarget   = false;
    // Set true when a terminal UI snapshot has already been emitted this step
    // so the throttle block does not double-fire on the same decision.
    private bool        uiTerminalFiredThisStep = false;

    // UI is throttled: raise step event every N decisions
    private const int UIStepInterval = 5;

    // ─────────────────────────────────────────────────────────────
    //  Lifecycle
    // ─────────────────────────────────────────────────────────────
    protected override void Awake()
    {
        base.Awake();
        rb = GetComponent<Rigidbody2D>();
        if (rb == null)
            Debug.LogError("[DodgeAgent] Rigidbody2D missing on " + gameObject.name);

        var dr = GetComponent<DecisionRequester>();
        if (dr == null)
        {
            dr = gameObject.AddComponent<DecisionRequester>();
            dr.DecisionPeriod = 5;
        }
    }

    public override void Initialize()
    {
        rb = rb != null ? rb : GetComponent<Rigidbody2D>();
        if (rb           == null) throw new System.NullReferenceException("Rigidbody2D missing!");
        if (playerTarget == null) throw new System.NullReferenceException("playerTarget not assigned!");
        if (envManager   == null) throw new System.NullReferenceException("envManager not assigned!");

        if (!playerTarget.CompareTag("Player"))
        {
            playerTarget.tag = "Player";
            Debug.Log("[DodgeAgent] Auto-tagged playerTarget as 'Player'.");
        }
    }

    // ─────────────────────────────────────────────────────────────
    //  Episode
    // ─────────────────────────────────────────────────────────────
    public override void OnEpisodeBegin()
    {
        localEpisodeCount++;
        localEpisodeReward = 0f;
        localStepCount = 0;
        reachedTarget = false;
        uiTerminalFiredThisStep = false;

        rb.linearVelocity  = Vector2.zero;
        rb.angularVelocity = 0f;

        envManager?.ResetEnvironment();

        // Sample actual post-reset distance so first-step progress delta is accurate
        previousDistance = playerTarget != null
            ? Vector2.Distance(transform.position, playerTarget.position)
            : 20f;

        OnEpisodeStarted?.Invoke(localEpisodeCount);
    }

    // ─────────────────────────────────────────────────────────────
    //  Observations  (Space Size = 18)
    // ─────────────────────────────────────────────────────────────
    public override void CollectObservations(VectorSensor sensor)
    {
        Vector2 agentPos = transform.position;
        Vector2 agentVel = rb != null ? rb.linearVelocity : Vector2.zero;

        if (playerTarget == null)
        {
            for (int i = 0; i < 18; i++) sensor.AddObservation(0f);
            return;
        }

        Vector2 playerPos = playerTarget.position;
        Rigidbody2D playerRb = playerTarget.GetComponent<Rigidbody2D>();
        Vector2 playerVel    = playerRb != null ? playerRb.linearVelocity : Vector2.zero;

        float   dist     = Vector2.Distance(agentPos, playerPos);
        Vector2 toPlayer = dist > 0f ? (playerPos - agentPos) / dist : Vector2.zero;

        sensor.AddObservation(toPlayer);                                  // 2
        sensor.AddObservation(agentPos);                                  // 2
        sensor.AddObservation(agentVel);                                  // 2
        sensor.AddObservation(playerPos);                                 // 2
        sensor.AddObservation(playerVel);                                 // 2
        sensor.AddObservation(dist / (arenaHalfX * 2f));                  // 1 — normalised
        sensor.AddObservation(transform.eulerAngles.z * Mathf.Deg2Rad);  // 1
        for (int i = 0; i < 6; i++) sensor.AddObservation(0f);           // 6 — buffer
        // Total: 18
    }

    // ─────────────────────────────────────────────────────────────
    //  Action + per-step rewards
    // ─────────────────────────────────────────────────────────────
    public override void OnActionReceived(ActionBuffers actions)
    {
        float moveX = actions.ContinuousActions[0];
        float moveY = actions.ContinuousActions[1];
        rb.linearVelocity = new Vector2(moveX, moveY) * moveSpeed;

        float stepReward = 0f;

        // 1. Potential-based progress shaping toward target
        if (playerTarget != null)
        {
            float currentDistance = Vector2.Distance(transform.position, playerTarget.position);
            float delta           = previousDistance - currentDistance; // positive = closer

            stepReward += delta > 0f
                ? delta * progressRewardScale
                : delta * retreatPenaltyScale; // delta is negative here

            previousDistance = currentDistance;
        }

        // 2. Idle discouragement
        if (new Vector2(moveX, moveY).magnitude < 0.05f)
            stepReward += idlePenaltyPerStep;

        // 3. Wall-proximity penalty
        Vector3 localPos = transform.localPosition;
        if (Mathf.Abs(localPos.x) > arenaHalfX - wallBuffer ||
            Mathf.Abs(localPos.y) > arenaHalfY - wallBuffer)
        {
            stepReward += wallZonePenalty;
        }

        localStepCount++;

        AddReward(stepReward);
        localEpisodeReward += stepReward;
        cumulativeReward += stepReward;

        uiTerminalFiredThisStep = false;

        // 4. Timeout penalty — injected one step before ML-Agents ends the episode
        if (!reachedTarget && MaxStep > 0 && StepCount >= MaxStep - 1)
        {
            AddReward(timeoutPenalty);
            localEpisodeReward += timeoutPenalty;
            cumulativeReward += timeoutPenalty;
            // Emit a single clean terminal snapshot; suppress throttle for this step.
            OnStepUpdated?.Invoke(localStepCount);
            OnRewardChanged?.Invoke(localEpisodeReward, cumulativeReward);
            OnEpisodeEnded?.Invoke(false);
            uiTerminalFiredThisStep = true;
        }

        // 5. Throttled UI events — skip if terminal snapshot already emitted this step
        if (!uiTerminalFiredThisStep && localStepCount % UIStepInterval == 0)
        {
            OnStepUpdated?.Invoke(localStepCount);
            OnRewardChanged?.Invoke(localEpisodeReward, cumulativeReward);
        }
    }

    // ─────────────────────────────────────────────────────────────
    //  External reward hooks
    // ─────────────────────────────────────────────────────────────

    /// <summary>Called by Bullet.cs on hit.</summary>
    public void ApplyBulletPenalty()
    {
        AddReward(bulletHitPenalty);
        localEpisodeReward += bulletHitPenalty;
        cumulativeReward += bulletHitPenalty;
        // No UI event here — the next throttled tick in OnActionReceived will
        // display the updated episodeReward without causing mid-step flicker.
    }

    // ─────────────────────────────────────────────────────────────
    //  Collision — win condition
    // ─────────────────────────────────────────────────────────────
    private void OnTriggerEnter2D(Collider2D collision)
    {
        if (reachedTarget || !collision.CompareTag("Player")) return;
        HandleWin();
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (reachedTarget || !collision.gameObject.CompareTag("Player")) return;
        HandleWin();
    }

    private void HandleWin()
    {
        reachedTarget  = true;
        localEpisodeReward += winReward;
        cumulativeReward += winReward;
        AddReward(winReward);
        // Emit a single clean terminal snapshot before ending the episode.
        OnStepUpdated?.Invoke(localStepCount);
        OnRewardChanged?.Invoke(localEpisodeReward, cumulativeReward);
        OnEpisodeEnded?.Invoke(true);
        uiTerminalFiredThisStep = true;
        EndEpisode();
    }

    // ─────────────────────────────────────────────────────────────
    //  Heuristic (keyboard / gamepad testing)
    // ─────────────────────────────────────────────────────────────
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var ca = actionsOut.ContinuousActions;
        ca[0] = 0f;
        ca[1] = 0f;

        if (Keyboard.current != null)
        {
            if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed)  ca[0] = -1f;
            if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) ca[0] =  1f;
            if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed)    ca[1] =  1f;
            if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed)  ca[1] = -1f;
        }

        if (Gamepad.current != null)
        {
            Vector2 stick = Gamepad.current.leftStick.ReadValue();
            if (stick.magnitude > 0.1f) { ca[0] = stick.x; ca[1] = stick.y; }
        }
    }
}