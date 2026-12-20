using System;
using Aero.FPTweak.Motion;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ViewmodelMod.Patches;
using UnityEngine;

namespace ViewmodelMod;

// The Viewmodel subsystem of Aero.FPTweak: a static initializer driven by FPTweakPlugin, the single BepInPlugin.
public static class Plugin
{
    public static ManualLogSource Logger;

    // Config section names, numbered and grouped by gameplay area; the numbering is shared with the Motion sections
    // in FPTweakPlugin.cs.
    private const string Settings              = "09 Stances";
    private const string AdvancedADSSettings   = "10 ADS";
    private const string Stance1Section        = "09 Stances";
    private const string TacSprintSettings     = "13 Tac Sprint";
    private const string TacSprintViewmodel    = "13 Tac Sprint";
    private const string CrouchViewmodel       = "14 Crouch";
    private const string BracedAiming          = "11 Active Aim";

    public static ConfigEntry<float>   _PoseMoveSpeed;

    public static ConfigEntry<bool>  _WeightAffectsPoses;
    public static ConfigEntry<bool>  _CustomWeaponPosition, _AimPushEnabled;
    public static ConfigEntry<float> _AimPushStrength;
    public static ConfigEntry<bool>  _WeightScalesMotion;
    public static ConfigEntry<float> _WeightScaleAmount;
    public static ConfigEntry<float> _PoseMoveAccent;
    public static ConfigEntry<float> _AimPushForward;
    public static ConfigEntry<float> _AimPushUp;
    public static ConfigEntry<float> _AimPushYaw;
    public static ConfigEntry<float> _AimPushPitch;
    public static ConfigEntry<float> _AimPushRoll;
    public static ConfigEntry<float> _AimPushSpeed;
    public static ConfigEntry<float> _AimPushSettleSpeed;
    public static ConfigEntry<float> _AimPushDuration;

    public static ConfigEntry<float> _IdleHandsPitchRotation;
    public static ConfigEntry<float> _IdleHandsYawRotation;
    public static ConfigEntry<float> _IdleHandsRollRotation;
    public static ConfigEntry<float> _IdleHandsForwardBackwardOffset;
    public static ConfigEntry<float> _IdleHandsUpDownOffset;
    public static ConfigEntry<float> _IdleHandsSidewaysOffset;

    public static ConfigEntry<bool>  _TacSprintEnabled;
    public static ConfigEntry<float> _TacSprintMaxWeight;
    public static ConfigEntry<int>   _TacSprintMaxCells;
    public static ConfigEntry<float> _TacSprintMinErgonomics;
    public static ConfigEntry<float> _TacSprintReturnDelay;

    public static ConfigEntry<float> _TacSprintViewmodelSize;
    public static ConfigEntry<float> _TacSprintPoseStrength;
    public static ConfigEntry<float> _TacSprintViewmodelTransitionSpeed;
    public static ConfigEntry<float> _TacSprintViewmodelDamping;
    public static ConfigEntry<float> _TacSprintViewmodelExitDamping; // tactical sprint to normal handoff
    public static ConfigEntry<float> _TacSprintExhaustedExitSpeed;
    public static ConfigEntry<float> _TacSprintViewmodelPitch;
    public static ConfigEntry<float> _TacSprintViewmodelYaw;
    public static ConfigEntry<float> _TacSprintViewmodelRoll;
    public static ConfigEntry<float> _TacSprintViewmodelForwardBackward;
    public static ConfigEntry<float> _TacSprintViewmodelUpDown;
    public static ConfigEntry<float> _TacSprintViewmodelSideways;

    public static ConfigEntry<float> _CrouchPoseStrength;
    public static ConfigEntry<float> _CrouchViewmodelTransitionSpeed;
    public static ConfigEntry<float> _CrouchViewmodelDamping;
    public static ConfigEntry<float> _CrouchViewmodelADSSpeed;
    public static ConfigEntry<float> _CrouchViewmodelADSDamping;
    public static ConfigEntry<float> _CrouchViewmodelPitch;
    public static ConfigEntry<float> _CrouchViewmodelYaw;
    public static ConfigEntry<float> _CrouchViewmodelRoll;
    public static ConfigEntry<float> _CrouchViewmodelForwardBackward;
    public static ConfigEntry<float> _CrouchViewmodelUpDown;
    public static ConfigEntry<float> _CrouchViewmodelSideways;

