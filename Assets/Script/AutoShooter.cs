using UnityEngine;

/// <summary>
/// Evasive player target for ML-Agents training.
/// Uses Rigidbody2D velocity (physics-based) so wall colliders are respected.
/// State machine: Wander → Strafe → Flee → Evade
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
public class AutoShooter : MonoBehaviour
{
    // ─────────────────────────────────────────────────────────────
    //  Enums
    // ─────────────────────────────────────────────────────────────
    private enum MoveState { Wander, Strafe, Flee, Evade }

    // ─────────────────────────────────────────────────────────────
    //  Inspector
    // ─────────────────────────────────────────────────────────────
    [Header("Shooting")]
    public GameObject bulletPrefab;
    public float      bulletSpeed = 15f;
    public float      fireRate    = 0.15f;

    [Header("Target Reference")]
    public Transform targetBot;
    public bool      enableMovement = true;

    [Header("Movement Speeds")]
    [Tooltip("Speed during Wander state.")]
    public float wanderSpeed  = 4.0f;
    [Tooltip("Speed during Strafe (orbit) state.")]
    public float strafeSpeed  = 3.5f;
    [Tooltip("Speed during Flee state. Match or slightly exceed agent to force corner-cutting.")]
    public float fleeSpeed    = 5.0f;
    [Tooltip("Burst speed during Evade. Brief — expires after evadeDuration.")]
    public float evadeSpeed   = 6.5f;

    [Header("State Thresholds")]
    [Tooltip("Distance to trigger Evade burst.")]
    public float evadeDistance    = 3.5f;
    [Tooltip("Distance to switch from Wander/Strafe to Flee.")]
    public float fleeDistance     = 10f;
    [Tooltip("Preferred orbit radius during Strafe.")]
    public float strafeRadius     = 8f;
    [Tooltip("How long the Evade burst lasts (seconds).")]
    public float evadeDuration    = 0.4f;

    [Header("Evasion Tuning")]
    [Tooltip("Frequency (Hz) of perpendicular sine-wave sidestep during Flee.")]
    public float sideStepFrequency = 1.5f;
    [Tooltip("Amplitude of the sidestep component during Flee.")]
    public float sideStepAmplitude = 0.55f;
    [Tooltip("Seconds between wander direction changes.")]
    public float wanderChangeInterval = 1.2f;
    [Tooltip("SmoothDamp time for velocity changes. Lower = snappier.")]
    public float smoothTime = 0.12f;

    [Header("Arena Bounds (Local Space)")]
    public float minLocalX      = -14f;
    public float maxLocalX      =  14f;
    public float minLocalY      =  -9f;
    public float maxLocalY      =   9f;
    [Tooltip("Boundary repulsion starts this many units from each wall.")]
    public float boundaryBuffer =   2.5f;
    [Tooltip("Boundary repulsion force multiplier.")]
    public float boundaryStrength = 4f;

    // ─────────────────────────────────────────────────────────────
    //  Private state
    // ─────────────────────────────────────────────────────────────
    private Rigidbody2D rb;
    private Transform   trainingArea;

    private MoveState state          = MoveState.Wander;
    private float     nextFireTime;
    private float     evadeEndTime;
    private float     wanderChangeTime;
    private float     strafeFlipTime;

    private Vector2 wanderDir      = Vector2.right;
    private Vector2 evadeDir       = Vector2.up;
    private Vector2 currentVel     = Vector2.zero;
    private Vector2 smoothVelRef   = Vector2.zero;
    private int     strafeSign     = 1;

    // ─────────────────────────────────────────────────────────────
    //  Lifecycle
    // ─────────────────────────────────────────────────────────────
    void Start()
    {
        trainingArea = transform.parent;

        rb = GetComponent<Rigidbody2D>();
        rb.gravityScale            = 0f;
        rb.freezeRotation          = true;
        rb.collisionDetectionMode  = CollisionDetectionMode2D.Continuous;
        rb.interpolation           = RigidbodyInterpolation2D.Interpolate;

        wanderDir       = Random.insideUnitCircle.normalized;
        strafeSign      = Random.value > 0.5f ? 1 : -1;
        wanderChangeTime = Time.time + wanderChangeInterval;
        strafeFlipTime  = Time.time + Random.Range(2f, 5f);
    }

    void Update()
    {
        // Shooting runs every frame — not physics-dependent
        if (Time.time >= nextFireTime)
        {
            ShootAtBot();
            nextFireTime = Time.time + fireRate;
        }
    }

    void FixedUpdate()
    {
        if (!enableMovement || targetBot == null)
        {
            rb.linearVelocity = Vector2.zero;
            return;
        }
        HandleMovement();
    }

    // ─────────────────────────────────────────────────────────────
    //  Movement
    // ─────────────────────────────────────────────────────────────
    void HandleMovement()
    {
        Vector2 toBot = (Vector2)targetBot.position - (Vector2)transform.position;
        float   dist  = toBot.magnitude;

        UpdateState(toBot, dist);

        Vector2 desired = ComputeDesiredVelocity(toBot, dist);
        desired        += ComputeBoundaryRepulsion();

        // Clamp to max achievable speed (2× to allow boundary over-correction)
        float maxSpd = GetStateMaxSpeed() * 1.8f;
        if (desired.magnitude > maxSpd)
            desired = desired.normalized * maxSpd;

        // Smooth direction changes for natural feel
        currentVel        = Vector2.SmoothDamp(currentVel, desired, ref smoothVelRef, smoothTime);
        rb.linearVelocity = currentVel;
    }

