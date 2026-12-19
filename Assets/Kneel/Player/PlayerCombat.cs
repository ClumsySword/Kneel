using UnityEngine;

// Sword and shield combat. R draws/sheathes, left click swings a 2-hit combo, Q swings a slow heavy
// roundhouse, either one in the air plunges into an air attack, right click blocks (the first moments
// of a fresh press parry), left click while blocking shield-bashes, Ctrl rolls, F drinks a potion from the
// belt (sheathed only, see PlayerPotions), 1-5 spend a full Ash meter on an ability (PlayerAsh). The shield arm itself is
// posed by PlayerShieldPose from the state exposed here. Drives the animator layers directly and
// tells PlayerMovement what it may do each frame. Tuning lives in PlayerCombatSettings.
// Runs before PlayerMovement so the movement rules it sets apply on the same frame.
[DefaultExecutionOrder(-10)]
[RequireComponent(typeof(PlayerMovement))]
[RequireComponent(typeof(PlayerEquipment))]
[RequireComponent(typeof(Health))]
public class PlayerCombat : MonoBehaviour, IDamageable, Kneel.Core.ICarriedState
{
    public enum CombatState
    {
        Sheathed,
        Drawing,
        Armed,
        Sheathing,
        Attacking,
        HitStun,
        Dodging,
        Bashing,
        Drinking,
        Casting,
        Kneeling,
        Knockdown,
        Dead,
    }

    private PlayerControls controls;

    private PlayerMovement movement;
    private PlayerEquipment equipment;
    private PlayerDrawPose drawPose;
    private PlayerPotions potions;
    private PlayerAsh ash;
    private Health health;
    private Animator animator;
    private PlayerCamera playerCamera;

    [SerializeField]
    private PlayerCombatSettings settings;

    private int upperBodyLayer;
    private int fullBodyLayer;
    private float upperBodyWeight = 0f;
    private float fullBodyWeight = 0f;
    private float upperBodyTarget = 0f;
    private float fullBodyTarget = 0f;

    private float stateTime = 0f;
    private bool itemsSwapped = false;

    // The swing playing, and its place in the light combo (-1 for the heavy and air attacks, which don't chain).
    private AttackDefinition currentAttack;
    private int comboStep = -1;
    private bool attackQueued = false;
    private bool hitStarted = false;
    private bool hitEnded = false;
    private bool lungeDone = false;

    // Air attack still falling: hangs, then plunges so it lands on the clip's touchdown.
    private bool airborne = false;

    // Most downward speed the plunge will use to land on time.
    private const float MaxPlungeSpeed = 25f;

    private float heavyRequestTime = -999f;

    private bool sipped = false;

    private bool bashLunged = false;
    private readonly System.Collections.Generic.HashSet<IDamageable> bashed = new System.Collections.Generic.HashSet<IDamageable>();
    private readonly Collider[] bashBuffer = new Collider[16];
    // When each target last took a bash (bashRepeatImmunity).
    private readonly System.Collections.Generic.Dictionary<IDamageable, float> lastBashed = new System.Collections.Generic.Dictionary<IDamageable, float>();
    private int enemyMask;

    // The Ash ability being cast (PlayerAsh), while Casting.
    private AshCast currentCast;

    private float stunDuration = 0f;
    private Vector3 shoveVelocity;
    private float shoveLeft;
    private bool shoving;
    private bool shoveExact;

    private bool blockHeld = false;
    private float blockPressTime = -999f;
    private bool pressCanParry = false;

    private float dodgeRequestTime = -999f;
    private float attackRequestTime = -999f;
    private float dodgeClipLength = 1f;
    private Vector3 dodgeDirection;
    private float dodgeTravelled = 0f;
    private bool dodgeStoppedByWall = false;
    private float lastDodgeStep = 0f;

    public CombatState State { get; private set; } = CombatState.Sheathed;

    public bool IsBlocking { get; private set; }

    // When a burn last drew a grunt: fire ticks every second and shouldn't grunt on each one.
    private float lastBurnGrunt = -10f;

    public bool IsDead => State == CombatState.Dead;

    // Raised once when health reaches zero (LevelRestartOnDeath listens).
    public event System.Action OnDied;

    // A parry, with the attacker. The Ash meter skims a little off each one.
    public event System.Action<GameObject> Parried;

    // An attack passed through the roll's i-frames, with what made it. NotifyEvaded raises it.
    public event System.Action<GameObject> Evaded;

    // A swing starting, and each target it lands on (with the contact point).
    public event System.Action<AttackDefinition> AttackStarted;

    public event System.Action<AttackDefinition, Vector3> AttackLanded;

    // A roll's i-frames, and a forced kneel: nothing lands on a kneeling player (the Master's rule, The Master.md §1).
    // Knocked flat: invulnerable while held and while down, not through the get-up.
    public bool IsInvulnerable => (State == CombatState.Dodging
        && stateTime >= settings.dodgeInvulnerableStart
        && stateTime <= settings.dodgeInvulnerableEnd) || State == CombatState.Kneeling
        || (State == CombatState.Knockdown && knockdownPhase < 2) || IsShielded;

    public bool IsKneeling => State == CombatState.Kneeling;

    public bool IsKnockedDown => State == CombatState.Knockdown;

    // In a grab (the Colossus's Grasp): hidden inside his fist.
    public bool IsHeld => State == CombatState.Knockdown && knockdownPhase == 0;

    // A scripted shield (the Master's transition): nothing lands at all until ShieldedUntil (Time.time).
    public float ShieldedUntil { get; private set; } = -1f;

    public bool IsShielded => Time.time < ShieldedUntil;

    public void Shield(float seconds) => ShieldedUntil = Mathf.Max(ShieldedUntil, Time.time + seconds);

    public void ReleaseShield() => ShieldedUntil = -1f;

    // Raised when the player is knocked flat (the boss times its next blow).
    public event System.Action OnKnockedDown;

    // Raised when something forces the player to kneel, with how long (Kael's scar flares; the boss times its next blow).
    public event System.Action<float> OnForcedKneel;

    // Raised when the player's shield or blade parries an attacker (Ash hooks, the scar's ember thread).
    public event System.Action<GameObject> OnParry;

    // A scripted hold on the player (the Master's palm in the intro, the transition): until RestrictedUntil (Time.time),
    // they can only walk, at RestrictedSpeed, and every action is ignored.
    public float RestrictedUntil { get; private set; } = -1f;

    public float RestrictedSpeed { get; private set; } = 1f;

    public bool IsRestricted => Time.time < RestrictedUntil;

    // A slow from the ground (the L5 ash storm): movement x speed until `seconds` from now; renewed each frame by
    // whatever applies it.
    public void Slow(float speed, float seconds)
    {
        slowSpeed = Mathf.Clamp01(speed);
        slowUntil = Time.time + seconds;
    }

    private float slowSpeed = 1f;
    private float slowUntil = -1f;

    private float kneelDuration;
    private int kneelPhase;
    private bool restrictAllowsHeal;

    // Holds the player for `seconds`: walking only, at `speed` of normal, every action ignored (healing too, unless
    // allowHeal). Extends rather than shortens a hold already running.
    public void Restrict(float seconds, float speed, bool allowHeal = false)
    {
        RestrictedUntil = Mathf.Max(RestrictedUntil, Time.time + seconds);
        RestrictedSpeed = speed;
        restrictAllowsHeal = allowHeal;
        blockHeld = false;
        dodgeRequestTime = -999f;
        heavyRequestTime = -999f;
        attackRequestTime = -999f;
    }

    public void ReleaseRestriction() => RestrictedUntil = -1f;

    // Forces the player to their knees for `seconds` with no damage (the Master's last palm in the finisher).
    public void ForceKneel(float seconds) => StartKneel(seconds);