    public static ConfigEntry<bool>    _BracedEnabled;
    public static ConfigEntry<KeyCode> _BracedKey;
    public static ConfigEntry<float>   _BracedTransitionSpeed;
    public static ConfigEntry<float>   _BracedDamping;
    // 0-1: suppress HandsRotation.Current (mouse-look lag, rotational sway).
    public static ConfigEntry<float>   _BracedRotSwayReduction;
    // 0-1: suppress HandsPosition.Current (walking bob, positional sway).
    public static ConfigEntry<float>   _BracedPosSwayReduction;
    public static ConfigEntry<bool>    _BracedDisableLeftShoulder;
    public static ConfigEntry<float>   _BracedPitch;
    public static ConfigEntry<float>   _BracedYaw;
    public static ConfigEntry<float>   _BracedRoll;
    public static ConfigEntry<float>   _BracedForwardBackward;
    public static ConfigEntry<float>   _BracedUpDown;
    public static ConfigEntry<float>   _BracedSideways;

    // Pistol-specific active aim pose (separate values from the rifle pose).
    public static ConfigEntry<float>   _PistolBracedPitch;
    public static ConfigEntry<float>   _PistolBracedYaw;
    public static ConfigEntry<float>   _PistolBracedRoll;
    public static ConfigEntry<float>   _PistolBracedForwardBackward;
    public static ConfigEntry<float>   _PistolBracedUpDown;
    public static ConfigEntry<float>   _PistolBracedSideways;
    public static ConfigEntry<float>   _PistolActiveAimPoseStrength;

    // Entry settle: a forward jab and reshoulder, then a head dip near the end.
    public static ConfigEntry<float>   _ActiveAimSettleStrength;
    public static ConfigEntry<float>   _ActiveAimSettleDipTiming;  // fraction of jab window at which dip fires (0..1)
    public static ConfigEntry<float>   _ActiveAimSettleDipRecovery; // seconds for dip to ~95% recover