    void UpdateState(Vector2 toBot, float dist)
    {
        // Evade lock — don't interrupt burst
        if (Time.time < evadeEndTime)
        {
            state = MoveState.Evade;
            return;
        }

        if (dist <= evadeDistance)
        {
            // Trigger evade: perpendicular-away burst
            Vector2 away = (toBot.magnitude > 0f) ? (-toBot.normalized) : Vector2.up;
            Vector2 perp = Vector2.Perpendicular(away);
            float   side = Random.value > 0.5f ? 1f : -1f;
            // Blend: 60% perpendicular + 40% away
            evadeDir   = (perp * side * 0.6f + away * 0.4f).normalized;
            evadeEndTime = Time.time + evadeDuration;
            state      = MoveState.Evade;
            return;
        }

        if (dist < fleeDistance)
        {
            state = MoveState.Flee;
            return;
        }

        // Alternate WANDER / STRAFE every 4 seconds for unpredictability
        state = (Mathf.FloorToInt(Time.time / 4f) % 2 == 0)
            ? MoveState.Wander
            : MoveState.Strafe;
    }

    Vector2 ComputeDesiredVelocity(Vector2 toBot, float dist)
    {
        switch (state)
        {
            // ── EVADE: perpendicular burst ──────────────────────────────
            case MoveState.Evade:
                return evadeDir * evadeSpeed;

            // ── FLEE: away + sine sidestep ──────────────────────────────
            case MoveState.Flee:
            {
                Vector2 away = (dist > 0f) ? (-toBot / dist) : Vector2.up;
                Vector2 perp = Vector2.Perpendicular(away);
                float   t    = Time.time * sideStepFrequency * Mathf.PI * 2f;
                // Sidestep intensity ramps up as bot gets closer
                float   ramp = 1f - Mathf.Clamp01(dist / fleeDistance);
                float   side = Mathf.Sin(t) * sideStepAmplitude * (1f + ramp);
                return (away + perp * side).normalized * fleeSpeed;
            }

            // ── STRAFE: orbit at preferred radius ───────────────────────
            case MoveState.Strafe:
            {
                // Flip orbit direction periodically
                if (Time.time >= strafeFlipTime)
                {
                    strafeSign    = -strafeSign;
                    strafeFlipTime = Time.time + Random.Range(1.5f, 4f);
                }

                Vector2 radial  = (dist > 0f) ? (toBot / dist) : Vector2.right;
                Vector2 tangent = Vector2.Perpendicular(radial) * strafeSign;

                // Radial correction: pull toward strafeRadius
                float   err         = dist - strafeRadius;
                float   radialPull  = Mathf.Clamp(err * 0.25f, -1f, 1f);
                Vector2 correction  = -radial * radialPull;

                return (tangent + correction).normalized * strafeSpeed;
            }

            // ── WANDER: smooth drifting ─────────────────────────────────
            default:
            {
                if (Time.time >= wanderChangeTime)
                {
                    // Rotate existing direction by a random angle (not completely random — keeps momentum)
                    float   angle   = Random.Range(-80f, 80f);
                    wanderDir       = Rotate(wanderDir, angle);
                    wanderChangeTime = Time.time + wanderChangeInterval + Random.Range(-0.2f, 0.4f);
                }
                return wanderDir * wanderSpeed;
            }
        }
    }

    Vector2 ComputeBoundaryRepulsion()
    {
        Vector3 lp    = transform.localPosition;
        Vector2 force = Vector2.zero;

        float lx = lp.x - minLocalX;
        float rx = maxLocalX - lp.x;
        float by = lp.y - minLocalY;
        float ty = maxLocalY - lp.y;

        if (lx < boundaryBuffer) force.x += boundaryStrength * (1f - lx / boundaryBuffer);
        if (rx < boundaryBuffer) force.x -= boundaryStrength * (1f - rx / boundaryBuffer);
        if (by < boundaryBuffer) force.y += boundaryStrength * (1f - by / boundaryBuffer);
        if (ty < boundaryBuffer) force.y -= boundaryStrength * (1f - ty / boundaryBuffer);

        return force;
    }

    float GetStateMaxSpeed()
    {
        return state switch
        {
            MoveState.Evade  => evadeSpeed,
            MoveState.Flee   => fleeSpeed,
            MoveState.Strafe => strafeSpeed,
            _                => wanderSpeed,
        };
    }

    // ─────────────────────────────────────────────────────────────
    //  Shooting
    // ─────────────────────────────────────────────────────────────
    void ShootAtBot()
    {
        if (targetBot == null || bulletPrefab == null) return;

        GameObject bullet = Instantiate(bulletPrefab, transform.position, Quaternion.identity);
        bullet.transform.parent = trainingArea;

        Vector2     dir  = ((Vector2)targetBot.position - (Vector2)transform.position).normalized;
        Rigidbody2D bRb  = bullet.GetComponent<Rigidbody2D>();
        if (bRb == null)
        {
            bRb                      = bullet.AddComponent<Rigidbody2D>();
            bRb.gravityScale         = 0f;
            bRb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        }
        bRb.linearVelocity = dir * bulletSpeed;

        Destroy(bullet, 4f);
    }

    // ─────────────────────────────────────────────────────────────
    //  Utilities
    // ─────────────────────────────────────────────────────────────
    static Vector2 Rotate(Vector2 v, float degrees)
    {
        float rad = degrees * Mathf.Deg2Rad;
        float sin = Mathf.Sin(rad);
        float cos = Mathf.Cos(rad);
        return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
    }
}