using System;
using UnityEngine;
using UnityEngine.Serialization;

// Timings for one swing, in seconds of the clip at attackSpeed 1. Defaults were measured from the
// sword-tip speed of each clip on the Knight (hit window = fastest part of the swing).
[Serializable]
public class AttackDefinition
{
    public string stateName;

    public float damage;

    // Poise knocked off the target (see Poise).
    public float poiseDamage;

    public float hitStart;

    public float hitEnd;

    // From here a (buffered) click chains into the next swing.
    public float comboWindow;

    // Swing is over and control returns.
    public float recoveryEnd;

    // Forward step into the swing, in metres, taken lunge time into the clip.
    public float lunge;

    public float lungeTime;

    // Breaks a raised guard outright (Ember Strike, see DamageInfo.breaksGuard).
    public bool breaksGuard;

    // How much heavier than a normal blow it lands (see DamageInfo.impact): more hit-stop and shake.
    public float impact;
}

// Tuning values for PlayerCombat. Kept in an asset so edits made during Play mode are saved.
[CreateAssetMenu(fileName = "PlayerCombatSettings", menuName = "Kneel/Player Combat Settings")]
public class PlayerCombatSettings : ScriptableObject
{
    [Header("Attack Info")]
    public AttackDefinition[] attacks =
    {
        new AttackDefinition { stateName = "Slash1", damage = 12f, poiseDamage = 20f, hitStart = 0.5f, hitEnd = 0.66f, comboWindow = 0.66f, recoveryEnd = 0.95f, lunge = 0.5f },
        new AttackDefinition { stateName = "Slash2", damage = 20f, poiseDamage = 35f, hitStart = 0.66f, hitEnd = 0.92f, comboWindow = 0.95f, recoveryEnd = 1.25f, lunge = 0.5f },
    };

    // Q. Slow, committed roundhouse outside the combo: long wind-up, heavy damage, breaks poise.
    // Its comboWindow is unused (it never chains).
    public AttackDefinition heavyAttack = new AttackDefinition
    {
        stateName = "HeavyAttack", damage = 35f, poiseDamage = 70f, hitStart = 1.28f, hitEnd = 1.45f, comboWindow = 99f, recoveryEnd = 1.9f, lunge = 1f, lungeTime = 0.7f,
    };

    // Any attack started in the air. Clip starts at the jump's apex. Moves at airAttackCarry while falling,
    // and its lunge is the slide into the impact crouch once landed.
    public AttackDefinition airAttack = new AttackDefinition
    {
        stateName = "AirAttack", damage = 25f, poiseDamage = 45f, hitStart = 0.37f, hitEnd = 0.56f, comboWindow = 99f, recoveryEnd = 1.25f, lunge = 0.4f, lungeTime = 0.5f,
    };

    // Damage multiplier against a staggered target (e.g. after a parry).
    public float criticalMultiplier = 1.5f;

    // A click this long before the combo window opens is remembered.
    public float comboBufferTime = 0.3f;

    // Seconds into a swing before turning locks, so you can still line it up.
    public float attackTurnWindow = 0.15f;

    // Speed of the swing animations.
    [Range(0.5f, 2f)]
    public float attackSpeed = 1f;

    // Q pressed during another action fires when that action ends, if within this long.
    public float heavyBufferTime = 0.5f;

    [Header("Air Attack Info")]
    // Clip-seconds of hang at the top before the plunge starts.
    public float airPlungeTime = 0.25f;

    // Clip-seconds at which the clip's feet touch down. The plunge is timed to land here.
    public float airLandTime = 0.5f;

    // Slowest the plunge falls. Faster when needed to land on time.
    public float airPlungeSpeed = 3f;

    // Forward speed while in the air during the attack. The clip covers about 3.2 m/s from apex to touchdown.
    public float airAttackCarry = 3.2f;

    public float airLandShake = 0.15f;

    [Header("Draw Info")]
    [Range(0.5f, 2.5f)]
    public float drawSpeed = 1.3f;

    // Seconds into the draw (Draw1 then Draw2) when the hand closes on the hilt.
    public float drawGrabTime = 0.32f;

    public float drawDuration = 1.2f;

    // Seconds into the sheathe (Sheath1 then Sheath2) when the sword is let go in the scabbard.
    public float sheathReleaseTime = 1.03f;

    public float sheathDuration = 1.7f;

    [Header("Draw Pose Info")]
    // PlayerDrawPose's IK over the draw and sheathe clips. Times are clip-seconds, like drawGrabTime.
    // Draw: both hands start for the hilt and the shield's rim here, and close on them at drawGrabTime.
    public float drawReachStart = 0.08f;