    public static void Init(BaseUnityPlugin owner)
    {
        Logger = BepInEx.Logging.Logger.CreateLogSource("Aero.FPTweak.Viewmodel");
        Logger.LogInfo("Aero.FPTweak: Viewmodel subsystem initializing...");

        PatchRegistration.Register("ViewmodelPose", PatchRegistration.NoRequirements,
            new SpringGetPatch(), new WeaponOverlapLengthPatch(), new ChangeLeftStancePatch(),
            new LeftStanceSetterPatch());
        if (Aero.FPTweak.Aiming.AimingSettings.On)
        {
            PatchRegistration.Register("RmbHold", PatchRegistration.NoRequirements,
                new IsAimingSetterPatch(), new FirearmControllerIsAimingPatch(), new AimInputScopePatch());
        }

        _PoseMoveSpeed = Locked(Settings, "Idle baseline: transition speed", 1f, 0.5f, 20f, "Speed multiplier of the base-layer easing for the idle baseline (and ADS reset when enabled). Higher = faster.", 57);

        _WeightAffectsPoses = Locked(AdvancedADSSettings, "Affect stance transition too", true, "Apply the same shouldering effect when switching stances.", 54, advanced: true);

        _WeightScalesMotion = Locked(AdvancedADSSettings, "Scale by weapon stats", true, "Scale shouldering by weapon weight/ergo via EFT AimingSpeed.", 50, advanced: true);

        _WeightScaleAmount = Locked(AdvancedADSSettings, "ADS transition stat intensity", 1f, 0f, 2f, "How strongly weapon stats affect ADS shouldering. 0 = uniform, 2 = exaggerated.", 49, advanced: true);

        _PoseMoveAccent = Locked(AdvancedADSSettings, "Stance transition stat intensity", 1f, 0.01f, 2f, "How strongly weapon stats affect stance-switch shouldering, as a multiplier (1 = normal).", 48, advanced: true);

        _AimPushForward = Locked(AdvancedADSSettings, "Shoulder throw: forward amount (m)", 0.02f, 0f, 0.3f, "Base forward throw distance.", 47, advanced: true);

        _AimPushUp = Locked(AdvancedADSSettings, "Shoulder throw: up amount (m)", -0.015f, -0.15f, 0.15f, "Vertical offset during throw. Negative = down.", 46, advanced: true);

        _AimPushYaw = Locked(AdvancedADSSettings, "Shoulder throw: yaw (deg)", 6f, -15f, 15f, "Yaw during throw (degrees). Positive = right.", 45, advanced: true);

        _AimPushPitch = Locked(AdvancedADSSettings, "Shoulder throw: pitch (deg)", -3f, -15f, 15f, "Pitch during throw (degrees). Positive = up.", 44, advanced: true);

        _AimPushRoll = Locked(AdvancedADSSettings, "Shoulder throw: roll (deg)", -1.5f, -15f, 15f, "Roll during throw (degrees). Positive = right cant.", 43, advanced: true);

        _AimPushSpeed = Locked(AdvancedADSSettings, "Shoulder throw: speed", 2f, 0.5f, 5f, "Speed multiplier of the shoulder throw motion. Higher = faster.", 42, advanced: true);

        _AimPushSettleSpeed = Locked(AdvancedADSSettings, "Shoulder settle speed", 1.5f, 0.5f, 5f, "Speed multiplier of settling into ADS after the throw. Higher = faster.", 41, advanced: true);

        _AimPushDuration = Locked(AdvancedADSSettings, "Shoulder throw: duration (s)", 0.15f, 0.01f, 0.5f, "Throw phase duration (seconds).", 40, advanced: true);

        _IdleHandsPitchRotation = Locked(Stance1Section, "Idle hands: pitch (deg)", 0f, -90f, 90f, "Always-on idle baseline pitch (degrees). Positive = up.", 27);

        _IdleHandsYawRotation = Locked(Stance1Section, "Idle hands: yaw (deg)", 0f, -90f, 90f, "Always-on idle baseline yaw (degrees). Positive = right.", 26);

        _IdleHandsRollRotation = Locked(Stance1Section, "Idle hands: roll (deg)", 0f, -90f, 90f, "Always-on idle baseline roll (degrees). Positive = right cant.", 25);

        _TacSprintReturnDelay = Locked(TacSprintSettings, "Tac sprint: reset delay (s)", 0.5f, 0f, 1f, "Seconds after sprint ends before weapon snaps back. 0 = instant.", 1, advanced: true);

        _TacSprintViewmodelSize = Locked(TacSprintViewmodel, "Tac sprint: compact hold amount", 1.9f, 1f, 2f, "Compact-hold amount while tac sprinting, on a 1 to 2 scale. 2.0 = full compact hold (EFT default). 1.0 = normal sprint arm swing. Values between blend the two states.", 11);

        _TacSprintViewmodelTransitionSpeed = Locked(TacSprintViewmodel, "Tac sprint offset: transition speed", 4f, 0.5f, 20f, "How quickly the tac sprint offset blends in and out (rate per second). Uses the overlay inertia formula: speed 3 is about 0.17 seconds smooth time, speed 1 about 0.5 seconds.", 9);

        _TacSprintViewmodelDamping = Locked(TacSprintViewmodel, "Tac sprint offset: damping", 0.4f, 0.1f, 3f, "Spring damping ratio for the tac sprint overlay layer (engage AND general decay path — including tac→idle). " +
                "0.3 = bouncy/springy overshoot. 0.4 = springy (default). 0.7 = natural slight overshoot. " +
                "1.0 = critically damped, settles without overshoot. 1.5+ = sluggish overdamped. " +
                "Note: the stamina-out tac→normal HANDOFF uses a SEPARATE damping (see below) so you can tune that case independently.", 8);

        _TacSprintViewmodelExitDamping = Locked(TacSprintViewmodel, "Tac-to-normal handoff damping (tac layer)", 0.5f, 0.1f, 3f, "Damping of the tactical sprint pose when tactical sprint ends while the player keeps sprinting, for example when stamina runs out. Below 1 the pose overshoots and settles back; 1 = no overshoot.", 7);

        _TacSprintExhaustedExitSpeed = Locked(TacSprintViewmodel, "Stamina-exhausted exit speed", 0.6f, 0.1f, 10f, "How quickly the compact sprint pose returns to normal when tactical sprint ends while the player keeps sprinting. Higher = faster.", 6);

        _TacSprintViewmodelPitch = Locked(TacSprintViewmodel, "Tac sprint hands: pitch (deg)", -15f, -90f, 90f, "Additive pitch while tac sprinting (degrees). Positive = up.", 6);

        _TacSprintViewmodelYaw = Locked(TacSprintViewmodel, "Tac sprint hands: yaw (deg)", 0f, -90f, 90f, "Additive yaw while tac sprinting (degrees). Positive = right.", 5);

        _TacSprintViewmodelRoll = Locked(TacSprintViewmodel, "Tac sprint hands: roll (deg)", 5f, -90f, 90f, "Additive roll while tac sprinting (degrees). Positive = right cant.", 4);

        _TacSprintViewmodelForwardBackward = Locked(TacSprintViewmodel, "Tac sprint hands: forward/back (m)", -0.05f, -0.5f, 0.5f, "Additive forward/backward offset while tac sprinting.", 3);

        _TacSprintViewmodelUpDown = Locked(TacSprintViewmodel, "Tac sprint hands: up/down (m)", -0.05f, -0.5f, 0.5f, "Additive up/down offset while tac sprinting.", 2);

        _TacSprintViewmodelSideways = Locked(TacSprintViewmodel, "Tac sprint hands: sideways (m)", 0.05f, -0.5f, 0.5f, "Additive left/right offset while tac sprinting.", 1);

        _CrouchViewmodelTransitionSpeed = Locked(CrouchViewmodel, "Crouch: transition speed", 3f, 0.5f, 20f, "How quickly the crouch offset blends in and out (rate per second). Uses spring simulation: at the default damping of 0.7, speed 2 gives a natural settle in about 0.5 seconds with a slight overshoot.", 10);

        _CrouchViewmodelDamping = Locked(CrouchViewmodel, "Crouch: damping", 3f, 0.1f, 3f, "Spring damping ratio for crouch transitions. " +
                "0.3 = bouncy/springy (gun overshoots then settles). 0.7 = natural slight overshoot. " +
                "1.0 = critically damped, no overshoot. 1.5+ = sluggish overdamped. Default 3 = very stable.", 9);

        _CrouchViewmodelADSSpeed = Locked(CrouchViewmodel, "Crouch: ADS transition speed", 4f, 0.5f, 20f, "Transition speed (rate per second) for the crouch offset while aiming down sights (ADS). A higher value gets the gun to its crouched position faster, reducing the time the scope is misaligned. Default 4 is quick; 8 = nearly instant.", 8);

        _CrouchViewmodelADSDamping = Locked(CrouchViewmodel, "Crouch: ADS damping", 2f, 0.5f, 3f, "Spring damping ratio for the crouch offset while ADS. " +
                "Values >= 1.0 prevent oscillation entirely, keeping the scope on target. " +
                "Default 2 is overdamped — gun glides cleanly to position with no wobble.", 7);

        _CrouchViewmodelPitch = Locked(CrouchViewmodel, "Crouch hands: pitch (deg)", 0f, -90f, 90f, "Additive pitch while crouching (degrees). Positive = up.", 6);

        _CrouchViewmodelYaw = Locked(CrouchViewmodel, "Crouch hands: yaw (deg)", -15f, -90f, 90f, "Additive yaw while crouching (degrees). Positive = right.", 5);

        _CrouchViewmodelRoll = Locked(CrouchViewmodel, "Crouch hands: roll (deg)", 0f, -90f, 90f, "Additive roll while crouching (degrees).", 4);

        _CrouchViewmodelForwardBackward = Locked(CrouchViewmodel, "Crouch hands: forward/back (m)", -0.02f, -0.5f, 0.5f, "Additive forward/backward offset while crouching.", 3);

        _CrouchViewmodelUpDown = Locked(CrouchViewmodel, "Crouch hands: up/down (m)", -0.02f, -0.5f, 0.5f, "Additive up/down offset while crouching.", 2);

        _CrouchViewmodelSideways = Locked(CrouchViewmodel, "Crouch hands: sideways (m)", -0.05f, -0.5f, 0.5f, "Additive left/right offset while crouching.", 1);

        _BracedDamping = Locked(BracedAiming, "Active aim: damping", 0.7f, 0.1f, 3f, "Damping of the move into and out of active aim. Below 1 the weapon overshoots slightly; 1 = no overshoot.", 12);

        _BracedRotSwayReduction = Locked(BracedAiming, "Active aim: look sway reduction", 0.5f, 0f, 1f, "How much of the hands' rotational lag (the look-sway when you move the mouse) is suppressed while in active aim, as a fraction. 1.0 = fully suppressed: the gun stays locked as you look around. 0.0 = not suppressed. Default 0.5.", 5);

        _BracedPosSwayReduction = Locked(BracedAiming, "Active aim: movement sway reduction", 0.85f, 0f, 1f, "How much of the hands' positional movement (walking bob and body-movement sway) is suppressed while in active aim, as a fraction. 0.0 = not suppressed: the gun moves naturally with the body while walking. 1.0 = fully suppressed. Default 0.85.", 4);

        _BracedDisableLeftShoulder = Locked(BracedAiming, "Disable left stance while active aiming", true, "Keeps the weapon on the right shoulder during active aim. The left shoulder stance returns when active aim ends.", 3);

        _BracedPitch = Locked(BracedAiming, "Active aim hands: pitch (deg)", 0f, -90f, 90f, "Extra pitch of the weapon in active aim, in degrees.", 2);

        _BracedRoll = Locked(BracedAiming, "Active aim hands: roll (deg)", 0f, -90f, 90f, "Extra roll of the weapon in active aim, in degrees.", 0);

        // Pistol-only active aim pose, used when HeldWeaponState.IsPistol is true; otherwise the rifle values above
        // apply. Pistols stay glued to the line of sight while the off-hand hovers near the grip, so smaller offsets
        // are used.
        _PistolBracedPitch = Locked(BracedAiming, "Pistol active aim: pitch (deg)", 0f, -90f, 90f, "Pistol-only pitch while active aiming.", -4);

        _PistolBracedYaw = Locked(BracedAiming, "Pistol active aim: yaw (deg)", -35f, -90f, 90f, "Pistol-only yaw while active aiming. Default tighter than rifles.", -5);

        _PistolBracedRoll = Locked(BracedAiming, "Pistol active aim: roll (deg)", 0f, -90f, 90f, "Pistol-only roll while active aiming.", -6);

        _PistolBracedForwardBackward = Locked(BracedAiming, "Pistol active aim: forward/back (m)", 0f, -0.5f, 0.5f, "Pistol-only forward/back offset while active aiming.", -7);

        _PistolBracedUpDown = Locked(BracedAiming, "Pistol active aim: up/down (m)", 0.1f, -0.5f, 0.5f, "Pistol-only up/down offset while active aiming.", -8);

        _PistolBracedSideways = Locked(BracedAiming, "Pistol active aim: sideways (m)", -0.05f, -0.5f, 0.5f, "Pistol-only sideways offset while active aiming.", -9);

        // Entry settle: on engaging active aim, the gun briefly bumps forward (reshoulder) and then settles into the
        // configured pose, and a small downward head impulse fires near the end of the jab motion (the head catches
        // up to the inertia of the gun pose change).

        _ActiveAimSettleDipTiming = Locked(BracedAiming, "Active aim settle: dip timing", 0.97f, 0f, 1f, "Fraction of the settle window at which the head dip fires (0 = at start with the jab; 0.5 = halfway through, right after the jab peak; 0.97 (default, baked) = at the very end when motion is essentially done).", -13);

        _ActiveAimSettleDipRecovery = Locked(BracedAiming, "Active aim settle: dip recovery (s)", 2f, 0.05f, 2f, "Time (seconds) for the head dip to recover ~95% back to neutral. Lower = snappier, less natural. Higher (default 2, baked) = slower, breathing-like recovery. Internally drives the exponential decay rate.", -14);

        StanceManager.LoadPoseData();

        _IdleHandsPitchRotation.SettingChanged            += (_, __) => StanceManager.PoseSettingsChanged();
        _IdleHandsYawRotation.SettingChanged              += (_, __) => StanceManager.PoseSettingsChanged();
        _IdleHandsRollRotation.SettingChanged             += (_, __) => StanceManager.PoseSettingsChanged();
        _IdleHandsForwardBackwardOffset.SettingChanged    += (_, __) => StanceManager.PoseSettingsChanged();
        _IdleHandsUpDownOffset.SettingChanged             += (_, __) => StanceManager.PoseSettingsChanged();
        _IdleHandsSidewaysOffset.SettingChanged           += (_, __) => StanceManager.PoseSettingsChanged();

        _CustomWeaponPosition.SettingChanged              += (_, __) => { StanceManager.PoseSettingsChanged(); SpringGetPatch.MarkCrouchValuesDirty(); };
        _CrouchPoseStrength.SettingChanged               += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelTransitionSpeed.SettingChanged    += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelDamping.SettingChanged            += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelADSSpeed.SettingChanged           += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelADSDamping.SettingChanged         += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelPitch.SettingChanged              += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelYaw.SettingChanged                += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelRoll.SettingChanged               += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelForwardBackward.SettingChanged    += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelUpDown.SettingChanged             += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();
        _CrouchViewmodelSideways.SettingChanged           += (_, __) => SpringGetPatch.MarkCrouchValuesDirty();

        _TacSprintPoseStrength.SettingChanged          += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelTransitionSpeed.SettingChanged  += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelDamping.SettingChanged          += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelExitDamping.SettingChanged      += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelPitch.SettingChanged            += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelYaw.SettingChanged              += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelRoll.SettingChanged             += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelForwardBackward.SettingChanged  += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelUpDown.SettingChanged           += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();
        _TacSprintViewmodelSideways.SettingChanged         += (_, __) => SpringGetPatch.MarkTacSprintOffsetDirty();

        _BracedEnabled.SettingChanged                     += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedTransitionSpeed.SettingChanged             += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedDamping.SettingChanged                     += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        // RMB settings are read live each frame, so they need no dirty flag.
        _BracedRotSwayReduction.SettingChanged            += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedPosSwayReduction.SettingChanged            += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedDisableLeftShoulder.SettingChanged         += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedPitch.SettingChanged                       += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedYaw.SettingChanged                         += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedRoll.SettingChanged                        += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedForwardBackward.SettingChanged             += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedUpDown.SettingChanged                      += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _BracedSideways.SettingChanged                    += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _PistolBracedPitch.SettingChanged                 += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _PistolBracedYaw.SettingChanged                   += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _PistolBracedRoll.SettingChanged                  += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _PistolBracedForwardBackward.SettingChanged       += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _PistolBracedUpDown.SettingChanged                += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _PistolBracedSideways.SettingChanged              += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
        _PistolActiveAimPoseStrength.SettingChanged       += (_, __) => SpringGetPatch.MarkBracedValuesDirty();
    }