    public bool IsParryWindowOpen => IsBlocking && pressCanParry && Time.time - blockPressTime <= settings.parryWindow;

    public Health Health => health;

    // Synced from settings every frame so overlay edits apply live.
    public Poise Poise { get; } = new Poise();

    public PlayerCombatSettings Settings => settings;

    public float StateTime => stateTime;

    // When the shield last took a blocked hit or made a parry (Time.time), for PlayerShieldPose's reactions.
    public float LastBlockHitTime { get; private set; } = -999f;

    public float LastParryTime { get; private set; } = -999f;

    public Animator Animator => animator;

    public bool SwordInHand => equipment.SwordInHand;

    public bool IsGrounded => movement.IsGrounded;

    // Real seconds a draw takes, for buffering an ability through it.
    public float DrawTime => settings.drawDuration / settings.drawSpeed;

    // Surge may cut these short: a grounded swing once its blade has passed, a bash after its thrust, a roll after its
    // i-frames. Nothing else can be cancelled.
    public bool InCancellableRecovery
    {
        get
        {
            switch (State)
            {
                case CombatState.Attacking:
                    return airborne == false && stateTime * settings.attackSpeed >= currentAttack.hitEnd;
                case CombatState.Bashing:
                    return stateTime >= settings.bashWindup + settings.bashThrust;
                case CombatState.Dodging:
                    return stateTime > settings.dodgeInvulnerableEnd;
                default:
                    return false;
            }
        }
    }

    private void Awake()
    {
        controls = new PlayerControls();
        controls.Character.Draw.performed += ctx => OnDrawPressed();
        controls.Character.Strike.performed += ctx => OnStrikePressed();
        controls.Character.HeavyAttack.performed += ctx => OnHeavyPressed();
        controls.Character.Heal.performed += ctx => OnHealPressed();
        controls.Character.Block.performed += ctx => OnBlockPressed();
        controls.Character.Block.canceled += ctx => blockHeld = false;
        controls.Character.Dodge.performed += ctx => dodgeRequestTime = Time.time;

        if (settings == null)
        {
            Debug.LogWarning("PlayerCombat has no settings asset assigned, using defaults.", this);
            settings = ScriptableObject.CreateInstance<PlayerCombatSettings>();
        }

        enemyMask = LayerMask.GetMask("Enemy");
        movement = GetComponent<PlayerMovement>();
        equipment = GetComponent<PlayerEquipment>();
        drawPose = GetComponentInChildren<PlayerDrawPose>();
        potions = GetComponent<PlayerPotions>();
        ash = GetComponent<PlayerAsh>();
        health = GetComponent<Health>();
        Stamina = GetComponent<PlayerStamina>();
        if (Stamina == null)
        {
            Stamina = gameObject.AddComponent<PlayerStamina>();
        }

        Stamina.Init(settings, this, movement);

        SyncPoiseSettings();
        Poise.Reset();
    }

    // Stamina (in a fight only). See PlayerStamina.
    public PlayerStamina Stamina { get; private set; }

    // What a swing costs: the heavy, the air attack, or a light.
    private float StaminaCost(AttackDefinition attack)
    {
        if (attack == settings.heavyAttack)
        {
            return settings.staminaHeavy;
        }

        return attack == settings.airAttack ? settings.staminaAir : settings.staminaLight;
    }

