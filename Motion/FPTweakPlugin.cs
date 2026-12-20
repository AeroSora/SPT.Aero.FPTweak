using BepInEx;
using BepInEx.Configuration;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Aero.FPTweak.Aiming;
using Aero.FPTweak.Gestures;

namespace Aero.FPTweak.Motion
{
    [BepInPlugin(modGUID, modName, modVersion)]
    // Soft dependency on Fika, required for sync to work. Without it BepInEx load order is undefined, so this
    // plugin's Awake can run before Fika.Core loads and the presence check fails, silently turning the whole Fika
    // subsystem into a no-op. Soft rather than hard so the mod still loads in single-player.
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class FPTweakPlugin : BaseUnityPlugin
    {
        const string modGUID = "aero.fptweak";
        const string modName = "Aero.FPTweak";
        const string modVersion = "0.1.0";

        public static FPTweakPlugin Instance;

        // Timing — exposed so consumers can read FPTweakPlugin.Instance.DeltaTime.
        public float DeltaTime;
        public float Time;

        // Fixed-timestep simulation (accumulator pattern). All procedural motion (sway, parallax, footstep, pose,
        // etc.) runs in a fixed-rate Simulate() loop driven by the accumulator inside Update(). Each render frame the
        // accumulator grows by the clamped render dt; while it is at least SIM_DT, the previous state is snapshotted
        // and Simulate(SIM_DT) runs. SimAlpha = accumulator / SIM_DT (0..1) is the fractional position between sim
        // ticks, and render-time accessors interpolate Lerp(prev, current, SimAlpha). This decouples simulation from
        // render rate: lag spikes are bounded by the dt clamp, low fps gets the same per-second simulation rate as
        // high fps, and high fps gets smooth interpolated rendering between ticks.
        public const float SIM_HZ = 120f;
        public const float SIM_DT = 1f / SIM_HZ;
        private FixedStepClock _clock = new FixedStepClock(SIM_DT, MAX_SIM_STEPS_PER_FRAME);
        public float SimAlpha;   // 0..1 — render-frame interpolation factor

        // Config sections. Numbered prefixes control the ConfigurationManager sort order; names are plain English,
        // grouped by what the player is doing (sway, walk, sprint, crouch, collision) rather than by internal
        // controller. Renaming a section orphans the old cfg keys; ConfigRenames and StrayConfigCleanup carry stored
        // values over.
        const string CFG_MOTION   = "01 General";
        const string CFG_CORNER   = "17 Corner Adjust & Smart Lean";
        const string CFG_DIRSWAY  = "03 Directional Sway";
        const string CFG_PARALLAX = "04 Parallax";
        const string CFG_LOOKSWAY = "02 Look Sway";
        const string CFG_HEADBOB  = "06 Camera Headbob";
        const string CFG_HEADBOB_WPN = "07 Weapon Bob & Noise";
        const string CFG_DEADZONE = "08 Head, Deadzone & Lean";
        const string CFG_LEAN     = "08 Head, Deadzone & Lean";
        const string CFG_SPRINT   = "12 Sprint";
        const string CFG_TACSPRINT = "13 Tac Sprint";
        const string CFG_STOW     = "15 Weapon Collision (Drawback & Stow)";
        // Diagnostics, logging and test settings; marked advanced so the configuration manager hides them unless
        // advanced settings are shown.
        const string CFG_DEVELOPER = "98 Developer";
        const string CFG_JUMP     = "20 Jump & Landing";
        const string CFG_SHARED   = "18 Shared Transitions";

        public static ConfigEntry<float> WeightInfluenceMulti;
        public static ConfigEntry<float> LookTrackingThreshold;
        public static ConfigEntry<bool>  IsActiveAimCrossAxisFix;

        // Force body animator WEAPON_SIZE_MODIFIER to the configured
        // value during normal sprint (not tac sprint — that's handled by StanceManager).
        // Skip-gates inside the patch: pistols, weapons below the cell-width threshold.
        public static ConfigEntry<bool>  IsRunningWeapSizeOverrideEnabled;
        public static ConfigEntry<float> RunningWeapSizeOverride;
        public static ConfigEntry<int>   RunningOverrideMinCellWidth;

        // Wall pull-back: the three rates of the game's wall effector (see WallPullBack).
        public static ConfigEntry<bool>  IsWallPullBack;
        public static ConfigEntry<float> WallPullBackPoseRate;
        public static ConfigEntry<float> WallPullBackInRate;
        public static ConfigEntry<float> WallPullBackOutRate;

        // Wall stow: when the player's face is on the wall the weapon stows at once, skipping the drawback phase, and the
        // stow pose replaces vanilla's chest/barrel-left stow. Off = the game's own stow.
        public static ConfigEntry<bool>  IsWallStow;
        public static ConfigEntry<float> QuickStowFaceDistance;
        public static ConfigEntry<float> StowTransitionTime;
        public static ConfigEntry<float> StowExitTime;
        public enum StowSideMode { Auto, Left, Right }
        public static ConfigEntry<StowSideMode> StowSide;
        public static ConfigEntry<float> StowRightLeftElbowDown;
        public static ConfigEntry<float> StowRightPitch, StowRightYaw, StowRightRoll, StowRightX, StowRightY, StowRightZ;
        // The switches of the effects that have a strength setting, and the other switches.
        public static ConfigEntry<bool> IsLookSway, IsParallax, IsViewDelay, IsAdsHeadTilt, IsWalkMotion, IsSidestepSway,
                                        IsIdleHandTremor, IsLeanWeaponTurn, IsWeaponCameraBob, IsJumpCamera, IsSmoothSprintReturn, IsCornerAdjust, IsNoAimStartSwing;
        // An effect is on when its switch is on and its strength is not 0; these are the gates the effects read.
        public static bool LookSwayOn => IsLookSway.Value && LookSwayMulti.Value > 0f;
        public static bool ParallaxOn => IsParallax.Value && ParallaxStrength.Value > 0f;
        public static bool DirectionalSwayOn => IsSidestepSway.Value && SidestepSwayStrength.Value > 0f;
        // A negative turn is valid; the other lean axes are locked at 0.
        public static bool LeanWeaponTurnOn => LeanWeaponYaw != null && IsLeanWeaponTurn.Value && LeanWeaponYaw.Value != 0f;
        public static bool ViewDelayOn => IsViewDelay.Value && ViewDelayStrength.Value > 0f;
        public static bool SprintStepKickOn => SprintStepKick.Value > 0f;
        public static bool CornerPoseOn => IsCornerAdjust.Value && CornerPoseStrength.Value > 0f;
        public static ConfigEntry<bool>  JumpSuppressVanillaMotion;

        public static ConfigEntry<float> SharedAimFadeTime, SharedSprintFadeTime, SharedTacSprintFadeTime, SharedHandsBusyFadeTime;
        public static ConfigEntry<float> JumpTakeoffDip, JumpLandingDip, JumpAirborneTilt,
                                         JumpFeelStrength, JumpFallFeelStrength, JumpDropStartDelay, JumpDropFullAt;
        public static ConfigEntry<float> StowLeftElbowX;
        public static ConfigEntry<float> StowLeftElbowY;
        public static ConfigEntry<float> StowLeftElbowZ;

        // Right-elbow IK offset during tac sprint (Patch_TurnAwayStow).
        public static ConfigEntry<bool>  IsTacSprintRightElbowEnabled;
        public static ConfigEntry<float> TacSprintRightElbowX;
        public static ConfigEntry<float> TacSprintRightElbowY;
        public static ConfigEntry<float> TacSprintRightElbowZ;

        // Sprint-specific viewmodel stickiness (reduces "body lags behind head" feel
        // during sprint look-around). 0 = vanilla EFT lag, 1 = strongly sticks to camera.
        // Applied: scales the parallax chase rate up, gated to active sprint only.
        public static ConfigEntry<float> SprintLagReduction;
        // Sprint camera coupling, consumed by Patch_SprintBodyCoupling: it boosts the body yaw chase toward the
        // commanded yaw while sprinting (the lag channel is MovePlayerState.UpdateRotation's LerpAngle), releasing to
        // vanilla above the turn-rate threshold.
        public static ConfigEntry<bool>  IsSprintCameraCoupling;
        public static ConfigEntry<float> SprintCouplingBreakThreshold;

        // Look speed estimate settings, read by LookMotion.
        public static ConfigEntry<float> LookSpeedSmoothing;
        public static ConfigEntry<float> LookSpeedLimit;

        // DirectionalSway sliders.
        public static ConfigEntry<float> SidestepSwayStrength;
        public static ConfigEntry<float> SidestepSwayChangeSpeed;
        public static ConfigEntry<float> SidestepSwayDuringAds;
        public static ConfigEntry<float> DirectionalSwayInActiveAim;
        public static ConfigEntry<float> SidestepPositionX;
        public static ConfigEntry<float> SidestepPositionZ;
        public static ConfigEntry<float> SidestepLeanZ;
        public static ConfigEntry<float> ForwardBackPitchX;

        // Parallax sliders.
        public static ConfigEntry<float> ParallaxStrength;
        public static ConfigEntry<float> ParallaxDriftSize;
        public static ConfigEntry<float> ParallaxCatchupSpeed;
        public static ConfigEntry<float> ParallaxOutputSmoothing;
        public static ConfigEntry<float> ParallaxRecoverySpeed;
        public static ConfigEntry<float> ParallaxMaxRifles;
        public static ConfigEntry<float> ParallaxMaxPistols;
        public static ConfigEntry<float> PistolParallaxExtra;
        public static ConfigEntry<float> ParallaxInActiveAim;
        public static ConfigEntry<float> ParallaxBalanceSubstitute;
        public static ConfigEntry<float> ParallaxVerticalStrength;
        public static ConfigEntry<float> LookSwayMulti;
        public static ConfigEntry<float> LookSwayLagSeconds;
        public static ConfigEntry<float> LookSwayMaxAngle;
        public static ConfigEntry<float> LookSwayResponse;
        public static ConfigEntry<float> LookSwayVerticalStrength;
        public static ConfigEntry<float> LookSwayInAds;
        public static ConfigEntry<float> LookSwayInActiveAim;
        public static ConfigEntry<float> LookSwayPivot;
        public static ConfigEntry<float> LookSwayWeaponStrength;
        public static ConfigEntry<float> LookSwayWeaponPositionStrength;
        public static ConfigEntry<float> LookSwayWeaponRotationStrength;
        public static ConfigEntry<float> LookSwayWeaponPositionSpeed;
        public static ConfigEntry<float> LookSwayWeaponRotationSpeed;
        public static ConfigEntry<float> LookSwayWeaponReturnSpeed;
        public static ConfigEntry<float> LookSwayWeaponInputClamp;
        public static ConfigEntry<float> LookSwayWeaponFinalClamp;
        public static ConfigEntry<float> LookSwayWeaponAdsClamp;
        public static ConfigEntry<float> LookSwayWeaponTrailBlend;
        public static ConfigEntry<float> LookSwayWeaponSettleSpeed;
        public static ConfigEntry<bool>  IsMovementSwayOnPivot;

        // Parallax during ADS and the shot kick.
        public static ConfigEntry<float> ParallaxWhileAiming;
        public static ConfigEntry<float> ParallaxOnIronSights;
        public static ConfigEntry<float> ParallaxWithoutStock;
        public static ConfigEntry<float> ParallaxWithoutStockOnIronSights;
        public static ConfigEntry<float> ShotKickRecoverySpeed;
        public static ConfigEntry<float> ShotKickWeightScale;
        // Scales the tiny cartridge:weapon ratio (~0.003) into a perceptible additive kick.
        public static ConfigEntry<float> ShotKickScale;

        // Extra weapon rotation on lean (LeanRotationController). Additive, with independent hipfire and ADS pitch,
        // yaw and roll sets so ADS lean stays tight.
        public static ConfigEntry<float> LeanWeaponPitch;
        public static ConfigEntry<float> LeanWeaponYaw;
        public static ConfigEntry<float> LeanWeaponRoll;
        public static ConfigEntry<float> LeanWeaponPitchAds;
        public static ConfigEntry<float> LeanWeaponYawAds;
        public static ConfigEntry<float> LeanWeaponRollAds;
        public static ConfigEntry<float> LeanWeaponRotSpeed;

        // Deadzone sliders.
        public static ConfigEntry<float> ViewDelayStrength;
        public static ConfigEntry<float> ViewDelayWhileAiming;
        public static ConfigEntry<float> DeadzoneDuringActiveAim;
        public static ConfigEntry<float> HeadFollowWeaponSpeed;
        public static ConfigEntry<float> DeadzoneHorizRotScale;
        public static ConfigEntry<float> DeadzoneIntegratorSmoothRate;
        public static ConfigEntry<float> DeadzoneHeadYawScale;
        public static ConfigEntry<float> AdsHeadTiltLow, AdsHeadTiltHigh, AdsHeadTiltLowHeight, AdsHeadTiltHighHeight;

        // Headbob: camera-side rotation contributions chained into HeadRotationPatch after deadzone, in one controller.
        public static ConfigEntry<bool>  IsHeadbob;
        public static ConfigEntry<float> HeadbobAdsAttenuation;
        public static ConfigEntry<float> HeadbobActiveAimAttenuation;
        // Footstep camera punch (and sprint variants).
        public static ConfigEntry<float> HeadbobPunchPitchDeg;
        public static ConfigEntry<float> HeadbobPunchYawDeg;
        public static ConfigEntry<float> HeadbobPunchDecaySpeed;
        public static ConfigEntry<float> SprintStepKick;
        // Procedural camera roll opposite the lead foot (and sprint variant).
        public static ConfigEntry<float> HeadbobRollDeg;
        public static ConfigEntry<float> HeadbobRollLerpSpeed;
        public static ConfigEntry<float> HeadbobRollSprintDeg;
        // Sidestep camera lean.
        public static ConfigEntry<float> HeadbobSidestepLeanDeg;
        public static ConfigEntry<float> HeadbobSidestepLeanLerpSpeed;

        public static ConfigEntry<float> WalkLoopAdsStrength;
        internal static ConfigEntry<float> WalkLoopActiveAimReduction;
        public static ConfigEntry<float> AimWalkIntensity;
        public static ConfigEntry<bool> IsSprintPose;
        public static ConfigEntry<float> RunCarryPitch, RunCarryYaw, RunCarryRoll, RunCarrySide, RunCarryUp, RunCarryForward;
        public static ConfigEntry<float> RunPanDownStrength;
        public static ConfigEntry<float> RunPanDownFullAngle;
        public static ConfigEntry<float> RunCarryBlendSpeed;
        public static ConfigEntry<float> SprintOffsetExitSettleSeconds;
        public static ConfigEntry<bool>  SmoothBobAndSprintOffset;
        public static ConfigEntry<float> WalkLoopExaggeration;
        public static ConfigEntry<float> WalkLoopSideIntensity;
        public static ConfigEntry<float> WalkLoopVerticalIntensity;
        public static ConfigEntry<float> WalkLoopRollPushIntensity;
        public static ConfigEntry<float> WalkLoopFullActivitySpeed;
        public static ConfigEntry<bool>  CornerSensorEnabled;
        public static ConfigEntry<float> CornerSensorSideOffset;
        public static ConfigEntry<bool>  CornerBendEnabled;
        public static ConfigEntry<float> CornerBendDistanceSmoothing;
        public static ConfigEntry<float> CornerPoseHoldTime;
        public static ConfigEntry<float> CornerPoseReleaseTime;
        public static ConfigEntry<float> CornerSideSwitchMargin;
        public static ConfigEntry<float> CornerSideSwitchTime;
        public static ConfigEntry<float> CornerConvergeFallback;
        public static ConfigEntry<float> CornerConvergeMinDistance;
        public static ConfigEntry<float> CornerSensorLateralReach;
        public static ConfigEntry<float> CornerPadAngleDeg;
        public static ConfigEntry<float> CornerPadReach;
        public static ConfigEntry<float> CornerPoseStrength;
        public static ConfigEntry<float> CornerPoseResponseTime;
        public static ConfigEntry<float> CornerPoseAdsStrength;
        // Perlin noise rotation jitter on the weapon.
        public static ConfigEntry<float> WeaponNoiseMagnitudeDeg;
        public static ConfigEntry<float> WeaponNoiseFrequency;
        public static ConfigEntry<float> WeaponNoiseAdsAttenuation;
        public static ConfigEntry<float> WeaponNoiseActiveAimAttenuation;

        public static ConfigEntry<float> VanillaHeadbobIntensity;
        // In-game tuner hotkey (live slider + save-to-file button). Default: F2.
        public static ConfigEntry<KeyCode> VanillaBobTunerKey;

        // Set once in Awake after a string-based presence check; gates the per-frame
        // Fika poll in Update. See the soft-dependency comment in Awake.
        static bool _fikaAvailable;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void PollFikaLate()
        {
            FikaBridge.LateApplyRemoteVisuals();
        }

        // The stance-offset transform write lives in a postfix on ProceduralWeaponAnimation.ProcessEffectors, the
        // only point where WeaponRootAnim.local* feeds both the weapon render and the hands (Fika's
        // ObservedVisualPass copies it into PlayerBones right after ProcessEffectors). Writing later in LateUpdate or
        // onPreCull loses to Fika's observed pass or runs after the PlayerBones copy, so the weapon moves but the
        // hands do not. This LateUpdate pass only handles animator params (patrol) and diagnostics, which are
        // timing-tolerant.
        void LateUpdate()
        {
            if (_fikaAvailable)
                PollFikaLate();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void PollFikaBroadcast()
        {
            // In raid through Fika; in the hideout through its relay, flushed once per frame.
            bool inRaid = FikaBridge.InRaid();
            bool hideout = !inRaid && FikaBridge.HideoutCanSend();
            if (!inRaid && !hideout) return;
            FikaBridge.BroadcastTacSprint(ViewmodelMod.StanceManager.IsTacSprintActive);
            FikaBridge.BroadcastActiveAim(ViewmodelMod.Patches.SpringGetPatch.IsBraced);
            FikaBridge.BroadcastStanceState(
                ViewmodelMod.WeaponPoseLayer.Current.PoseId,
                ViewmodelMod.Patches.SpringGetPatch.SyncedStanceRotation,
                ViewmodelMod.Patches.SpringGetPatch.SyncedStancePosition);
            if (hideout) FikaBridge.FlushHideout();
            // Per-frame re-assert of received tac states (one-shot writes get stomped
            // by the observed player's own animator updates).
            FikaBridge.ReapplyRemoteStates();
        }

        void Awake()
        {
            if (Instance == null) Instance = this;
            PluginLog.Logger = Logger;

            // No config writes until every setting is bound: Finish backs up the untouched file, carries renamed
            // values over, drops stray keys and saves once (also if start-up throws in between).
            StrayConfigCleanup.Begin(Config, Logger);
            try
            {
                LoadConfigValues();
                RegisterPatches();

                // Merged Viewmodel subsystem — init after the Motion subsystem so any cross-subsystem
                // references (StanceState reading ViewmodelMod state) resolve cleanly.
                ViewmodelMod.Plugin.Init(this);
                // Patched last: the LerpCamera replacement may inline the spring getters it calls.
                PatchRegistration.Register("CameraRefresh", PatchRegistration.NoRequirements, new CameraSwayRefreshPatch());
                PatchRegistration.Settle();
                try { CollimatorParallaxCorrection.Enable(); }
                catch (System.Exception e) { Logger.LogError("[CollimatorParallax] not set up: " + e); }
            }
            finally
            {
                StrayConfigCleanup.Finish(Config, Logger);
            }
            // The field of view range, the zoom and the aiming field of view patch the game after the settings are final.
            if (AimingSettings.On)
            {
                var aimingHarmony = new Harmony(modGUID);
                try { RmbGestures.Apply(aimingHarmony, gameObject); }
                catch (System.Exception e) { Logger.LogError("[RMB gestures] not set up: " + e); }
                try { FovRange.Apply(aimingHarmony); }
                catch (System.Exception e) { Logger.LogError("Field of view range not applied: " + e); }
                try { Zoom.Apply(aimingHarmony); }
                catch (System.Exception e) { Logger.LogError("[Zoom] not set up: " + e); }
                try { AimFov.Apply(aimingHarmony); }
                catch (System.Exception e) { Logger.LogError("[Aiming FOV] not set up: " + e); }
            }
            else
            {
                Logger.LogInfo("The field of view and the right mouse button are left to the game or another mod (switched off in the settings).");
            }
            WalkLoop.LoadAll(System.IO.Path.GetDirectoryName(typeof(WalkLoop).Assembly.Location));
            AimWalkLoop.Load(System.IO.Path.GetDirectoryName(typeof(AimWalkLoop).Assembly.Location));

            // Fika sync, only if Fika is installed. Detection goes through Chainloader.PluginInfos, not Type.GetType,
            // which can fail when Awake runs before Fika's assembly is resolvable; the [BepInDependency] above
            // guarantees Fika loaded first. No Fika type appears in this assembly: the sync lives in
            // Aero.FPTweak.Fika.dll, which FikaBridge.Load loads here, because a type token from a missing assembly
            // would throw TypeLoadException as soon as the method using it is compiled.
            try
            {
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.fika.core"))
                {
                    _fikaAvailable = FikaBridge.Load(System.IO.Path.GetDirectoryName(Info.Location), Logger);
                    if (_fikaAvailable)
                        Logger.LogInfo($"{modName}: Fika detected — sync subscribed.");
                    else
                        Logger.LogWarning($"{modName}: Fika sync assembly not started — sync disabled.");
                }
                else
                {
                    Logger.LogInfo($"{modName}: Fika not present — sync disabled (single-player).");
                }
            }
            catch (System.Exception ex)
            {
                Logger.LogWarning($"{modName}: Fika subscribe failed — sync disabled: {ex.Message}");
            }

            Logger.LogInfo($"{modName} {modVersion} loaded.");
        }

        void LoadConfigValues()
        {
            ReleaseSettings.Bind(Config);
            AimingSettings.On = AimingSettings.FovAndRmbHold.Value;

            // The game computes its own sway only when the aim, the pose or the weapon changes, so a change of the switch asks for it again.
            IsLookSway.SettingChanged += (_, __) => { if (Comfort.Common.Singleton<EFT.GameWorld>.Instance?.MainPlayer != null && Comfort.Common.Singleton<EFT.GameWorld>.Instance.MainPlayer.ProceduralWeaponAnimation != null) Comfort.Common.Singleton<EFT.GameWorld>.Instance.MainPlayer.ProceduralWeaponAnimation.UpdateSwayFactors(); };
            IsNoAimStartSwing.SettingChanged += (_, __) => { if (Comfort.Common.Singleton<EFT.GameWorld>.Instance?.MainPlayer != null && Comfort.Common.Singleton<EFT.GameWorld>.Instance.MainPlayer.ProceduralWeaponAnimation != null) Comfort.Common.Singleton<EFT.GameWorld>.Instance.MainPlayer.ProceduralWeaponAnimation.UpdateWeaponVariables(); };

            // Config naming convention: "Enable X" for master toggles, "X strength" for magnitude scalars, "X speed"
            // for lerp or chase rates, "X during ADS" for ADS-specific multipliers, and an "(advanced)" suffix on
            // technical knobs.

            LookTrackingThreshold = Locked(CFG_MOTION,
                "Movement detection threshold (advanced)",
                0.001f,
                new ConfigDescription(
                    "Per-frame movement distance in metres above which the player is considered moving. Default 0.001 works for typical EFT walking speeds.",
                    new AcceptableValueRange<float>(0.0001f, 0.01f)));

            IsActiveAimCrossAxisFix = Locked(CFG_DEVELOPER,
                "Active-aim cross-axis correction",
                true,
                Dev("Fixes cross-axis drift of the weapon. When the custom active aim tilts the weapon, our extra offsets get applied in the tilted weapon frame; this correction removes the tilt from them using the active aim's configured roll angle. Turn off to compare with and without the fix."));

            SprintLagReduction           = LockedBind(CFG_SPRINT, "Sprint viewmodel stickiness (less lag while running)", 1f, 0f, 1f, "Reduces the 'head moves first, body follows' feel during SPRINT look-around. Gated to active sprint only — does NOT affect ADS/walk/idle. The parallax catches up faster while sprinting: 0 = no change, 0.5 = 2.5x faster, 1 = 4x faster (default).");
            SprintCouplingBreakThreshold = LockedBind(CFG_SPRINT, "Sprint coupling break threshold (deg/s)", 450f, 50f, 600f, "SUSTAINED turn speed (degrees per second) above which sprint camera coupling releases and vanilla look-lag returns. Lower = lag returns on gentler turns; higher = stays locked even during fast spins. This measures sustained speed over about 0.4 seconds, so values around 200-250 already break only on genuine spins; the default 450 keeps it locked almost always.");

            LookSpeedSmoothing = LockedBind(CFG_LOOKSWAY, "Look speed smoothing (advanced)", 80f,  0.1f, 100f, "How quickly the measured turn rate and look speed follow your mouse, as a rate per second. Higher = reacts faster; lower = smoother. It also scales the look speed limit below. Advanced: leave at the default unless you know why.");
            LookSpeedLimit   = LockedBind(CFG_LOOKSWAY, "Look speed limit (advanced)", 0.1f, 0f,   1f,   "Cap on the measured look speed, which fades parallax while you turn. The cap is this value x the smoothing value x 120, in degrees per second (default 0.1 x 80 x 120 = 960 degrees per second). 0 = look speed held at zero, so parallax never fades during turns. Advanced: leave at the default unless you know why.");

            SidestepSwayChangeSpeed         = LockedBind(CFG_DIRSWAY, "Directional sway change speed",        3f,    0.1f, 30f, "How fast the sway follows its target when the walking direction changes, per second. Higher = snappier; lower = silkier.");
            SidestepSwayDuringAds         = LockedBind(CFG_DIRSWAY, "Directional sway during ADS",          0.3f,  0f, 1f,    "Magnitude scale during ADS. 0.3 = 70% reduction. 1.0 = full magnitude during ADS.");
            DirectionalSwayInActiveAim       = LockedBind(CFG_DIRSWAY, "Directional sway during active aim",   0.3f,  0f, 1f,    "Strength multiplier for directional sway while the custom active aim is held. Combined with the ADS scale if both are active. 0.3 = 30% strength. Works like the deadzone's active-aim setting.");
            SidestepPositionX   = LockedBind(CFG_DIRSWAY, "Sidestep X position offset",           0.015f, 0f, 0.1f, "Sideways (X-axis) position offset per direction, in metres. Pure LEFT/RIGHT gives plus or minus this; diagonals give half.");
            SidestepPositionZ = LockedBind(CFG_DIRSWAY, "Sidestep Z position offset",           0.015f, 0f, 0.1f, "Depth (Z-axis) position offset per direction, in metres, paired with the sideways offset.");
            SidestepLeanZ   = LockedBind(CFG_DIRSWAY, "Sidestep Z lean strength",             0.005f, 0f, 0.3f, "Gun roll (Z rotation) per direction, the sidestep-LEAN feel, as a strength multiplier. Pure LEFT/RIGHT gives plus or minus this.");
            ForwardBackPitchX  = LockedBind(CFG_DIRSWAY, "Forward/back X pitch strength",        0.003f, 0f, 0.3f, "Gun pitch nod (X rotation) on forward/back walking, as a strength multiplier. Pure FWD/BWD gives plus or minus this.");

            ParallaxDriftSize           = LockedBind(CFG_PARALLAX, "Parallax drift size",                   1f,    0f, 3f,    "Multiplier on how far the parallax can drift (scales the limit on the recent-rotation average). 1 = default width.");
            ParallaxCatchupSpeed                = LockedBind(CFG_PARALLAX, "Parallax target catchup speed",         20f,   0.1f, 100f, "How fast the parallax target follows camera rotation, per second. Higher = snappier.");
            ParallaxOutputSmoothing = LockedBind(CFG_PARALLAX, "Parallax output smoothing",             10f,   0.1f, 50f,  "Final output smoothing rate, per second. Lower = silkier, higher = more responsive.");
            ParallaxRecoverySpeed = LockedBind(CFG_PARALLAX, "Parallax recovery speed (1/s)", 1f, 0.1f, 10f, "How quickly the weapon re-centres after a turn stops, per second (the fade of the remembered turn). Higher = faster realign; it also shortens how far the weapon trails during a long turn. 1 = original.");
            ParallaxMaxRifles              = LockedBind(CFG_PARALLAX, "Parallax max magnitude (rifles)",       0.02f, 0f, 1.0f,  "Maximum parallax amount for non-pistol weapons (a unitless cap on the rotation-based drift; 0 = no parallax). Position movement uses half this.");
            ParallaxMaxPistols       = LockedBind(CFG_PARALLAX, "Parallax max magnitude (pistols)",      0.015f, 0f, 1.0f, "Maximum parallax amount for pistols (a unitless cap on the rotation-based drift; 0 = no parallax). Tighter than rifles.");
            PistolParallaxExtra         = LockedBind(CFG_PARALLAX, "Pistol parallax extra strength",        1.5f,  0f, 5f,    "Extra parallax multiplier applied to pistols (they are lighter, so they drift more). 1 = same as rifles.");
            ParallaxInActiveAim            = LockedBind(CFG_PARALLAX, "Parallax during active aim",            0f,    0f, 3f,    "Parallax multiplier while the custom active aim is held. 0 = parallax off during active aim. 0.5 = half strength. 1 = no reduction. Works like the deadzone's active-aim setting.");
            ParallaxBalanceSubstitute      = LockedBind(CFG_PARALLAX, "Parallax weapon balance factor (advanced)", 1f,   0f, 2f,    "Fixed factor on the parallax drift limit. 1 = unchanged, 0 = no drift.");
            LookSwayLagSeconds             = LockedBind(CFG_LOOKSWAY, "Look sway lag (s)",                     0.02f, 0f, 0.1f,  "How far the upper body trails the view, as seconds of look speed: at 0.02 s a 100 deg/s look trails by 2 deg with a 3.5 kg rifle (weapon weight scales this 0.5x to 2x).");
            LookSwayMaxAngle               = LockedBind(CFG_LOOKSWAY, "Look sway max angle (deg)",             10f,    0f, 15f,   "Largest trail angle, reached on fast looks.");
            LookSwayResponse               = LockedBind(CFG_LOOKSWAY, "Look sway response (1/s)",              6f,   1f, 60f,   "How quickly the upper body follows the change in look speed, into the trail and back when the look stops; it settles in about 4.7 / this value seconds (12 = about 0.4 s). Lower = slower, softer return.");
            LookSwayWeaponPositionStrength = LockedBind(CFG_LOOKSWAY, "Weapon sway position strength", 0.75f, 0f, 10f, "How far the weapon slides sideways against a turn.");
            LookSwayWeaponRotationStrength = LockedBind(CFG_LOOKSWAY, "Weapon sway rotation strength", 2f, 0f, 10f, "How far the weapon turns (yaw) against a look.");
            LookSwayWeaponPositionSpeed = LockedBind(CFG_LOOKSWAY, "Weapon sway position speed (1/s)", 15f, 0f, 150f, "How quickly the sideways slide follows the look. Heavier weapons follow more slowly.");
            LookSwayWeaponRotationSpeed = LockedBind(CFG_LOOKSWAY, "Weapon sway rotation speed (1/s)", 6f, 0f, 15f, "How quickly the turn follows the look. Heavier weapons follow more slowly.");
            LookSwayWeaponReturnSpeed = LockedBind(CFG_LOOKSWAY, "Weapon sway return speed (1/s)", 30f, -5f, 50f, "How quickly the weapon settles back to centre. 0 or less = it does not move.");
            LookSwayWeaponInputClamp = LockedBind(CFG_LOOKSWAY, "Weapon sway rotation input clamp (advanced)", 0.01f, 0f, 0.1f, "Upper bound of the look input that drives the weapon sway.");
            LookSwayWeaponFinalClamp = LockedBind(CFG_LOOKSWAY, "Weapon sway rotation final clamp (advanced)", 0.06f, 0f, 0.1f, "Upper bound of the weapon turn before the strength is applied.");
            LookSwayWeaponAdsClamp = LockedBind(CFG_LOOKSWAY, "Weapon sway during ADS clamp", 0f, 0f, 1f, "Bound of the turn while aiming down sights, as a fraction of the input clamp. 0 = no turn.");
            LookSwayWeaponTrailBlend = LockedBind(CFG_LOOKSWAY, "Weapon sway trailing blend", 0.5f, 0f, 5f, "How much the sway follows the slightly delayed copy of itself. 0 = none, 1 = fully the delayed copy.");
            LookSwayWeaponSettleSpeed = LockedBind(CFG_LOOKSWAY, "Weapon sway settle speed (1/s)", 90f, 5f, 120f, "How quickly the weapon sway catches up with the look, per second. Higher = the sway lands during the look instead of after it stops. 18 = the old timing (sways late after a fast look).");
            IsMovementSwayOnPivot          = Locked(CFG_LOOKSWAY, "Movement sway about the look sway pivot", true, "Walking leans the shoulders, arms and weapon together about the look sway pivot instead of turning the weapon alone; first person only");
            ParallaxVerticalStrength       = LockedBind(CFG_PARALLAX, "Parallax vertical strength",            0.5f,  0f, 3f,    "Strength of the vertical parallax (the weapon drops and its muzzle dips behind the view when you look up, and the reverse when you look down) relative to the horizontal parallax. 1 = same as horizontal, 0 = no vertical parallax.");
            ShotKickRecoverySpeed     = LockedBind(CFG_PARALLAX, "Shot kick recovery speed",              50f,  0.1f, 50f, "How fast the per-shot parallax kick fades back to 0, as a rate per second. Higher = faster recovery.");
            ShotKickWeightScale  = LockedBind(CFG_PARALLAX, "Shot kick weapon-weight scale",         1f,   0.1f, 5f,  "Multiplier on weapon weight in the shot-kick calculation. Higher = lighter perceived weapon = bigger kick.");

            LeanWeaponRoll  = LockedBind(CFG_LEAN, "Lean weapon roll at full lean (deg)",  0f, -45f, 45f, "Roll/cant added at full lean (degrees at max Q/E). Positive = gun cants further INTO the lean; negative = counter-cant. Safe for aim (muzzle stays forward). This is the main knob.");
            LeanWeaponPitch = LockedBind(CFG_LEAN, "Lean weapon pitch at full lean (deg)", 0f, -45f, 45f, "Pitch added at full lean (degrees). WARNING: moves the muzzle up/down → shifts point of aim. Keep small; 0 = off.");
            LeanWeaponRollAds  = LockedBind(CFG_LEAN, "Lean weapon roll — ADS (deg)",  0f, -45f, 45f, "Roll/cant at full lean while AIMING. Independent of the hipfire value above so you can keep ADS lean tight and avoid over-rotating down the sights.");
            LeanWeaponPitchAds = LockedBind(CFG_LEAN, "Lean weapon pitch — ADS (deg)", 0f, -45f, 45f, "Pitch at full lean while AIMING. Keep tiny/zero — moves the point of aim off the reticle.");
            LeanWeaponYawAds   = LockedBind(CFG_LEAN, "Lean weapon yaw — ADS (deg)",   0f, -45f, 45f, "Yaw at full lean while AIMING. Keep tiny/zero — moves the point of aim off the reticle.");
            LeanWeaponRotSpeed = LockedBind(CFG_LEAN, "Lean weapon rotation speed", 7f, 0.5f, 30f, "How fast the lean rotation eases in and out (and blends between hipfire and ADS sets), per second. Higher = snappier; lower = silkier.");

            DeadzoneDuringActiveAim            = LockedBind(CFG_DEADZONE, "Deadzone during active aim",        0.5f,    0f, 3f,    "Deadzone strength while active aim is held. 0 = no deadzone during active aim, 1 = full strength.");
            HeadFollowWeaponSpeed   = LockedBind(CFG_DEADZONE, "Head follow weapon speed",         35f,    0.1f, 100f, "How fast the head follows the weapon, per second. Higher = snappier follow.");
            DeadzoneHorizRotScale          = LockedBind(CFG_DEADZONE, "Deadzone trigger sensitivity",      7.5f,  1f, 500f,  "Multiplier on the horizontal turn amount fed into the deadzone's memory of recent turning. Higher = more deadzone triggered by smaller turns.");
            DeadzoneIntegratorSmoothRate   = LockedBind(CFG_DEADZONE, "Deadzone memory decay (advanced)",  9f,    0.1f, 30f, "How fast the deadzone's memory of recent turning fades, per second. Higher = shorter memory.");
            DeadzoneHeadYawScale           = LockedBind(CFG_DEADZONE, "Head yaw scale with deadzone",      1.5f,  0f,   3f,  "While the deadzone is on, the head yaw (the game's own head yaw plus the deadzone offset) is multiplied by this. 1 = the offset as computed; 1.5 (default) = the tuned feel.");
            AdsHeadTiltLowHeight           = LockedBind(CFG_DEADZONE, "ADS head tilt: low sight height (m)",  0.035f, 0f, 0.2f, "Sight height above the barrel line, in metres, that gets the low sight tilt.");
            AdsHeadTiltHighHeight          = LockedBind(CFG_DEADZONE, "ADS head tilt: high sight height (m)", 0.085f, 0f, 0.3f, "Sight height above the barrel line, in metres, that gets the high sight tilt.");

            HeadbobActiveAimAttenuation    = LockedBind(CFG_HEADBOB, "Headbob during active aim",         1f,   0f, 1f,  "Scales ALL headbob contributions while active-aim is held. 0 = no headbob. 1 = full headbob.");

            HeadbobPunchPitchDeg           = LockedBind(CFG_HEADBOB, "Punch: pitch impulse (deg)",          0f,   0f, 3f,  "Downward pitch magnitude per WALK footstep. 0 = disabled. 0.3+ for visible thump.");
            HeadbobPunchYawDeg             = LockedBind(CFG_HEADBOB, "Punch: yaw impulse (deg)",            0f,   0f, 2f, "Asymmetric yaw magnitude per WALK footstep (L step = -, R step = +). 0 = disabled.");
            HeadbobPunchDecaySpeed         = LockedBind(CFG_HEADBOB, "Punch: decay speed",                 20f,  5f, 100f, "How fast the punch fades back to 0, per second. 20 = about a 50 ms half-life (under 0.1 seconds). Lower = lingering punch, higher = snappier. Shared between walk and sprint.");

            HeadbobRollLerpSpeed           = LockedBind(CFG_HEADBOB, "Procedural roll: lerp speed",          3f,  1f, 20f, "How fast the roll follows the per-step alternating target, per second. Higher = sharper alternation, lower = silkier wave. Shared between walk and sprint.");

            HeadbobSidestepLeanLerpSpeed   = LockedBind(CFG_HEADBOB, "Sidestep lean: lerp speed",            4f,  0.5f, 20f, "How fast the lean blends in when entering a strafe and out when leaving, per second. Higher = snappier transition.");

            WalkLoopActiveAimReduction       = LockedBind(CFG_HEADBOB_WPN, "Walk motion: reduction during active aim", 0.5f, 0f, 1f, "How much the walk motion is reduced while holding active aim (braced). 0 = full walk motion, 1 = none. Hipfire and ADS walks are unaffected.");
            WalkLoopAdsStrength              = LockedBind(CFG_HEADBOB_WPN, "Walk motion: hipfire motion kept while aiming", 0.4f, 0f, 1f,   "Fraction of the hipfire walk motion kept while aiming down sights, on top of the ADS walk. 0 = the ADS walk replaces it (if the ADS data failed to load, set this above 0 to keep some motion).");
            WalkLoopFullActivitySpeed        = LockedBind(CFG_HEADBOB_WPN, "Walk motion: full-strength speed (m/s)", 0.8f, 0.1f, 3f, "Ground speed at which the walk motion plays at full strength; below it the motion scales down with speed, so it winds down as you stop.");
            RunCarryBlendSpeed   = LockedBind(CFG_SPRINT, "Sprint offset: blend speed", 4f, 0.5f, 20f, "The offset follows EFT's run animation as it blends in and out; this speed (per second) is used only when the animation cannot be read, or when tactical sprint ends while the run animation keeps playing.");
            SprintOffsetExitSettleSeconds = LockedBind(CFG_SPRINT, "Sprint offset: exit settle time (s)", 0.4f, 0f, 1f, "When the run animation ends, the sprint offset eases out and comes to rest smoothly instead of stopping with the animation's crossfade: over twice the crossfade time, or this time if longer. 0 = leave exactly with the animation.");
            RunPanDownFullAngle = LockedBind(CFG_SPRINT, "Running pan-down: full at look-down angle (deg)", 60f, 5f, 89f, "Look-down angle at which the pan-down reaches full strength. It grows evenly from a level look up to this angle. Lower = the full drop arrives with a slighter downward look.");
            SmoothBobAndSprintOffset    = Locked(CFG_HEADBOB_WPN, "Smooth walk bob and sprint offset between frames", true, "The walk animation and the sprint offset are computed at a fixed 120 steps per second; with this on, each frame shows the point between the last two steps instead of the latest step, so the weapon does not judder when the frame rate is not a multiple of 120. Off = the previous behaviour (for comparison).");
            CornerSensorEnabled            = Locked(CFG_CORNER, "Corner adjust: side wall sensing", true, "Senses walls beside the weapon (left and right checks along the barrel, the same check EFT uses for frontal overlap). Sensing only for now: it does not move the weapon yet.");
            CornerSensorSideOffset         = LockedBind(CFG_CORNER, "Corner adjust: side probe offset (m)",  0.2f, 0.05f, 0.5f, "How far left and right of the weapon the side casts start, in metres (EFT's own sideways probe uses 0.2).");
            CornerBendDistanceSmoothing    = LockedBind(CFG_CORNER, "Corner adjust: bend distance smoothing (s)", 0.25f, 0.02f, 2f, "How quickly the bend's aim distance follows what the screen centre hits, in seconds; higher = steadier when the view crosses different geometry.");
            CornerPoseHoldTime             = LockedBind(CFG_CORNER, "Corner adjust: hold time (s)", 0.3f, 0f, 1.5f, "A wall reading is kept this long after it drops, so brief sensor gaps (the view grazing the wall) do not release the pose, in seconds.");
            CornerPoseReleaseTime          = LockedBind(CFG_CORNER, "Corner adjust: release time (s)", 0.35f, 0.02f, 2f, "How slowly the weapon returns from the corner pose once the wall is gone, in seconds.");
            CornerSideSwitchMargin         = LockedBind(CFG_CORNER, "Corner adjust: side switch margin", 0.15f, 0f, 1f, "In tight spaces with walls on both sides, the other side must be stronger by this much (a fraction from 0 to 1) before the weapon switches sides.");
            CornerSideSwitchTime           = LockedBind(CFG_CORNER, "Corner adjust: side switch time (s)", 0.2f, 0f, 1f, "How long the other side must stay stronger before the weapon switches sides, in seconds.");
            CornerConvergeFallback         = LockedBind(CFG_CORNER, "Corner adjust: aim distance when nothing is hit (m)", 50f, 5f, 300f, "If the screen centre hits nothing, the weapon aims at a point this far away, in metres.");
            CornerConvergeMinDistance      = LockedBind(CFG_CORNER, "Corner adjust: minimum aim distance (m)", 1f, 0.3f, 5f, "Closer hits are treated as this distance, so a wall in your face does not swing the weapon sideways. Aim near this range is not guaranteed to land at the centre.");
            CornerSensorLateralReach       = LockedBind(CFG_CORNER, "Corner adjust: side reach (m)",            1f, 0.1f, 1f,  "How far straight out to each side the sensor looks for a wall running alongside the weapon, in metres.");
            CornerPadAngleDeg              = LockedBind(CFG_CORNER, "Corner adjust: view padding (deg)",       20f, 0f, 30f, "A wall within this many degrees either side of the screen centre (and within the padding reach) triggers the corner adjust, before the weapon itself gets close. 0 = off.");
            CornerPadReach                 = LockedBind(CFG_CORNER, "Corner adjust: view padding reach (m)",   2f, 0.2f, 3f, "How far from your eyes the view padding looks for a wall, in metres. Closer walls push harder.");
            CornerPoseResponseTime         = LockedBind(CFG_CORNER, "Corner adjust: response time (s)",         0.15f, 0.02f, 1f, "How quickly the weapon moves into and out of the corner pose, in seconds.");
            CornerPoseAdsStrength          = LockedBind(CFG_CORNER, "Corner adjust: strength while aiming",     0.04953272f, 0f, 1f,   "Fraction of the corner pose kept while aiming down sights. 0 = none (the sights stay on target).");

            WeaponNoiseFrequency           = LockedBind(CFG_HEADBOB_WPN, "Weapon noise: frequency",             2f,    0.05f, 5f, "Perlin time scale. 0.5 = slow drift (1 cycle ~2s). 2.0 = faster tremor. Lower = more drift-like, higher = more vibration-like.");
            WeaponNoiseAdsAttenuation      = LockedBind(CFG_HEADBOB_WPN, "Weapon noise: ADS attenuation",       1f,   0f, 1f,    "Scales noise magnitude during ADS. 1 = no attenuation, 0 = disabled while aiming.");
            WeaponNoiseActiveAimAttenuation = LockedBind(CFG_HEADBOB_WPN, "Weapon noise: active-aim attenuation", 1f,  0f, 1f,    "Scales noise magnitude during active aim. 1 = no attenuation.");

            // Running animation override.

            RunningWeapSizeOverride = LockedBind(CFG_SPRINT,
                "Uniform running animation: weapon length (cells)",
                5f, 1f, 8f,
                "Weapon length, in cells, that the running animation is set to during normal sprint when the override is on. 5 = the length-5 animation (default). 2 = compact one-handed run. Higher = bigger/heavier-looking carry. The range follows EFT's weapon cell width spectrum (1-8).");

            RunningOverrideMinCellWidth = Locked(CFG_SPRINT,
                "Uniform running animation: minimum weapon length (cells)",
                3,
                new ConfigDescription(
                    "Skip the running animation override for weapons whose natural cell width is BELOW this. 3 (default) includes carbines; 4 = only true primaries (rifles, DMRs, snipers); SMGs / PDWs stay vanilla either way at 4. Pistols are always skipped regardless.",
                    new AcceptableValueRange<int>(1, 8)));

            // Wall pull-back: three fixed rates, set once on the local player's effector (WallPullBack).

            WallPullBackPoseRate = LockedBind(CFG_STOW,
                "Weapon drawback blend speed",
                9f, 0.5f, 20f,
                "How fast the pull-back pose and its camera shift blend in and out near walls, as a rate per second (each frame closes this x frame time of the remaining gap). Default 9. Vanilla = 10.");

            WallPullBackInRate = LockedBind(CFG_STOW,
                "Weapon drawback engage speed",
                14f, 1f, 30f,
                "How fast the weapon pulls back into a wall collision, as a rate per second. Default 14. Vanilla = 5. Higher = quicker engage.");

            WallPullBackOutRate = LockedBind(CFG_STOW,
                "Weapon drawback return speed",
                8f, 1f, 30f,
                "How fast the weapon returns toward neutral after the wall clears, as a rate per second. Default 8. Vanilla = 5. Higher = snappier release.");

            StowTransitionTime = LockedBind(CFG_STOW, "Stow transition time (s)", 0.3f, 0.05f, 1.5f,
                "How long the hand-keyed port-arms stow takes to move in, in seconds (crossfades from short-stock).");
            StowExitTime = LockedBind(CFG_STOW, "Stow exit time (s)", 0.375f, 0.05f, 1.5f,
                "How long the stow takes to return to the shoulder once the wall clears, in seconds.");
            StowRightLeftElbowDown = LockedBind(CFG_STOW, "Right stow: left elbow lower (m)", 0.2f, -0.5f, 1f, "Extra downward offset of the left elbow IK bend goal during the right-side stow, on top of the stow left elbow values (player frame). Higher = lower elbow.");
            StowRightPitch = LockedBind(CFG_STOW, "Right stow correction: pitch (deg)", -5.433645E-07f, -90f, 90f, "Added to the mirrored left stow when stowing to the right (stance-layer rotation X). Tune with the pose editor.");
            StowRightYaw   = LockedBind(CFG_STOW, "Right stow correction: yaw (deg)", 15.08108f, -90f, 90f, "Added to the mirrored left stow when stowing to the right (stance-layer rotation Y).");
            StowRightRoll  = LockedBind(CFG_STOW, "Right stow correction: roll (deg)", -15.08108f, -90f, 90f, "Added to the mirrored left stow when stowing to the right (stance-layer rotation Z).");
            StowRightX     = LockedBind(CFG_STOW, "Right stow correction: left-right (m)", -0.01081081f, -0.5f, 0.5f, "Added to the mirrored left stow when stowing to the right; positive = right.");
            StowRightY     = LockedBind(CFG_STOW, "Right stow correction: toward-away (m)", 0.002702702f, -0.5f, 0.5f, "Added to the mirrored left stow when stowing to the right; positive = away along the barrel.");
            StowRightZ     = LockedBind(CFG_STOW, "Right stow correction: up-down (m)", -0.05945946f, -0.5f, 0.5f, "Added to the mirrored left stow when stowing to the right; positive = up.");
            JumpTakeoffDip     = LockedBind(CFG_JUMP, "Takeoff dip strength", 0.4f, -2f, 2f, "Brief downward dip when a moving jump starts, as a strength multiplier. Negative flips the direction.");
            JumpLandingDip     = LockedBind(CFG_JUMP, "Landing dip strength", 0.8f, -2f, 2f, "Downward dip on touchdown, scaled by fall speed, as a strength multiplier. Negative flips the direction.");
            JumpAirborneTilt   = LockedBind(CFG_JUMP, "Airborne camera tilt", 0.1f, -1f, 1f, "Camera pitch follow of vertical speed, as a multiplier: up while rising, down while falling. Negative flips it.");
            JumpDropStartDelay = LockedBind(CFG_JUMP, "Ledge drop: start delay (s)", 0.3f, 0f, 1.5f, "Seconds of falling before the drop motion starts (0%), so small steps never shake.");
            JumpDropFullAt     = LockedBind(CFG_JUMP, "Ledge drop: full at (s)", 1f, 0.3f, 4f, "Seconds of falling at which the drop motion reaches 100%; it ramps linearly from the start delay.");
            JumpSuppressVanillaMotion = Locked(CFG_JUMP, "Suppress vanilla airborne motion reaction", true,
                "Masks EFT's own airborne camera/weapon reaction during a jump or drop, restored 0.6 seconds after landing, so this motion is not doubled by the vanilla thud.");
            SharedAimFadeTime          = LockedBind(CFG_SHARED, "Aim fade time (s)", 0.25f, 0.02f, 2f, "Time the shared aim (ADS) weight takes to go fully in or out, for every layer that follows it.");
            SharedSprintFadeTime       = LockedBind(CFG_SHARED, "Sprint fade time (s)", 0.25f, 0.02f, 2f, "Time the shared sprint weight takes to go fully in or out. Every layer that follows the sprint weight uses this one time.");
            SharedTacSprintFadeTime    = LockedBind(CFG_SHARED, "Tac sprint fade time (s)", 0.25f, 0.02f, 2f, "Time the shared tac sprint weight takes to go fully in or out, for every layer that follows it.");
            SharedHandsBusyFadeTime    = LockedBind(CFG_SHARED, "Busy hands fade time (s)", 0.12f, 0.02f, 2f, "Time the shared busy-hands weight (reload, checks, inspect) takes to go fully in or out, for every layer that follows it.");

            StowLeftElbowX = LockedBind(CFG_STOW, "Stow left elbow: right offset (m)", -0.15f, -1f, 1f,
                "Left elbow IK bend-goal offset during the custom stow, player-frame X (positive ≈ right). Vanilla's stow elbow data is tuned for the chest pose and leaves the left elbow mid-screen with a high-port stow — pull it left (negative) / down to clear the view.");
            StowLeftElbowY = LockedBind(CFG_STOW, "Stow left elbow: up offset (m)", -0.5f, -1f, 1f,
                "Left elbow IK bend-goal offset along the player's up axis, in metres (positive = up). Negative pulls the elbow down out of the screen centre. Default -0.5 (the range extends to plus or minus 1).");
            StowLeftElbowZ = LockedBind(CFG_STOW, "Stow left elbow: forward offset (m)", 0f, -1f, 1f,
                "Left elbow IK bend-goal offset, player-frame Z (positive ≈ forward).");

            IsTacSprintRightElbowEnabled = Locked(CFG_TACSPRINT,
                "Adjust right elbow during tac sprint",
                true,
                "Moves the right arm's elbow IK bend goal while tac sprinting, so the trigger-arm pose can be tuned for the compact hold. Offsets below are player-frame (x ≈ right, y ≈ up, z ≈ forward); all zero = vanilla. Blends in/out smoothly with tac sprint.");
            TacSprintRightElbowX = LockedBind(CFG_TACSPRINT, "Tac sprint right elbow: right offset (m)", 0f, -1f, 1f,
                "Right elbow offset, player-frame X (positive ≈ right).");
            TacSprintRightElbowY = LockedBind(CFG_TACSPRINT, "Tac sprint right elbow: up offset (m)", -0.3f, -1f, 1f,
                "Right elbow offset, player-frame Y (positive ≈ up).");
            TacSprintRightElbowZ = LockedBind(CFG_TACSPRINT, "Tac sprint right elbow: forward offset (m)", 0f, -1f, 1f,
                "Right elbow offset, player-frame Z (positive ≈ forward).");
        }

        // Description for a developer setting: shown only when the configuration manager shows advanced settings.
        static ConfigDescription Dev(string desc, AcceptableValueBase range = null)
            => new ConfigDescription(desc, range, new ConfigurationManagerAttributes { IsAdvanced = true });

        // Locked twins of Bind for entries fixed in the release: same description and range.
        static ConfigEntry<float> LockedDev(string section, string key, float value, float min, float max, string desc)
            => Locked(section, key, value, Dev(desc, new AcceptableValueRange<float>(min, max)));

        static ConfigEntry<float> LockedBind(string section, string key, float value, float min, float max, string desc)
            => Locked(section, key, value, new ConfigDescription(desc, new AcceptableValueRange<float>(min, max)));

        // Entries fixed in the release live in a file that is never written: no longer settings the player can change.
        static ConfigFile _lockedConfig;
        internal static ConfigFile LockedConfig
        {
            get
            {
                if (_lockedConfig == null)
                {
                    string path = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "aero.fptweak.locked.cfg");
                    if (System.IO.File.Exists(path))
                        BepInEx.Logging.Logger.CreateLogSource("Aero.FPTweak").LogWarning("'" + path + "' exists; its values are ignored, the fixed entries stay at their constants.");
                    _lockedConfig = new ConfigFile(path, false);
                    _lockedConfig.SaveOnConfigSet = false;
                }
                return _lockedConfig;
            }
        }

        // The value is always the constant, whatever the file held.
        internal static ConfigEntry<T> Locked<T>(string section, string key, T value, ConfigDescription desc)
        {
            ConfigEntry<T> entry = LockedConfig.Bind(section, key, value, desc);
            entry.Value = value;
            return entry;
        }

        internal static ConfigEntry<T> Locked<T>(string section, string key, T value, string desc)
            => Locked(section, key, value, new ConfigDescription(desc));

        void RegisterPatches()
        {
            // Patches register by feature group: one failure turns off only its feature.
            bool fika = AccessTools.TypeByName("Fika.Core.Main.ClientClasses.HandsControllers.FikaClientFirearmController") != null;
            PatchRegistration.Register("WeaponStats", PatchRegistration.NoRequirements,
                new WeaponStatsUpdatePatch(), new Patch_WeaponVariablesChanged(), new WeaponFiredPatch());
            PatchRegistration.Register("HandLayerCamera", PatchRegistration.Requires("WeaponStats", "CameraRefresh"),
                new HandLayerCameraPatch());
            PatchRegistration.Register("CornerShot", PatchRegistration.Requires("WeaponStats", "HandLayerCamera"),
                new CornerBend.InitiateShotPatch(), fika ? new CornerBend.FikaInitiateShotPatch() : null);
            PatchRegistration.Register("LaserDraw", PatchRegistration.NoRequirements,
                new LaserDrawCorrection.LateUpdatePatch());
            PatchRegistration.Register("SwayFactors", PatchRegistration.NoRequirements,
                new SwayFactorsPatch());
            PatchRegistration.Register("AimStartSwing", PatchRegistration.NoRequirements, new AimStartSwingPatch());
            PatchRegistration.Register("StepSound", PatchRegistration.NoRequirements,
                new StepSoundPatch());
            PatchRegistration.Register("LookSwayShoulders", PatchRegistration.Requires("HandLayerCamera"),
                new Patch_LookSwayIkProcess(), new Patch_LookSwaySetShoulders());
            PatchRegistration.Register("HeadRotation", PatchRegistration.NoRequirements,
                new HeadRotationPatch());
            PatchRegistration.Register("VanillaHeadbob", PatchRegistration.Requires("HeadRotation"),
                new Patch_VanillaHeadbobScale());   // intensity modifier (prefix scales toward rest)
            VanillaBobOverrideLoader.Load();            // load per-weapon overrides from Aero.FPTweak.Overrides.txt (next to the DLL)

            Patch_SpringTickBlend.Enable();

            // Uniform running-animation override via WeapSizeModifier.
            PatchRegistration.Register("WeaponSizeOverride", PatchRegistration.Requires("WeaponStats", "CameraRefresh"),
                new Patch_WeaponSizeOverride());
            PatchRegistration.Register("SprintExit", PatchRegistration.NoRequirements,
                new SprintExitFade.Patch(), new Patch_InitiateShot_SprintExitCheck());
            PatchRegistration.Register("SprintPanDown", PatchRegistration.Requires("WeaponStats", "CameraRefresh"),
                new SprintOffset.PanDownAfterShiftWeaponRoot());

            // TurnAway stow upgrades: quick stow (face-on-wall) + custom stow pose.
            PatchRegistration.Register("TurnAwayStow", PatchRegistration.Requires("WeaponStats"),
                new Patch_TurnAwayStow());

            // Sprint camera coupling on the body-yaw chase (the lag channel).
            PatchRegistration.Register("BodyCoupling", PatchRegistration.Requires("WeaponStats"),
                new Patch_SprintBodyCoupling(), new Patch_SprintToIdleBodyCoupling());
        }

        // Maximum DeltaTime to feed downstream lerps. On lag spikes
        // Time.unscaledDeltaTime can jump to 0.5s or higher; without this clamp,
        // the accumulator would request hundreds of sim steps in one frame ("spiral
        // of death") and any non-clamped per-frame math would blow up. 0.1s
        // corresponds to a 10 fps floor — slower than that, the player has bigger
        // problems than animation accuracy.
        const float MAX_DELTA_TIME = 0.1f;

        // Hard cap on sim ticks per render frame. With MAX_DELTA_TIME=0.1s and
        // SIM_HZ=120 the worst case is 12 ticks — generous, but the cap prevents
        // any future increase to MAX_DELTA_TIME from triggering spiral-of-death.
        const int MAX_SIM_STEPS_PER_FRAME = 16;

        bool _zoomFailed;

        void Update()
        {
            DeltaTime = Mathf.Min(UnityEngine.Time.unscaledDeltaTime, MAX_DELTA_TIME);
            Time += DeltaTime;
            UpdateCostLog.Begin();

            // A failing zoom switches off the zoom alone, not the rest of FPTweak.
            if (AimingSettings.On && !_zoomFailed) try { Zoom.Tick(); } catch (System.Exception e) { Logger.LogError("[Zoom] tick failed: " + e); _zoomFailed = true; }

            VanillaBobTuner.PollHotkey();
            UpdateCostLog.Mark(0);

            // Fika sync: poll local state and broadcast on flip. Runs only when Awake
            // loaded the sync assembly.
            if (_fikaAvailable)
                PollFikaBroadcast();
            UpdateCostLog.Mark(1);

            // Shared transition weights are published before the fixed-step simulation, so the simulated layers and
            // the camera-time layers of this frame read the same values. The hand-layer pass call is then a no-op.
            PublishSharedWeights();
            AdsHeadTilt.Update(UnityEngine.Time.deltaTime);
            UpdateCostLog.Mark(2);

            // Fixed-timestep accumulator loop: snapshot prev, step, repeat until the accumulator is drained; SimAlpha
            // tells render accessors how far between (prev, current) the frame is. The look models need this frame's
            // step count before the first step; the clock returns it up front. If the step cap is hit the clock drops
            // the backlog (better to drop a frame's sim than freeze the game).
            int steps = _clock.Advance(DeltaTime);
            // Real frame time, uncapped on purpose: DeltaTime is capped at 0.1 s, but the look turn spans the whole
            // frame.
            RaidReferences.Track(Comfort.Common.Singleton<EFT.GameWorld>.Instance?.MainPlayer);
            LookMotion.BeginFrame(Comfort.Common.Singleton<EFT.GameWorld>.Instance?.MainPlayer, steps, UnityEngine.Time.unscaledDeltaTime);
            for (int i = 0; i < steps; i++) Simulate(SIM_DT);
            SimAlpha = _clock.Alpha;
            UpdateCostLog.Mark(3);

            JumpFeel.Tick(UnityEngine.Time.deltaTime);
            UpdateCostLog.Mark(4);

            // Merged Viewmodel subsystem render-rate tick.
            ViewmodelMod.Plugin.Update();
            UpdateCostLog.Mark(5);
            UpdateCostLog.End();
        }

        // Diagnostic: step times of Update, logged when one call takes 50 ms or more (see UpdateCost).
        static readonly UpdateCost UpdateCostLog = new UpdateCost("FPTweakPlugin.Update",
            "hotkeys", "fika broadcast", "shared weights", "simulation", "jump", "viewmodel");

        static void PublishSharedWeights()
        {
            if (!Comfort.Common.Singleton<EFT.GameWorld>.Instantiated) return;
            EFT.Player p = Comfort.Common.Singleton<EFT.GameWorld>.Instance.MainPlayer;
            if (p == null || !p.IsYourPlayer) return;
            SharedTransitionWeights.Update(p, p.ProceduralWeaponAnimation, p.HandsController as EFT.Player.FirearmController);
        }

        // Fixed-timestep simulation entry point. Called 0..MAX_SIM_STEPS_PER_FRAME times per render frame from the
        // accumulator loop in Update(). Each call receives the constant SIM_DT (1/SIM_HZ), so internal dt * rate lerp
        // formulas converge at the same per-second rate at every frame rate. Each controller snapshots its visual
        // outputs (_prev = _current; _current = ComputeOutput()) inside its own Simulate method so the render-time
        // accessors can interpolate.
        void Simulate(float dt)
        {
            LookMotion.Simulate(dt);
            FootfallTiming.UpdateStep();
            DirectionalSway.Simulate(dt);
            Parallax.Simulate(dt);
            LookSway.Simulate(dt);
            LeanRotationController.Simulate(dt);
            WeaponDeadzone.Simulate(dt);
            HeadbobController.Update(dt);
            ShoulderPivotBob.Update(dt);
            SprintOffset.Update(dt);
        }

        void OnGUI()
        {
            VanillaBobTuner.Render();
        }
    }
}