    // Then the sword comes straight out along the scabbard, this far over this long (about as far as the right arm
    // reaches up that line; past it the hand would fall short of the blade)...
    public float drawPullTime = 0.25f;

    public float drawPullDistance = 0.5f;

    // ...and the clip takes the hand back over this long.
    public float drawHandBackTime = 0.25f;

    // Sheathe: the hand brings the tip to the scabbard's mouth from here, and the sword is pushed home from
    // sheathInsertStart to sheathReleaseTime.
    public float sheathEnterStart = 0.55f;

    public float sheathInsertStart = 0.8f;

    // After the release, the clip takes the hand back over this long.
    public float sheathLetGoTime = 0.25f;

    // Real seconds for an item to ease into the hand socket once taken.
    public float swordSettleTime = 0.08f;

    public float shieldSettleTime = 0.3f;

    // The shield's way on and off the back, which never passes through the body: the left hand goes up the outside
    // of the arm to a point over the shoulder (shieldHandOver), down behind it to the shield's top rim, lifts the
    // shield straight up off the back (shieldLift), carries it over the shoulder in an arc (shieldArc) to stand beside
    // it facing out (shieldBesideShoulder), and only there takes it into the grip. The sheathe runs it backwards.
    // Offsets are in the player's space (x right, y up, z forward), from the shield's pose on the back and from the
    // left shoulder. Times are clip-seconds.
    public float shieldReachStart = 0f;

    public float shieldHandUpTime = 0.14f;

    public float shieldGrabTime = 0.3f;

    public float shieldLiftedTime = 0.42f;

    public float shieldOverTime = 0.62f;

    // After the shield is in the grip (or on the back), the clip takes the hand back over this long.
    public float shieldHandBackTime = 0.25f;

    public float shieldStowStart = 0.3f;

    public float shieldStowSideTime = 0.5f;

    public float shieldStowLiftTime = 0.7f;

    public float shieldStowDoneTime = 0.85f;

    public Vector3 shieldHandOver = new Vector3(-0.12f, 0.3f, 0f);

    public Vector3 shieldLift = new Vector3(-0.12f, 0.14f, -0.04f);

    public Vector3 shieldBesideShoulder = new Vector3(-0.32f, -0.08f, 0.1f);

    public float shieldArc = 0.1f;

    // The left arm is 0.55 m from shoulder to wrist: wherever the path would take the rim further than this from the
    // shoulder, the shield is drawn back in, so the hand keeps hold of it rather than reaching after it.
    public float shieldMaxReach = 0.5f;

    // How far the right hand's goal turns to the hilt's grip (1 = exactly the hand socket's pose).
    [Range(0f, 1f)]
    public float drawHandRotationWeight = 1f;

    // How far the left hand turns to the shield's rim (0 = it keeps the clip's hand turn).
    [Range(0f, 1f)]
    public float shieldReachRotationWeight = 0f;

    // The right elbow's hint in the player's space while it reaches for the hilt: out to the side for the cross-draw.
    public Vector3 drawElbowHint = new Vector3(0.45f, 1.05f, 0.1f);

    // The left elbow's hint, as an offset (player space) from halfway along the shoulder-to-hand line: out to the side
    // and a little forward, so the elbow opens outward wherever the hand is, over the shoulder or beside it.
    public Vector3 shieldReachElbowHint = new Vector3(-0.3f, -0.05f, 0.12f);

    [Header("Back Draw Items")]
    // The back draw/sheathe clips (BackDraw / BackSheath) carry the motion. The shield's path relative to the left hand
    // socket is baked with them, one pose per clip frame (written by Kneel/Animation/Build Back Draw Clips):
    // draw: from backDrawShieldFirstFrame (the hand closes overhand on its top rim behind the shoulder) it rides the
    // rim hold up and over the shoulder, is tossed up and caught in the grip; sheathe: the reverse, from frame 0 until
    // it's let go onto the back at backShieldReleaseTime.
    public float backClipFps = 30f;

    public int backDrawShieldFirstFrame = 11;

    public Vector3[] backDrawShieldPositions = new Vector3[0];

    public Quaternion[] backDrawShieldRotations = new Quaternion[0];

    public Vector3[] backSheathShieldPositions = new Vector3[0];

    public Quaternion[] backSheathShieldRotations = new Quaternion[0];

    public float backShieldReleaseTime = 0.833f;

    // Real seconds for the shield to ease the last bit onto its back socket.
    public float backShieldStowSettleTime = 0.06f;

    [Header("Dodge Info")]
    // Distance covered by a full roll.
    public float dodgeDistance = 3f;

    // Total roll time, including getting back up. The roll animation is sped up to fit.
    public float dodgeDuration = 0.85f;

