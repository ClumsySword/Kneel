using UnityEngine;

// Kael's stamina, which only counts in a fight (CombatPresence). Out of one he sprints, rolls and swings freely
// and it refills at once (owner, 2026-12-15). In one, swings, rolls, the bash and sprinting spend it, a blocked
// hit drains it, and the raised guard slows its refill (the ten-pager's held block). An action is allowed while
// any is left (it can take him to zero); with none it's refused. Run dry, he's winded: no sprint until it's back to
// staminaWindedUntil, and a blow on his empty guard breaks it.
//
// No bar (diegetic UI): PlayerLantern dims and gutters with Strain, sputters on a refused action, and
// PlayerShieldPose lets the raised shield sag below half. PlayerCombat owns it (added at runtime if missing) and
// numbers are in PlayerCombatSettings ("Stamina Info").
[DefaultExecutionOrder(-11)]
public class PlayerStamina : MonoBehaviour
{
    private PlayerCombatSettings settings;
    private PlayerCombat combat;
    private PlayerMovement movement;
    private float lastSpend = -999f;
    private bool ranDry;

    public float Current { get; private set; }
    public float Max => settings != null ? settings.maxStamina : 100f;
    public float Fraction => Max > 0f ? Current / Max : 1f;
    public bool InCombat { get; private set; }

    // Nothing left in a fight.
    public bool Empty => InCombat && Current <= 0f;

    // Ran dry and not yet back to staminaWindedUntil.
    public bool Winded => InCombat && ranDry;

    // 0 when fresh (or out of a fight), 1 when empty: what the lantern and the shield show.
    public float Strain => InCombat ? 1f - Fraction : 0f;

    // The last time an action was refused for want of stamina (the lantern sputters).
    public float LastRefusedTime { get; private set; } = -999f;

    // For scripted tests and dev tools: stamina never runs down.
    [System.NonSerialized]
    public bool devInfinite;

    public void Init(PlayerCombatSettings combatSettings, PlayerCombat owner, PlayerMovement playerMovement)
    {
        settings = combatSettings;
        combat = owner;
        movement = playerMovement;
        Current = Max;
    }

    // Spends `cost` for an action. Out of a fight it's free; in one it needs something left.
    public bool TrySpend(float cost)
    {
        if (InCombat == false || devInfinite == true || cost <= 0f)
        {
            return true;
        }

        if (Current <= 0f)
        {
            LastRefusedTime = Time.time;
            return false;
        }

        Drain(cost);
        return true;
    }

    // Takes stamina without asking (sprinting, a blocked hit). Does nothing out of a fight.
    public void Drain(float amount)
    {
        if (InCombat == false || devInfinite == true || amount <= 0f)
        {
            return;
        }

        Current = Mathf.Max(0f, Current - amount);
        lastSpend = Time.time;
        if (Current <= 0f)
        {
            ranDry = true;
        }
    }

    private void Update()
    {
        if (settings == null)
        {
            return;
        }

        InCombat = combat != null && combat.IsDead == false && CombatPresence.PlayerInCombat(transform.position);

        if (InCombat == false)
        {
            Current = Max;
            ranDry = false;
            return;
        }

        Current = Mathf.Min(Current, Max);

        if (movement != null && movement.IsSprinting == true)
        {
            Drain(settings.staminaSprint * Time.deltaTime);
            return;
        }

        // Nothing comes back mid-swing or mid-roll: the delay runs from the end of the action.
        if (combat != null && combat.IsInCommittedAction == true)
        {
            lastSpend = Time.time;
            return;
        }

        float delay = ranDry ? settings.staminaEmptyDelay : settings.staminaRegenDelay;
        if (Time.time - lastSpend >= delay)
        {
            float rate = settings.staminaRegenRate * (combat != null && combat.IsBlocking ? settings.staminaBlockRegen : 1f);
            Current = Mathf.Min(Max, Current + rate * Time.deltaTime);
        }

        if (ranDry == true && Current >= settings.staminaWindedUntil)
        {
            ranDry = false;
        }
    }
}