    // The lifecycle step runs first and unconditionally, before any feature update reads world or player state. Do
    // not move it below the stance step and do not gate it on a config toggle.
    private sealed class Step
    {
        public readonly string Name;
        public readonly Action Run;
        public Step(string name, Action run) { Name = name; Run = run; }
    }

    private static readonly Step[] Steps =
    {
        new Step("lifecycle", StanceManager.UpdateLifecycle),
        new Step("spring cache", SpringGetPatch.CheckBoundSprings),
        new Step("stance", StanceManager.Update),
        new Step("tac sprint", StanceManager.TickTacSprint),
        new Step("animator smooth", StanceManager.UpdateAnimatorSmooth),
        new Step("braced aiming", () => SpringGetPatch.UpdateBracedAiming(StanceManager.FrameWorld())),
    };

    private static string[] StepNames()
    {
        var names = new string[Steps.Length];
        for (int i = 0; i < names.Length; i++) names[i] = Steps[i].Name;
        return names;
    }

    public static void Update()
    {
        if (!PatchRegistration.IsOn("ViewmodelPose")) return;
        UpdateCostLog.Begin();
        for (int i = 0; i < Steps.Length; i++)
        {
            Steps[i].Run();
            UpdateCostLog.Mark(i);
        }
        UpdateCostLog.End();
    }