    // Invulnerable between these times into the roll (roughly frames 4-13 at 30 fps, per the Combat Roll spec).
    public float dodgeInvulnerableStart = 0.07f;

    public float dodgeInvulnerableEnd = 0.43f;

    // A roll pressed this long before the current action ends is performed when it does.
    public float dodgeBufferTime = 0.35f;

    // Roll through enemies instead of colliding with them (Souls-style). Open design question.
    public bool dodgeThroughEnemies = false;

    // Fraction of the roll distance covered over normalized roll time, measured from the root motion
    // of the trimmed "Stand To Roll" clip so the body and the translation stay in sync.
    public AnimationCurve dodgeTravelCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.071f, 0.079f), new Keyframe(0.143f, 0.182f), new Keyframe(0.214f, 0.286f),
        new Keyframe(0.286f, 0.39f), new Keyframe(0.357f, 0.494f), new Keyframe(0.429f, 0.591f), new Keyframe(0.5f, 0.682f),
        new Keyframe(0.571f, 0.772f), new Keyframe(0.643f, 0.847f), new Keyframe(0.714f, 0.912f), new Keyframe(0.786f, 0.958f),
        new Keyframe(0.857f, 0.985f), new Keyframe(0.929f, 0.997f), new Keyframe(1f, 1f));

    [Header("Block Info")]
    [Range(0f, 1f)]
    public float blockMoveMultiplier = 0.5f;

    // Fraction of damage the shield absorbs.
    [Range(0f, 1f)]
    public float blockDamageReduction = 0.8f;

    // Fraction of a hit's poise damage that still gets through the shield. Running out is a guard break.
    [Range(0f, 1f)]
    public float blockPoiseMultiplier = 0.5f;

    // Hits from within this angle of where you face can be blocked or parried.
    public float blockAngle = 70f;

    [Header("Parry Info")]
    // The first moments of a fresh block press parry instead of block.
    public float parryWindow = 0.2f;

    // Pressing block again within this time of the last press gives no parry window.
    public float parryCooldown = 0.4f;

    [Header("Shield Pose Info")]
    // The raised shield's centre in the player's space (x right, y up, z forward). The left arm is posed by IK
    // (PlayerShieldPose) so the shield sits here facing the crosshair.
    public Vector3 guardOffset = new Vector3(-0.1f, 1.2f, 0.55f);

    // Degrees the shield face tilts up from vertical.
    public float guardTilt = 10f;

    // Furthest the shield turns toward the crosshair away from the body's facing, in degrees.
    public float guardMaxAimYaw = 40f;

    public float guardRaiseTime = 0.1f;

    public float guardLowerTime = 0.15f;

    // Where the left elbow points, in the player's space. Keeps it low and out instead of flaring up.
    public Vector3 elbowHint = new Vector3(-0.45f, 1f, 0.1f);

    // Blocking a hit knocks the shield back and up, then it settles.
    public float blockHitRecoil = 0.12f;

    public float blockHitTilt = 15f;

    public float blockHitPoseTime = 0.15f;

    // A parry punches the shield out and sweeps it outward, knocking the blade aside.
    public float parryPush = 0.2f;

    public float parrySweep = 35f;

    public float parryChestTwist = 8f;

    public float parryPoseTime = 0.25f;

    // How long Kael reels when an enemy parries his swing (PlayerCombat.Deflect).
    public float deflectStun = 0.5f;

    [Header("Shield Bash Info")]
    // Block + left click. Wind-up, thrust (hits during it) and recovery, in seconds.
    public float bashWindup = 0.08f;

    public float bashThrust = 0.12f;

    public float bashRecover = 0.25f;

    // Shield drawn in during the wind-up, then driven out to bashReach (z in the player's space).
    public float bashPullBack = 0.08f;

    public float bashReach = 0.85f;

    // Chest coil during the wind-up and forward lean during the thrust, in degrees.
    public float bashCoil = 10f;

    public float bashLean = 15f;

    // Forward step with the thrust, in metres.
    public float bashLunge = 0.5f;

    // Hit sphere around the front of the shield.
    public float bashRadius = 0.55f;

    // No damage (owner, 2026-12-15): the bash opens a guard or a wind-up, the sword does the hurting.
    public float bashDamage = 0f;

    // Light on its own; the bash's value is interrupting wind-ups (DamageInfo.interrupts).
    public float bashPoiseDamage = 25f;

    public float bashShake = 0.12f;

    // After a bash lands on someone, further bashes on them only clang off for this long, so a bash can't be
    // repeated into a stagger that never ends.
    public float bashRepeatImmunity = 4f;

    public float BashDuration => bashWindup + bashThrust + bashRecover;

    [Header("Stamina Info")]
    // Only in a fight (CombatPresence): out of one, Kael runs, rolls and swings freely and it refills at once.
    public float maxStamina = 100f;

    // Refill per second, after staminaRegenDelay since the last spend (staminaEmptyDelay if it ran dry).
    public float staminaRegenRate = 38f;

    public float staminaRegenDelay = 0.55f;

    public float staminaEmptyDelay = 1.2f;

    // Holding the guard up slows the refill to this fraction (the ten-pager: a held guard costs stamina).
    public float staminaBlockRegen = 0.35f;

    // Once run dry he's winded until it's back to this much: no sprinting till then.
    public float staminaWindedUntil = 30f;

    public float staminaLight = 14f;

    public float staminaHeavy = 26f;

    public float staminaAir = 16f;

    public float staminaBash = 24f;

    public float staminaRoll = 20f;

    // Per second while sprinting in a fight.
    public float staminaSprint = 12f;

    // A blocked hit costs its poise damage times this. A hit on a guard with nothing left breaks it.
    public float staminaBlockHit = 0.8f;

    // Diegetic tells: the lantern dims and gutters as stamina drops, and the raised shield sags when below half.
    public float staminaLanternDim = 0.7f;

    public float staminaGuardSag = 0.12f;

    public float staminaGuardSagTilt = 14f;

    [Header("Potion Info")]
    // Health restored by one potion.
    public float potionHeal = 40f;

    // Playback speed of the drinking clip.
    [Range(0.5f, 3f)]
    public float drinkSpeed = 1.5f;

    // Clip-seconds when the bottle is at the lips (the heal lands here) and when the arm is back down.
    public float drinkSipTime = 2f;

    public float drinkDuration = 3.75f;

    // Walking speed while drinking.
    [Range(0f, 1f)]
    public float drinkMoveMultiplier = 0.4f;

    // The clip's hand stops short of the mouth, so IK carries the bottle to the lips between these clip-seconds:
    // blending in from raise start to at-mouth, held, then out from lower start to lowered.
    public float drinkRaiseStart = 0.9f;

    public float drinkAtMouth = 1.6f;

    public float drinkLowerStart = 2.5f;

    public float drinkLowered = 3.2f;

    // The lips relative to the head bone, and where the bottle's base sits relative to its neck at the lips
    // (both in the player's space), so it tips up to pour.
    public Vector3 drinkMouthOffset = new Vector3(0f, -0.1f, 0.19f);

    public Vector3 drinkBottleBase = new Vector3(-0.1f, 0.07f, 0.12f);

    public Vector3 drinkElbowHint = new Vector3(-0.3f, 1.15f, 0.05f);

    [Header("Feel Info")]
    public float hitStop = 0.06f;

    public float parryHitStop = 0.12f;

    public float hitShake = 0.08f;

    // Metres a blow of impact 1 (see DamageInfo.impact) shoves the player, and over how long.
    public float impactShove = 0.6f;

    public float impactShoveTime = 0.18f;

    // Share of that shove that gets through a raised shield.
    [Range(0f, 1f)]
    public float blockShoveMultiplier = 0.6f;

    // Short reaction to a hit that doesn't break poise, taken only when not mid-action.
    public float hitStunDuration = 0.45f;

    // Stun when poise breaks (unblocked stagger or guard break).
    [FormerlySerializedAs("guardBreakDuration")]
    public float staggerDuration = 0.9f;

    // A forced kneel (the Master's Command and Seize): seconds to go down to one knee and to stand back up. The hold in
    // between is whatever the blow asks for.
    public float kneelDownTime = 0.5f;
    public float kneelUpTime = 0.6f;

    // Knockdown (the Ash Colossus's Reaping Sweep and Grasp, The Master.md §6): down for knockdownDownTime
    // (invulnerable), then up over knockdownUpTime; a roll pressed knockdownRollAfter into the get-up cuts it short.
    // A fling travels at knockdownFlingSpeed.
    public float knockdownDownTime = 1f;
    public float knockdownUpTime = 1.4f;
    public float knockdownRollAfter = 0.4f;
    public float knockdownFlingSpeed = 14f;
    // Clip seconds (Male Knocked Down From A Punch settles flat at 1.5 s; Getting Up starts to move at 0.3 s and is
    // standing at 1.8 s), played at the speed that fits them to the times above.
    public float knockdownFallClip = 1.5f;
    public float knockdownUpClipStart = 0.3f;
    public float knockdownUpClip = 1.5f;

    [Header("Poise Info")]
    public float maxPoise = 50f;

    // Seconds without being hit before poise regenerates.
    public float poiseRegenDelay = 1.5f;

    public float poiseRegenRate = 25f;

    [Header("Health Info")]
    public float maxHealth = 100f;
}