    private void Start()
    {
        animator = GetComponentInChildren<Animator>();
        playerCamera = FindAnyObjectByType<PlayerCamera>();

        upperBodyLayer = animator.GetLayerIndex("UpperBody");
        fullBodyLayer = animator.GetLayerIndex("FullBody");

        health.SetMax(settings.maxHealth, true);
        health.OnDepleted += Die;

        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip.name == "dodge-roll")
            {
                dodgeClipLength = clip.length;
            }
        }

        equipment.SetSwordInHand(false);
        equipment.SetShieldInHand(false);
        equipment.SwordHitbox.OnHit += OnSwordHit;
    }

    // --- Level transitions ---

    // The game takes over at a level's exit: put the sword away if it's out and nothing is under way. A committed
    // action (swing, roll, drink) isn't cut short; the transition waits for it and asks again.
    public void RequestSheathe()
    {
        if (State == CombatState.Armed)
        {
            blockHeld = false;
            StartSheath();
        }
    }

    // Forgets every press waiting to fire (a roll or swing buffered just before the exit, a block still held), so
    // nothing goes off once control comes back.
    public void ClearBufferedInput()
    {
        dodgeRequestTime = -999f;
        attackRequestTime = -999f;
        heavyRequestTime = -999f;
        attackQueued = false;
        blockHeld = false;
    }

    // Health is part of what carries into the next level (Kneel.Core.CarriedState).
    public void WriteTo(Kneel.Core.CarriedState state)
    {
        if (health != null)
        {
            state.health = health.Current;
            state.maxHealth = health.Max;
        }
    }

    public void ReadFrom(Kneel.Core.CarriedState state)
    {
        if (health == null)
        {
            return;
        }

        if (state.maxHealth > 0f)
        {
            health.SetMax(state.maxHealth, false);
        }

        if (state.health > 0f)
        {
            health.SetCurrent(state.health);
        }
    }

    private void OnDrawPressed()
    {
        if (IsRestricted == true)
        {
            return;
        }

        if (State == CombatState.Sheathed)
        {
            StartDraw();
        }
        else if (State == CombatState.Armed && IsBlocking == false)
        {
            StartSheath();
        }
    }

    private void OnStrikePressed()
    {
        if (DebugTuningOverlay.IsPointerOverPanel == true || MasterDevTool.IsPointerOverPanel == true || IsRestricted == true)
        {
            return;
        }

        if (State == CombatState.Sheathed)
        {
            // Attacking with the sword away draws it first.
            StartDraw();
        }
        else if (State == CombatState.Armed && blockHeld == false)
        {
            // Checks the button, not IsBlocking, so release-block-and-swing works on the same frame.
            if (movement.IsGrounded == false)
            {
                if (Stamina.TrySpend(settings.staminaAir))
                {
                    StartAirAttack();
                }
            }
            else if (Stamina.TrySpend(settings.staminaLight))
            {
                StartAttack(settings.attacks[0], 0);
            }
        }
        else if (State == CombatState.Armed && blockHeld == true)
        {
            if (Stamina.TrySpend(settings.staminaBash))
            {
                StartBash();
            }
        }
        else if (State == CombatState.Attacking)
        {
            QueueNextAttack();
        }
        else if (State == CombatState.Dodging)
        {
            // Swing as soon as the roll finishes.
            attackRequestTime = Time.time;
        }
    }

    private void OnHeavyPressed()
    {
        if (DebugTuningOverlay.IsPointerOverPanel == true || MasterDevTool.IsPointerOverPanel == true || IsRestricted == true)
        {
            return;
        }

        if (State == CombatState.Sheathed)
        {
            StartDraw();
        }
        else if (State == CombatState.Armed && blockHeld == false)
        {
            StartHeavyAttack();
        }
        else
        {
            // Busy (swinging, rolling, drawing): swing it as soon as that ends, since actions can't be cancelled.
            heavyRequestTime = Time.time;
        }
    }

    private void StartHeavyAttack()
    {
        heavyRequestTime = -999f;

        if (Stamina.TrySpend(movement.IsGrounded ? settings.staminaHeavy : settings.staminaAir) == false)
        {
            return;
        }

        if (movement.IsGrounded == false)
        {
            StartAirAttack();
        }
        else
        {
            StartAttack(settings.heavyAttack);
        }
    }

    private void TryBufferedHeavy()
    {
        if (Time.time - heavyRequestTime > settings.heavyBufferTime)
        {
            return;
        }

        if (State != CombatState.Armed || blockHeld == true)
        {
            return;
        }

        StartHeavyAttack();
    }

    private void OnBlockPressed()
    {
        if (IsRestricted == true)
        {
            return;
        }

        blockHeld = true;

        // Only a fresh press gets a parry window, so mashing block doesn't parry everything.
        pressCanParry = Time.time - blockPressTime >= settings.parryCooldown;
        blockPressTime = Time.time;
    }

    private void Update()
    {
        stateTime += Time.deltaTime;

        SyncPoiseSettings();
        Poise.Tick(Time.deltaTime);

        switch (State)
        {
            case CombatState.Drawing:
                UpdateDrawing();
                break;
            case CombatState.Sheathing:
                UpdateSheathing();
                break;
            case CombatState.Attacking:
                UpdateAttacking();
                break;
            case CombatState.HitStun:
                UpdateHitStun();
                break;
            case CombatState.Dodging:
                UpdateDodging();
                break;
            case CombatState.Bashing:
                UpdateBashing();
                break;
            case CombatState.Drinking:
                UpdateDrinking();
                break;
            case CombatState.Casting:
                UpdateCasting();
                break;
            case CombatState.Kneeling:
                UpdateKneeling();
                break;
            case CombatState.Knockdown:
                UpdateKnockdown();
                break;
        }

        UpdateShove();

        // When several presses are waiting on the same moment: a roll first, then an Ash ability, then the heavy.
        TryBufferedDodge();
        if (ash != null)
        {
            ash.TryBufferedCast();
        }

        TryBufferedHeavy();
        UpdateBlocking();
        ApplyMovementRules();
        UpdateLayerWeights();
    }

    private void SetState(CombatState next)
    {
        State = next;
        stateTime = 0f;
    }

    // --- Draw / sheathe ---

    private void StartDraw()
    {
        SetState(CombatState.Drawing);
        itemsSwapped = false;
        upperBodyTarget = 1f;
        animator.SetFloat("DrawSpeed", settings.drawSpeed);
        animator.CrossFadeInFixedTime("Draw1", 0.1f, upperBodyLayer, 0f);
    }

    private void UpdateDrawing()
    {
        float clipTime = stateTime * settings.drawSpeed;

        if (itemsSwapped == false && clipTime >= settings.drawGrabTime)
        {
            // PlayerDrawPose has the hands on the hilt and the shield's rim by now; both ease into the hands.
            itemsSwapped = true;
            equipment.SetSwordInHand(true, settings.swordSettleTime);
            Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.SwordDraw, transform.position + Vector3.up * 1.2f);

            // PlayerDrawPose carries the shield over the shoulder itself.
            if (drawPose == null)
            {
                equipment.SetShieldInHand(true, settings.shieldSettleTime);
            }
        }

        if (clipTime >= settings.drawDuration)
        {
            SetState(CombatState.Armed);
        }
    }

    private void StartSheath()
    {
        SetState(CombatState.Sheathing);
        itemsSwapped = false;
        animator.SetFloat("DrawSpeed", settings.drawSpeed);
        animator.CrossFadeInFixedTime("Sheath1", 0.1f, upperBodyLayer, 0f);
    }

    private void UpdateSheathing()
    {
        float clipTime = stateTime * settings.drawSpeed;

        if (itemsSwapped == false && clipTime >= settings.sheathReleaseTime)
        {
            itemsSwapped = true;
            equipment.SetSwordInHand(false);
            Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.SwordSheathe, transform.position + Vector3.up * 1.2f);

            if (drawPose == null)
            {
                equipment.SetShieldInHand(false);
            }
        }

        if (clipTime >= settings.sheathDuration)
        {
            SetState(CombatState.Sheathed);
            upperBodyTarget = 0f;
        }
    }

    // --- Attacks ---

    private void StartAttack(AttackDefinition attack, int comboIndex = -1)
    {
        SetState(CombatState.Attacking);
        currentAttack = attack;
        comboStep = comboIndex;
        attackQueued = false;
        hitStarted = false;
        hitEnded = false;
        lungeDone = false;
        airborne = false;

        fullBodyTarget = 1f;
        animator.SetFloat("AttackSpeed", settings.attackSpeed);
        animator.CrossFadeInFixedTime(attack.stateName, 0.08f, fullBodyLayer, 0f);
        AttackStarted?.Invoke(attack);
    }

    private void StartAirAttack()
    {
        StartAttack(settings.airAttack);
        airborne = true;
        movement.forcedVerticalVelocity = 0f;
    }

    private void QueueNextAttack()
    {
        // Only the light combo chains.
        if (comboStep < 0)
        {
            return;
        }

        float clipTime = stateTime * settings.attackSpeed;
        float timeUntilWindow = (currentAttack.comboWindow - clipTime) / settings.attackSpeed;

        if (timeUntilWindow <= settings.comboBufferTime)
        {
            attackQueued = true;
        }
    }

    private void UpdateAttacking()
    {
        if (airborne == true)
        {
            UpdateAirborne();
        }

        AttackDefinition attack = currentAttack;
        float clipTime = stateTime * settings.attackSpeed;

        // Step into the swing. v = sqrt(2·a·d) covers the lunge distance while decelerating to a stop.
        if (lungeDone == false && clipTime >= attack.lungeTime)
        {
            lungeDone = true;
            if (attack.lunge > 0f)
            {
                float lungeSpeed = Mathf.Sqrt(2f * movement.Settings.deceleration * attack.lunge);
                movement.AddImpulse(transform.forward * lungeSpeed);
            }
        }

        if (hitStarted == false && clipTime >= attack.hitStart)
        {
            hitStarted = true;
            equipment.SwordHitbox.Begin();
            bool heavySwing = attack == settings.heavyAttack || airborne;
            Kneel.Audio.Sfx.Play(heavySwing ? Kneel.Audio.SfxId.PlayerSwingHeavy : Kneel.Audio.SfxId.PlayerSwingLight, transform.position + Vector3.up * 1.2f);
        }

        if (hitStarted == true && hitEnded == false && clipTime >= attack.hitEnd)
        {
            hitEnded = true;
            equipment.SwordHitbox.End();
        }

        if (attackQueued == true && comboStep >= 0 && clipTime >= attack.comboWindow)
        {
            int next = (comboStep + 1) % settings.attacks.Length;
            if (Stamina.TrySpend(StaminaCost(settings.attacks[next])))
            {
                equipment.SwordHitbox.End();
                StartAttack(settings.attacks[next], next);
                return;
            }

            // Too tired to carry the combo on: this swing just finishes.
            attackQueued = false;
        }

        if (clipTime >= attack.recoveryEnd)
        {
            equipment.SwordHitbox.End();
            SetState(CombatState.Armed);
            fullBodyTarget = 0f;
        }
    }

    // The air attack's fall: carry forward, hang briefly at the top, then plunge at whatever speed lands
    // on the clip's touchdown. If the ground is further than that, the clip waits just before touchdown.
    private void UpdateAirborne()
    {
        if (movement.IsGrounded == true)
        {
            LandAirAttack();
            return;
        }

        movement.forcedVelocity = transform.forward * settings.airAttackCarry;

        float clipTime = stateTime * settings.attackSpeed;
        if (clipTime < settings.airPlungeTime)
        {
            movement.forcedVerticalVelocity = 0f;
            return;
        }

        if (clipTime >= settings.airLandTime)
        {
            stateTime = settings.airLandTime / settings.attackSpeed;
            animator.SetFloat("AttackSpeed", 0f);
        }

        float timeLeft = (settings.airLandTime - stateTime * settings.attackSpeed) / settings.attackSpeed;
        float plungeSpeed = timeLeft > 0.01f ? DistanceToGround() / timeLeft : MaxPlungeSpeed;
        movement.forcedVerticalVelocity = -Mathf.Clamp(plungeSpeed, settings.airPlungeSpeed, MaxPlungeSpeed);
    }

    private void LandAirAttack()
    {
        StopAirborne();
        Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.Land, transform.position, 1.2f);

        // Down early: skip ahead to the touchdown so the impact plays now.
        if (stateTime * settings.attackSpeed < settings.airLandTime)
        {
            stateTime = settings.airLandTime / settings.attackSpeed;
            animator.CrossFadeInFixedTime(currentAttack.stateName, 0.05f, fullBodyLayer, settings.airLandTime);
        }

        Shake(settings.airLandShake);
    }

    // Hands the fall back to normal movement (landed, or interrupted by a hit or death).
    private void StopAirborne()
    {
        if (airborne == false)
        {
            return;
        }

        airborne = false;
        movement.forcedVelocity = null;
        movement.forcedVerticalVelocity = null;
        animator.SetFloat("AttackSpeed", settings.attackSpeed);
    }

    private float DistanceToGround()
    {
        int notPlayer = ~(1 << gameObject.layer);
        if (Physics.Raycast(transform.position + Vector3.up * 0.1f, Vector3.down, out RaycastHit hit, 50f, notPlayer, QueryTriggerInteraction.Ignore))
        {
            return Mathf.Max(0f, hit.distance - 0.1f);
        }

        return 50f;
    }

    private void OnSwordHit(IDamageable target, Collider hitCollider, Vector3 point)
    {
        if ((Object)target == this)
        {
            return;
        }

        CombatPresence.NoteBlow();

        bool critical = target is IStaggerable staggerable && staggerable.IsStaggered;
        float multiplier = critical ? settings.criticalMultiplier : 1f;
        AttackDefinition attack = currentAttack;

        Vector3 direction = hitCollider.transform.position - transform.position;
        direction.y = 0f;

        // Whether it bit: a raised shield (or anything that shrugs the blow off) takes no health.
        Health targetHealth = (target as Component) != null ? ((Component)target).GetComponentInParent<Health>() : null;
        float healthBefore = targetHealth != null ? targetHealth.Current : -1f;

        target.TakeHit(new DamageInfo
        {
            amount = attack.damage * multiplier * SwordDamageMultiplier,
            poiseDamage = attack.poiseDamage * multiplier,
            point = point,
            direction = direction.normalized,
            source = gameObject,
            isCritical = critical,
            breaksGuard = attack.breaksGuard,
            impact = attack.impact,
            heavy = attack == settings.heavyAttack,
            // The Ashen Sword's fire can't be turned aside (it gets past the Footman's parry).
            unparryable = SwordDamageMultiplier > 1f,
        });

        // Turned aside (Deflect did the sparks, the sound and the recoil).
        if (deflectedFrame == Time.frameCount)
        {
            return;
        }

        float weight = 1f + attack.impact;
        bool bit = targetHealth == null || targetHealth.Current < healthBefore;
        Kneel.Audio.Sfx.Play(bit ? Kneel.Audio.SfxId.HitFlesh : Kneel.Audio.SfxId.HitShield, point, Mathf.Clamp(0.75f + 0.25f * weight, 0.6f, 1.2f));
        HitSpark.Spawn(point, direction, critical ? new Color(1f, 0.8f, 0.3f) : new Color(1f, 0.55f, 0.25f), Mathf.RoundToInt((critical ? 24 : 14) * weight));
        HitStop.Freeze(settings.hitStop * weight);
        Shake(settings.hitShake * (critical ? 1.5f : 1f) * weight);
        AttackLanded?.Invoke(attack, point);
    }

    // --- Ash ---

    // Scales the sword's health damage (not poise). Ashen Sword raises it while the blade burns (PlayerAsh).
    public float SwordDamageMultiplier { get; set; } = 1f;

    public Transform Sword => equipment.SwordHitbox.transform;

    // A swing of PlayerAsh's through the normal attack path (unused since Ashen Sword replaced Ember Strike), so its hitbox, hit-stop and buffering work
    // the same. Armed and grounded only.
    public bool StartAshAttack(AttackDefinition attack)
    {
        if (State != CombatState.Armed || movement.IsGrounded == false)
        {
            return false;
        }

        IsBlocking = false;
        StartAttack(attack);
        return true;
    }

    // Draws the sword if it's away, so an ability that needs it can follow (PlayerAsh buffers it through the draw).
    public void DrawWeapon()
    {
        if (State == CombatState.Sheathed)
        {
            StartDraw();
        }
    }

    // Starts an ability. From a free state, or from a recovery Surge is allowed to cut short (see InCancellableRecovery).
    public void StartCast(AshCast cast)
    {
        if (State == CombatState.Dodging)
        {
            EndForcedMotion();
            animator.CrossFadeInFixedTime("Locomotion", 0.1f, 0);
        }

        equipment.SwordHitbox.End();
        attackQueued = false;
        IsBlocking = false;
        fullBodyTarget = 0f;
        upperBodyTarget = equipment.SwordInHand ? 1f : 0f;

        SetState(CombatState.Casting);
        currentCast = cast;
        cast.Begin();
    }

    // Plays a state on the arms-and-head layer for the cast, or the whole body.
    public void PlayUpperBody(string stateName, float fade)
    {
        upperBodyTarget = 1f;
        animator.CrossFadeInFixedTime(stateName, fade, upperBodyLayer, 0f);
    }

    public void PlayFullBody(string stateName, float fade)
    {
        fullBodyTarget = 1f;
        animator.CrossFadeInFixedTime(stateName, fade, fullBodyLayer, 0f);
    }

    private void UpdateCasting()
    {
        if (currentCast.Tick(stateTime) == false)
        {
            EndCast();
        }
    }

    private void EndCast()
    {
        currentCast = null;
        EndForcedMotion();
        fullBodyTarget = 0f;

        if (equipment.SwordInHand == true)
        {
            SetState(CombatState.Armed);
            upperBodyTarget = 1f;
            animator.CrossFadeInFixedTime("ArmedIdle", 0.2f, upperBodyLayer);
        }
        else
        {
            SetState(CombatState.Sheathed);
            upperBodyTarget = 0f;
        }
    }

    // A hit or death cut the cast short: whatever it was spent, nothing else happens.
    private void InterruptCast()
    {
        if (currentCast == null)
        {
            return;
        }

        currentCast.Interrupt();
        currentCast = null;
    }

    // Hands the movement back after a roll or a Surge. A shove from the hit that ended it still plays (UpdateShove).
    private void EndForcedMotion()
    {
        movement.forcedVelocity = null;
        SetEnemyCollision(true);
    }

    // The roll's i-frames let an attack through (TakeHit, and arrows, which check the roll themselves).
    public void NotifyEvaded(GameObject source)
    {
        Evaded?.Invoke(source);
    }

    // --- Potion ---

    // Only with the weapons away. The bottle leaves the belt at once, so being knocked out of the drink
    // before the sip wastes it.
    private void OnHealPressed()
    {
        if ((IsRestricted == true && restrictAllowsHeal == false) || State != CombatState.Sheathed || potions == null || potions.TryTake() == false)
        {
            return;
        }

        SetState(CombatState.Drinking);
        sipped = false;
        Kneel.Audio.Sfx.PlayFlat(Kneel.Audio.SfxId.Drink);
        potions.ShowInHand(true);
        upperBodyTarget = 1f;
        animator.SetFloat("DrinkSpeed", settings.drinkSpeed);
        animator.CrossFadeInFixedTime("Drink", 0.15f, upperBodyLayer, 0f);
    }

    private void UpdateDrinking()
    {
        float clipTime = stateTime * settings.drinkSpeed;

        if (sipped == false && clipTime >= settings.drinkSipTime)
        {
            sipped = true;
            health.Heal(settings.potionHeal);
        }

        if (clipTime >= settings.drinkDuration)
        {
            potions.ShowInHand(false);
            SetState(CombatState.Sheathed);
            upperBodyTarget = 0f;
        }
    }

    // --- Shield bash ---

    // Block + left click: a quick shove with the shield. Short wind-up, a thrust that hits whatever is in
    // front of the shield and cancels attacks still winding up, then a short recovery back to guard.
    private void StartBash()
    {
        SetState(CombatState.Bashing);
        bashLunged = false;
        bashed.Clear();
    }

    private void UpdateBashing()
    {
        float thrustEnd = settings.bashWindup + settings.bashThrust;

        if (bashLunged == false && stateTime >= settings.bashWindup)
        {
            bashLunged = true;
            float lungeSpeed = Mathf.Sqrt(2f * movement.Settings.deceleration * settings.bashLunge);
            movement.AddImpulse(transform.forward * lungeSpeed);
        }

        if (stateTime >= settings.bashWindup && stateTime <= thrustEnd)
        {
            BashOverlap();
        }

        if (stateTime >= settings.BashDuration)
        {
            SetState(CombatState.Armed);
        }
    }

    private void BashOverlap()
    {
        Vector3 center = ShieldPoint() + transform.forward * 0.15f;
        int count = Physics.OverlapSphereNonAlloc(center, settings.bashRadius, bashBuffer, enemyMask, QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
        {
            IDamageable target = bashBuffer[i].GetComponentInParent<IDamageable>();
            if (target == null || (Object)target == this || bashed.Add(target) == false)
            {
                continue;
            }

            Vector3 direction = bashBuffer[i].transform.position - transform.position;
            direction.y = 0f;
            Vector3 point = bashBuffer[i].ClosestPoint(center);

            // Bashed a moment ago: this one only clangs off (no damage, no interrupt), so bashes can't be chained
            // into a stagger that never ends.
            if (lastBashed.TryGetValue(target, out float bashedAt) && Time.time - bashedAt < settings.bashRepeatImmunity)
            {
                HitSpark.Spawn(point, direction, new Color(0.6f, 0.6f, 0.65f), 6);
                Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.HitShield, point, 0.8f);
                Shake(settings.bashShake * 0.4f);
                continue;
            }

            lastBashed[target] = Time.time;
            CombatPresence.NoteBlow();
            target.TakeHit(new DamageInfo
            {
                amount = settings.bashDamage,
                poiseDamage = settings.bashPoiseDamage,
                point = point,
                direction = direction.normalized,
                source = gameObject,
                interrupts = true,
            });

            HitSpark.Spawn(point, direction, new Color(0.85f, 0.85f, 0.9f), 18);
            Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.Block, point);
            HitStop.Freeze(settings.hitStop);
            Shake(settings.bashShake);
        }
    }

    // --- Dodge roll ---

    // Rolls are only started from a free state. Pressed during another action, the roll waits
    // (buffered) and fires as soon as that action finishes, since committed actions can't be cancelled.
    private void TryBufferedDodge()
    {
        if (Time.time - dodgeRequestTime > settings.dodgeBufferTime)
        {
            return;
        }

        if ((State != CombatState.Sheathed && State != CombatState.Armed) || IsRestricted == true)
        {
            return;
        }

        dodgeRequestTime = -999f;
        if (Stamina.TrySpend(settings.staminaRoll))
        {
            StartDodge();
        }
    }

    private void StartDodge()
    {
        // Roll where the player is steering, or straight ahead with no input. Snap to face it.
        dodgeDirection = movement.MoveDirection;
        dodgeDirection.y = 0f;
        if (dodgeDirection.sqrMagnitude < 0.01f)
        {
            dodgeDirection = transform.forward;
        }

        dodgeDirection.Normalize();
        transform.rotation = Quaternion.LookRotation(dodgeDirection);

        SetState(CombatState.Dodging);
        Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.Roll, transform.position);
        dodgeTravelled = 0f;
        dodgeStoppedByWall = false;
        lastDodgeStep = 0f;
        attackRequestTime = -999f;
        equipment.SwordHitbox.End();
        attackQueued = false;
        IsBlocking = false;

        // The roll is a full-body base layer motion; drop the overlay layers immediately.
        upperBodyTarget = 0f;
        upperBodyWeight = 0f;
        fullBodyTarget = 0f;
        fullBodyWeight = 0f;

        animator.SetFloat("DodgeSpeed", dodgeClipLength / settings.dodgeDuration);
        animator.CrossFadeInFixedTime("Dodge", 0.05f, 0, 0f);

        if (settings.dodgeThroughEnemies == true)
        {
            SetEnemyCollision(false);
        }
    }

    private void UpdateDodging()
    {
        // Rolling into a wall stops short rather than sliding along it. Only a head-on block counts
        // (less than half of last frame's step made it through); grazing a corner keeps rolling.
        bool hitSide = (movement.LastCollisionFlags & CollisionFlags.Sides) != 0;
        float progressMade = Vector3.Dot(movement.LastMoveDelta, dodgeDirection);
        if (hitSide == true && lastDodgeStep > 0.01f && progressMade < lastDodgeStep * 0.5f)
        {
            dodgeStoppedByWall = true;
        }

        float progress = Mathf.Clamp01(stateTime / settings.dodgeDuration);
        float target = settings.dodgeTravelCurve.Evaluate(progress) * settings.dodgeDistance;
        float step = target - dodgeTravelled;
        dodgeTravelled = target;
        lastDodgeStep = dodgeStoppedByWall ? 0f : step;

        bool canMove = dodgeStoppedByWall == false && Time.deltaTime > 0f;
        movement.forcedVelocity = canMove ? dodgeDirection * (step / Time.deltaTime) : Vector3.zero;

        if (progress >= 1f)
        {
            EndDodge();

            // A click made during the roll swings now.
            if (State == CombatState.Armed && Time.time - attackRequestTime <= settings.comboBufferTime + settings.dodgeDuration)
            {
                attackRequestTime = -999f;
                if (Stamina.TrySpend(settings.staminaLight))
                {
                    StartAttack(settings.attacks[0], 0);
                }
            }
        }
    }

    private void EndDodge()
    {
        movement.forcedVelocity = null;
        SetEnemyCollision(true);
        animator.CrossFadeInFixedTime("Locomotion", 0.15f, 0);

        if (equipment.SwordInHand == true)
        {
            SetState(CombatState.Armed);
            upperBodyTarget = 1f;
            animator.CrossFadeInFixedTime("ArmedIdle", 0.15f, upperBodyLayer);
        }
        else
        {
            SetState(CombatState.Sheathed);
        }
    }

    private void SetEnemyCollision(bool collide)
    {
        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0)
        {
            Physics.IgnoreLayerCollision(gameObject.layer, enemyLayer, collide == false);
        }
    }

    // --- Blocking and getting hit ---

    private void UpdateBlocking()
    {
        bool shouldBlock = blockHeld && State == CombatState.Armed;

        if (shouldBlock == IsBlocking)
        {
            return;
        }

        IsBlocking = shouldBlock;
        animator.CrossFadeInFixedTime(IsBlocking ? "Block" : "ArmedIdle", 0.12f, upperBodyLayer);
    }

    private int deflectedFrame = -1;

    // The last time an enemy turned his blade aside.
    public float LastDeflectedTime { get; private set; } = -999f;

    public event System.Action<GameObject> Deflected;

    // An enemy parried his swing (the Ashen Footman turns aside every blow outside his wind-up): the blade rings off,
    // the swing ends and he reels for deflectStun, open to the answer. A plunging air attack just loses its hit.
    public void Deflect(GameObject by, Vector3 point)
    {
        if (IsDead == true || State != CombatState.Attacking)
        {
            return;
        }

        deflectedFrame = Time.frameCount;
        LastDeflectedTime = Time.time;
        equipment.SwordHitbox.End();
        Vector3 away = transform.position - (by != null ? by.transform.position : transform.position + transform.forward);
        away.y = 0f;
        HitSpark.Spawn(point, away.normalized, new Color(1f, 0.85f, 0.4f), 26);
        Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.Parry, point);
        HitStop.Freeze(settings.parryHitStop * 0.6f);
        Shake(settings.hitShake * 1.2f);
        Deflected?.Invoke(by);

        if (airborne == false)
        {
            StartHitStun(settings.deflectStun, "HitReact");
        }
    }

    // For dev tools (MasterDevTool): nothing lands on the player at all, as if they weren't there.
    [System.NonSerialized]
    public bool devPassThrough;

    public void TakeHit(DamageInfo info)
    {
        bool rolling = State == CombatState.Dodging;
        if (devPassThrough == true || IsShielded == true || IsDead == true)
        {
            return;
        }

        if (IsInvulnerable == true && (info.ignoresRoll == false || rolling == false))
        {
            // Only a roll's i-frames count as evading (Ash); a kneel or a knockdown just shrugs the hit off.
            if (rolling == true && info.isEnvironmental == false)
            {
                NotifyEvaded(info.source);
            }

            return;
        }

        Vector3 toAttacker = -info.direction;
        toAttacker.y = 0f;
        bool fromFront = Vector3.Angle(transform.forward, toAttacker) <= settings.blockAngle;
        float weight = 1f + info.impact;

        // Fire and other world damage burns through the guard but never stuns or freezes time, so a damage
        // tick can't lock the player in place inside the thing that is hurting them.
        if (info.isEnvironmental == true)
        {
            health.ApplyDamage(info.amount);
            if (Time.time - lastBurnGrunt > 1.2f)
            {
                lastBurnGrunt = Time.time;
                Kneel.Audio.Sfx.PlayFlat(Kneel.Audio.SfxId.PlayerHurt, 0.7f);
            }

            Shake(settings.hitShake * 0.4f);
            return;
        }

        if (fromFront == true && IsParryWindowOpen == true && info.unparryable == false && info.unblockable == false)
        {
            if (info.source != null && info.source.TryGetComponent(out IParryable parried))
            {
                parried.OnParried(gameObject);
            }

            OnParry?.Invoke(info.source);
            LastParryTime = Time.time;
            Parried?.Invoke(info.source);
            HitSpark.Spawn(ShieldPoint(), toAttacker, new Color(1f, 0.85f, 0.4f), 30);
            Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.Parry, ShieldPoint());
            animator.CrossFadeInFixedTime("Parry", 0.05f, upperBodyLayer, 0f);
            HitStop.Freeze(settings.parryHitStop);
            Shake(settings.hitShake * 1.5f * weight);
            return;
        }

        if (fromFront == true && IsBlocking == true && info.unblockable == false)
        {
            // The shield soaks most of the poise damage too; what gets through can still break the guard. So does a
            // blow on a guard with no stamina behind it.
            bool exhausted = Stamina.Empty;
            bool guardBroken = Poise.ApplyDamage(info.poiseDamage * settings.blockPoiseMultiplier);
            Stamina.Drain(info.poiseDamage * settings.staminaBlockHit);
            CombatPresence.NoteBlow();
            if (guardBroken == true || exhausted == true)
            {
                health.ApplyDamage(info.amount);
                Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.GuardBreak, ShieldPoint());
                Kneel.Audio.Sfx.PlayFlat(Kneel.Audio.SfxId.PlayerHurt);
                StartHitStun(settings.staggerDuration, "GuardBreak");
                HitStop.Freeze(settings.hitStop * weight);
                Shake(settings.hitShake * 2f * weight);
                Shove(info, 1f);
                return;
            }

            LastBlockHitTime = Time.time;
            float taken = info.amount * (1f - settings.blockDamageReduction);
            health.ApplyDamage(taken);
            HitSpark.Spawn(ShieldPoint(), toAttacker, new Color(0.8f, 0.85f, 1f), Mathf.RoundToInt(10 * weight));
            Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.Block, ShieldPoint(), Mathf.Clamp(0.8f + 0.2f * weight, 0.6f, 1.2f));
            animator.CrossFadeInFixedTime("BlockHit", 0.05f, upperBodyLayer, 0f);
            HitStop.Freeze(settings.hitStop * weight);
            Shake(settings.hitShake * 0.6f * weight);
            Shove(info, settings.blockShoveMultiplier);
            return;
        }

        bool poiseBroken = Poise.ApplyDamage(info.poiseDamage);
        health.ApplyDamage(info.amount);
        CombatPresence.NoteBlow();
        Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.HitFlesh, transform.position + Vector3.up * 1.2f, Mathf.Clamp(0.7f + 0.3f * weight, 0.6f, 1.2f));
        if (IsDead == false)
        {
            Kneel.Audio.Sfx.PlayFlat(Kneel.Audio.SfxId.PlayerHurt);
        }

        HitStop.Freeze(settings.hitStop * weight);
        Shove(info, 1f);

        // Forced to kneel: that replaces any stagger or flinch.
        if (info.kneelTime > 0f)
        {
            Shake(settings.hitShake * 1.5f * weight);
            StartKneel(info.kneelTime);
            return;
        }

        // Knocked flat: that replaces them too.
        if (info.knockdown == true)
        {
            Shake(settings.hitShake * 2f * weight);
            Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.BodyFall, transform.position);
            StartKnockdown(info.direction, info.fling, info.holdTime, info.holder);
            return;
        }

        if (poiseBroken == true)
        {
            StartHitStun(settings.staggerDuration, "GuardBreak");
            Shake(settings.hitShake * 2f * weight);
            return;
        }

        Shake(settings.hitShake * 1.5f * weight);

        // Poise held: a committed action (swing, draw, sheathe, roll) carries on through the hit.
        if (IsInCommittedAction == false)
        {
            StartHitStun(settings.hitStunDuration, "HitReact");
        }
    }

    // Moves the player `distance` metres along `direction` over the shove time, as a blow's shove does (the Master's
    // transition: the floor's ring).
    public void Push(Vector3 direction, float distance)
    {
        direction.y = 0f;
        if (distance <= 0f || direction.sqrMagnitude < 0.0001f || IsDead == true)
        {
            return;
        }

        shoveLeft = distance;
        shoveVelocity = direction.normalized * Mathf.Max(distance / settings.impactShoveTime, 8f);
        shoving = true;
        shoveExact = true;
    }

    // A heavy blow physically moves the player, guard or no guard.
    private void Shove(DamageInfo info, float multiplier)
    {
        if (info.impact <= 0f || IsDead == true)
        {
            return;
        }

        shoveLeft = info.impact * settings.impactShove * multiplier;
        shoveVelocity = info.direction * (shoveLeft / settings.impactShoveTime);
        shoving = true;
    }

    private void UpdateShove()
    {
        if (shoving == false || Time.deltaTime <= 0f)
        {
            return;
        }

        // A roll, a jump or an ability out of the shove takes over the movement.
        if (State == CombatState.Dodging || State == CombatState.Casting || airborne == true)
        {
            shoving = false;
            return;
        }

        if (shoveLeft <= 0f)
        {
            // A scripted push (and a knockdown's fling) stops dead where it should: one frame of zero velocity, or the
            // movement carries on at the push's speed until its deceleration catches up (5 m pushed became 15).
            if (shoveExact == true)
            {
                shoveExact = false;
                movement.forcedVelocity = Vector3.zero;
                return;
            }

            shoving = false;
            movement.forcedVelocity = null;
            return;
        }

        // By distance rather than time, so a slow frame can't shorten it.
        float step = Mathf.Min(shoveLeft, shoveVelocity.magnitude * Time.deltaTime);
        shoveLeft -= step;
        movement.forcedVelocity = shoveVelocity.normalized * (step / Time.deltaTime);
    }

    // A swing, bash, drink, draw, sheathe, roll or cast under way (stamina doesn't refill through one).
    public bool IsInCommittedAction => State == CombatState.Attacking
        || State == CombatState.Bashing
        || State == CombatState.Drinking
        || State == CombatState.Drawing
        || State == CombatState.Sheathing
        || State == CombatState.Dodging
        || State == CombatState.Casting;

    private void SyncPoiseSettings()
    {
        Poise.maxPoise = settings.maxPoise;
        Poise.regenDelay = settings.poiseRegenDelay;
        Poise.regenRate = settings.poiseRegenRate;
    }

    // Health reached zero. Everything stops; the scene decides what happens next (see OnDied).
    private void Die()
    {
        if (IsDead == true)
        {
            return;
        }

        Kneel.Audio.Sfx.PlayFlat(Kneel.Audio.SfxId.PlayerDeath);
        Kneel.Audio.Sfx.Play(Kneel.Audio.SfxId.BodyFall, transform.position);

        if (State == CombatState.Dodging || State == CombatState.Casting)
        {
            EndForcedMotion();
        }

        InterruptCast();

        if (IsHeld == true)
        {
            movement.enabled = true;
            RevealHidden();
            var controller = GetComponent<CharacterController>();
            if (controller != null)
            {
                controller.enabled = true;
            }
        }

        StopAirborne();
        potions?.ShowInHand(false);
        equipment.SwordHitbox.End();
        attackQueued = false;
        IsBlocking = false;
        SetState(CombatState.Dead);

        upperBodyTarget = 0f;
        upperBodyWeight = 0f;
        fullBodyTarget = 1f;
        fullBodyWeight = 1f;
        animator.CrossFadeInFixedTime("Death", 0.1f, fullBodyLayer, 0f);

        OnDied?.Invoke();
    }

    private void StartHitStun(float duration, string reaction)
    {
        // The killing blow already switched to Dead (health's OnDepleted fires inside ApplyDamage).
        if (IsDead == true)
        {
            return;
        }

        if (State == CombatState.Dodging)
        {
            // Caught in the roll's vulnerable tail.
            EndForcedMotion();
            animator.CrossFadeInFixedTime("Locomotion", 0.1f, 0);
        }
        else if (State == CombatState.Casting)
        {
            EndForcedMotion();
        }

        InterruptCast();
        StopAirborne();
        potions?.ShowInHand(false);
        equipment.SwordHitbox.End();
        attackQueued = false;
        IsBlocking = false;

        // A draw or sheathe cut short keeps whatever the hands were holding at that moment.
        SetState(CombatState.HitStun);
        stunDuration = duration;
        fullBodyTarget = 1f;
        fullBodyWeight = 1f;
        animator.CrossFadeInFixedTime(reaction, 0.05f, fullBodyLayer, 0f);
    }

    private void UpdateHitStun()
    {
        if (stateTime < stunDuration)
        {
            return;
        }

        fullBodyTarget = 0f;

        if (equipment.SwordInHand == true)
        {
            SetState(CombatState.Armed);
            upperBodyTarget = 1f;
            animator.CrossFadeInFixedTime("ArmedIdle", 0.15f, upperBodyLayer);
        }
        else
        {
            SetState(CombatState.Sheathed);
            upperBodyTarget = 0f;
        }
    }

    // --- Forced kneel ---

    // Down to one knee in kneelDownTime, held until `duration` has passed since the start, then up in kneelUpTime.
    // Nothing lands meanwhile (IsInvulnerable) and the player can't act.
    private void StartKneel(float duration)
    {
        if (IsDead == true)
        {
            return;
        }

        if (State == CombatState.Dodging)
        {
            movement.forcedVelocity = null;
            SetEnemyCollision(true);
            animator.CrossFadeInFixedTime("Locomotion", 0.1f, 0);
        }
        else if (State == CombatState.Casting)
        {
            EndForcedMotion();
        }

        InterruptCast();
        StopAirborne();
        potions?.ShowInHand(false);
        equipment.SwordHitbox.End();
        attackQueued = false;
        IsBlocking = false;
        blockHeld = false;

        SetState(CombatState.Kneeling);
        kneelDuration = Mathf.Max(duration, settings.kneelDownTime + settings.kneelUpTime);
        kneelPhase = 0;
        upperBodyTarget = 0f;
        upperBodyWeight = 0f;
        fullBodyTarget = 1f;
        fullBodyWeight = 1f;
        animator.CrossFadeInFixedTime("KneelDown", 0.08f, fullBodyLayer, 0f);
        OnForcedKneel?.Invoke(duration);
    }

    private void UpdateKneeling()
    {
        if (kneelPhase == 0 && stateTime >= settings.kneelDownTime)
        {
            kneelPhase = 1;
            animator.CrossFadeInFixedTime("KneelIdle", 0.12f, fullBodyLayer);
        }

        if (kneelPhase == 1 && stateTime >= kneelDuration - settings.kneelUpTime)
        {
            kneelPhase = 2;
            animator.CrossFadeInFixedTime("KneelUp", 0.1f, fullBodyLayer, 0f);
        }

        if (kneelPhase == 2 && stateTime >= kneelDuration)
        {
            fullBodyTarget = 0f;
            animator.CrossFadeInFixedTime("Locomotion", 0.2f, 0);
            if (equipment.SwordInHand == true)
            {
                SetState(CombatState.Armed);
                upperBodyTarget = 1f;
                animator.CrossFadeInFixedTime("ArmedIdle", 0.15f, upperBodyLayer);
            }
            else
            {
                SetState(CombatState.Sheathed);
            }
        }
    }

    // --- Knockdown ---

    // 0: held in a grab (hidden, riding the holder); 1: flung and down (invulnerable); 2: getting up.
    private int knockdownPhase;
    private float knockdownPhaseStart;
    private float knockdownHold;
    private Transform knockdownHolder;
    private Vector3 knockdownDirection;
    private float knockdownFling;
    private Renderer[] hiddenRenderers;

    // Flat on the floor: `fling` metres along `direction` (after `holdTime` s inside `holder`, for a grab), down
    // knockdownDownTime, then up over knockdownUpTime. A roll cuts the get-up short after knockdownRollAfter.
    private void StartKnockdown(Vector3 direction, float fling, float holdTime, Transform holder)
    {
        if (IsDead == true)
        {
            return;
        }

        if (State == CombatState.Dodging || State == CombatState.Casting)
        {
            SetEnemyCollision(true);
        }

        InterruptCast();
        movement.forcedVelocity = null;
        shoving = false;
        StopAirborne();
        potions?.ShowInHand(false);
        equipment.SwordHitbox.End();
        attackQueued = false;
        IsBlocking = false;
        blockHeld = false;

        SetState(CombatState.Knockdown);
        direction.y = 0f;
        knockdownDirection = direction.sqrMagnitude > 0.01f ? direction.normalized : -transform.forward;
        knockdownFling = Mathf.Max(0f, fling);
        knockdownHold = Mathf.Max(0f, holdTime);
        knockdownHolder = holder;
        upperBodyTarget = 0f;
        upperBodyWeight = 0f;
        fullBodyTarget = 1f;
        fullBodyWeight = 1f;
        OnKnockedDown?.Invoke();

        if (knockdownHold > 0f && holder != null)
        {
            // Inside the fist: hidden, riding it, out of the physics.
            knockdownPhase = 0;
            knockdownPhaseStart = Time.time;
            var controller = GetComponent<CharacterController>();
            if (controller != null)
            {
                controller.enabled = false;
            }

            movement.enabled = false;
            hiddenRenderers = System.Array.FindAll(GetComponentsInChildren<Renderer>(), r => r.enabled);
            foreach (Renderer r in hiddenRenderers)
            {
                r.enabled = false;
            }

            return;
        }

        BeginKnockdownFall();
    }

    private void BeginKnockdownFall()
    {
        knockdownPhase = 1;
        knockdownPhaseStart = Time.time;
        // Facing the blow, falling back along it.
        transform.rotation = Quaternion.LookRotation(-knockdownDirection);
        animator.SetFloat("KnockdownSpeed", settings.knockdownFallClip / Mathf.Max(settings.knockdownDownTime, 0.1f));
        animator.CrossFadeInFixedTime("KnockdownFall", 0.06f, fullBodyLayer, 0f);
        if (knockdownFling > 0f)
        {
            shoveLeft = knockdownFling;
            shoveVelocity = knockdownDirection * settings.knockdownFlingSpeed;
            shoving = true;
            shoveExact = true;
        }
    }

    private void UpdateKnockdown()
    {
        if (knockdownPhase == 0)
        {
            if (knockdownHolder != null)
            {
                Vector3 at = knockdownHolder.position;
                transform.position = new Vector3(at.x, Mathf.Max(at.y - 1f, transform.position.y), at.z);
            }

            if (Time.time - knockdownPhaseStart < knockdownHold && knockdownHolder != null)
            {
                return;
            }

            // Out of the fist, back on the floor where it let go.
            if (Physics.Raycast(transform.position + Vector3.up * 2f, Vector3.down, out RaycastHit ground, 12f, LayerMask.GetMask("Default", "Ground", "Obstacles"), QueryTriggerInteraction.Ignore))
            {
                transform.position = ground.point + Vector3.up * 0.05f;
            }

            var controller = GetComponent<CharacterController>();
            if (controller != null)
            {
                controller.enabled = true;
            }

            movement.enabled = true;
            RevealHidden();
            BeginKnockdownFall();
            return;
        }

        float t = Time.time - knockdownPhaseStart;
        if (knockdownPhase == 1 && t >= settings.knockdownDownTime)
        {
            knockdownPhase = 2;
            knockdownPhaseStart = Time.time;
            animator.SetFloat("KnockdownSpeed", settings.knockdownUpClip / Mathf.Max(settings.knockdownUpTime, 0.1f));
            animator.CrossFadeInFixedTime("KnockdownUp", 0.15f, fullBodyLayer, settings.knockdownUpClipStart);
            return;
        }

        if (knockdownPhase != 2)
        {
            return;
        }

        // A roll out of the get-up, once it's under way.
        bool roll = t >= settings.knockdownRollAfter && Time.time - dodgeRequestTime <= settings.dodgeBufferTime;
        if (roll == false && t < settings.knockdownUpTime)
        {
            return;
        }

        fullBodyTarget = 0f;
        animator.CrossFadeInFixedTime("Locomotion", 0.2f, 0);
        if (equipment.SwordInHand == true)
        {
            SetState(CombatState.Armed);
            upperBodyTarget = 1f;
            animator.CrossFadeInFixedTime("ArmedIdle", 0.15f, upperBodyLayer);
        }
        else
        {
            SetState(CombatState.Sheathed);
        }

        if (roll == true)
        {
            fullBodyWeight = 0f;
            dodgeRequestTime = -999f;
            StartDodge();
        }
    }

    private void RevealHidden()
    {
        if (hiddenRenderers == null)
        {
            return;
        }

        foreach (Renderer r in hiddenRenderers)
        {
            if (r != null)
            {
                r.enabled = true;
            }
        }

        hiddenRenderers = null;
    }

    // --- Shared ---

    private void ApplyMovementRules()
    {
        float moveMultiplier = 1f;
        bool rotationLocked = false;
        bool sprintBlocked = false;
        bool jumpBlocked = false;

        switch (State)
        {
            case CombatState.Attacking:
                moveMultiplier = 0f;
                rotationLocked = stateTime > settings.attackTurnWindow;
                sprintBlocked = true;
                jumpBlocked = true;
                break;
            case CombatState.Bashing:
                moveMultiplier = 0f;
                rotationLocked = stateTime > settings.attackTurnWindow;
                sprintBlocked = true;
                jumpBlocked = true;
                break;
            case CombatState.Drinking:
                moveMultiplier = settings.drinkMoveMultiplier;
                sprintBlocked = true;
                jumpBlocked = true;
                break;
            case CombatState.HitStun:
            case CombatState.Kneeling:
            case CombatState.Knockdown:
            case CombatState.Dead:
                moveMultiplier = 0f;
                rotationLocked = true;
                sprintBlocked = true;
                jumpBlocked = true;
                break;
            case CombatState.Drawing:
            case CombatState.Sheathing:
                sprintBlocked = true;
                break;
            case CombatState.Dodging:
                rotationLocked = true;
                sprintBlocked = true;
                jumpBlocked = true;
                break;
            case CombatState.Casting:
                moveMultiplier = currentCast != null ? currentCast.MoveMultiplier : 0f;
                rotationLocked = currentCast == null || currentCast.RotationLocked;
                sprintBlocked = true;
                jumpBlocked = true;
                break;
        }

        if (IsBlocking == true)
        {
            moveMultiplier = settings.blockMoveMultiplier;
            sprintBlocked = true;
            jumpBlocked = true;
        }

        if (Time.time < slowUntil)
        {
            moveMultiplier *= slowSpeed;
        }

        if (IsRestricted == true)
        {
            moveMultiplier *= RestrictedSpeed;
            sprintBlocked = true;
            jumpBlocked = true;
        }

        // Winded in a fight: no sprint until he's got his breath back.
        if (Stamina.Winded == true || Stamina.Empty == true)
        {
            sprintBlocked = true;
        }

        movement.moveSpeedMultiplier = moveMultiplier;
        movement.rotationLocked = rotationLocked;
        movement.sprintBlocked = sprintBlocked;
        movement.jumpBlocked = jumpBlocked;
    }

    private void UpdateLayerWeights()
    {
        // Snap into actions quickly, ease back out.
        float fullSpeed = fullBodyTarget > fullBodyWeight ? 12f : 5f;
        fullBodyWeight = Mathf.MoveTowards(fullBodyWeight, fullBodyTarget, fullSpeed * Time.deltaTime);
        upperBodyWeight = Mathf.MoveTowards(upperBodyWeight, upperBodyTarget, 6f * Time.deltaTime);

        animator.SetLayerWeight(fullBodyLayer, fullBodyWeight);
        animator.SetLayerWeight(upperBodyLayer, upperBodyWeight);
    }

    // Centre of the shield in hand, for the bash and for block and parry sparks.
    private Vector3 ShieldPoint()
    {
        if (equipment.ShieldInHand == true && equipment.ShieldRenderer != null)
        {
            return equipment.ShieldRenderer.bounds.center;
        }

        return transform.position + transform.forward * 0.5f + Vector3.up * 1.2f;
    }

    private void Shake(float strength)
    {
        if (playerCamera != null)
        {
            playerCamera.AddShake(strength, 0.18f);
        }
    }

    private void OnEnable()
    {
        controls.Character.Draw.Enable();
        controls.Character.Strike.Enable();
        controls.Character.HeavyAttack.Enable();
        controls.Character.Heal.Enable();
        controls.Character.Block.Enable();
        controls.Character.Dodge.Enable();
    }

    private void OnDisable()
    {
        controls.Character.Draw.Disable();
        controls.Character.Strike.Disable();
        controls.Character.HeavyAttack.Disable();
        controls.Character.Heal.Disable();
        controls.Character.Block.Disable();
        controls.Character.Dodge.Disable();

        // Never leave the layer collision switched off if disabled mid-roll, or the fall overridden mid-plunge.
        SetEnemyCollision(true);
        if (movement != null)
        {
            movement.forcedVelocity = null;
            movement.forcedVerticalVelocity = null;
        }
    }
}