    // Diagnostic: step times of the Viewmodel tick, logged when one call takes 50 ms or more (see
    // Aero.FPTweak.Motion.UpdateCost).
    private static readonly Aero.FPTweak.Motion.UpdateCost UpdateCostLog = new Aero.FPTweak.Motion.UpdateCost("Viewmodel.Update", StepNames());

    private static AcceptableValueBase Range<T>(T min, T max) where T : IComparable
    {
        return new AcceptableValueRange<T>(min, max);
    }

    private static ConfigDescription Describe(string text, AcceptableValueBase range, int? order, bool advanced)
    {
        if (order == null && !advanced) return new ConfigDescription(text, range);
        return new ConfigDescription(text, range,
            new ConfigurationManagerAttributes { Order = order, IsAdvanced = advanced ? true : (bool?)null });
    }

    private static ConfigEntry<T> Locked<T>(string section, string key, T value, T min, T max, string description, int? order, bool advanced = false) where T : IComparable
    {
        return Aero.FPTweak.Motion.FPTweakPlugin.Locked(section, key, value, Describe(description, Range(min, max), order, advanced));
    }

    private static ConfigEntry<T> Locked<T>(string section, string key, T value, string description, int? order, bool advanced = false)
    {
        return Aero.FPTweak.Motion.FPTweakPlugin.Locked(section, key, value, Describe(description, null, order, advanced));
    }
}
