using BepInEx.Configuration;
using Aero.FPTweak.Aiming;
using Aero.FPTweak.Gestures;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Every setting the player sees, bound in the order the settings screen shows them: categories in the order of their
    // first entry, and inside a category a falling Order, so the order of the lines below is the order on screen. A
    // category lists its switches first, then keys, choices and sliders grouped by feature. The fields stay in the
    // classes that read them; this class only binds them, and runs before ViewmodelMod.Plugin.Init attaches its
    // change handlers.
    internal static class ReleaseSettings
    {
        static int _order;

        static ConfigEntry<T> Add<T>(ConfigFile config, string section, string key, T value, string description, AcceptableValueBase range = null) =>
            config.Bind(section, key, value, new ConfigDescription(description, range, new ConfigurationManagerAttributes { Order = _order-- }));

        static ConfigEntry<bool> Toggle(ConfigFile config, string section, string key, bool value, string description) => Add(config, section, key, value, description);

        static ConfigEntry<KeyCode> Key(ConfigFile config, string section, string key, KeyCode value, string description) => Add(config, section, key, value, description);

        static ConfigEntry<T> Choice<T>(ConfigFile config, string section, string key, T value, string description) => Add(config, section, key, value, description);

        static ConfigEntry<float> Slider(ConfigFile config, string section, string key, float value, float min, float max, string description) =>
            Add(config, section, key, value, description, new AcceptableValueRange<float>(min, max));

        static ConfigEntry<int> Whole(ConfigFile config, string section, string key, int value, int min, int max, string description) =>
            Add(config, section, key, value, description, new AcceptableValueRange<int>(min, max));

        internal static void Bind(ConfigFile config)
        {
            // Nothing is written while the settings are bound; the file is saved once at the end.
            bool saveOnSet = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try { BindAll(config); }
            finally { config.SaveOnConfigSet = saveOnSet; }
            try { config.Save(); }
            catch (System.Exception e) { PluginLog.LogWarning("The settings file could not be saved, the values stay in use: " + e.Message); }
        }

        static void BindAll(ConfigFile config)
        {
            _order = 1000;

            FPTweakPlugin.IsLookSway = Toggle(config, "Looking around", "Look sway", true, "Arms and weapon trail behind a turn. Also covers Weapon slide strength. Off = the game's own sway.");
            FPTweakPlugin.IsParallax = Toggle(config, "Looking around", "Parallax", true, "Weapon drifts off centre during a turn and comes back. Also covers Shot kick strength.");
            FPTweakPlugin.IsViewDelay = Toggle(config, "Looking around", "View delay", true, "The weapon holds still for a moment while the view turns.");
            FPTweakPlugin.IsAdsHeadTilt = Toggle(config, "Looking around", "Head tilt while aiming", true, "Head leans to the stock while aiming.");
            FPTweakPlugin.IsNoAimStartSwing = Toggle(config, "Looking around", "No swing when starting to aim", true, "Heavy or low-ergonomics weapons no longer swing to one side and back when you start aiming. Off = the game's own swing.");
            FPTweakPlugin.ParallaxStrength = Slider(config, "Looking around", "Parallax strength", 6f, 0f, 20f, "Weapon drifts off centre during a turn and comes back. 0 = off.");
            FPTweakPlugin.ParallaxWhileAiming = Slider(config, "Looking around", "Parallax while aiming", 0.7f, 0f, 1f, "Share of the hipfire amount.");
            FPTweakPlugin.ParallaxOnIronSights = Slider(config, "Looking around", "Parallax on iron sights", 0.5f, 0f, 2f, "Parallax strength while aiming through iron sights with a stock. 1 = same as other sights.");
            FPTweakPlugin.ParallaxWithoutStock = Slider(config, "Looking around", "Parallax without a stock", 1f, 0f, 2f, "Parallax strength for weapons without a shoulder stock. Pistols and weapons with a folded or removed stock count as without a stock.");
            FPTweakPlugin.ParallaxWithoutStockOnIronSights = Slider(config, "Looking around", "Parallax without a stock on iron sights", 0.5f, 0f, 2f, "Parallax strength while aiming through iron sights without a stock. Pistols and weapons with a folded or removed stock count as without a stock. Applies while aiming.");
            FPTweakPlugin.LookSwayMulti = Slider(config, "Looking around", "Look sway strength", 2f, 0f, 3f, "Arms and weapon trail behind a turn. 0 = off.");
            FPTweakPlugin.LookSwayVerticalStrength = Slider(config, "Looking around", "Look sway up/down", 0.5f, 0f, 2f, "Share of the look sway that moves up and down.");
            FPTweakPlugin.LookSwayInAds = Slider(config, "Looking around", "Look sway while aiming", 0.15f, 0f, 1f, "Share of the hipfire amount.");
            FPTweakPlugin.LookSwayInActiveAim = Slider(config, "Looking around", "Look sway in active aim", 0.25f, 0f, 1f, "Share of the hipfire amount; also covers Weapon slide strength.");
            FPTweakPlugin.LookSwayPivot = Slider(config, "Looking around", "Look sway turning point", 2.2f, 0f, 3f, "0 = between the shoulders, 1 = shoulder, 2 = grip hand, 3 = support hand.");
            FPTweakPlugin.ViewDelayStrength = Slider(config, "Looking around", "View delay strength", 2.5f, 0f, 5f, "The weapon holds still for a moment while the view turns. 0 = off.");
            FPTweakPlugin.ViewDelayWhileAiming = Slider(config, "Looking around", "View delay while aiming", 1.5f, 0f, 3f, "Multiplier on View delay strength.");
            FPTweakPlugin.LookSwayWeaponStrength = Slider(config, "Looking around", "Weapon slide strength", 0.1f, 0f, 2f, "Weapon slides and turns in the hands during a turn. 0 = off.");
            FPTweakPlugin.ShotKickScale = Slider(config, "Looking around", "Shot kick strength", 0.1f, 0f, 5f, "Extra drift from each shot. 0 = off.");
            FPTweakPlugin.AdsHeadTiltLow = Slider(config, "Looking around", "Head tilt on low sights (deg)", 7f, 0f, 15f, "Head leans to the stock while aiming over low sights. 0 = none.");
            FPTweakPlugin.AdsHeadTiltHigh = Slider(config, "Looking around", "Head tilt on high sights (deg)", 1.5f, 0f, 15f, "Head leans to the stock while aiming over tall sights. 0 = none.");

            FPTweakPlugin.IsWalkMotion = Toggle(config, "Walking and leaning", "Walk motion", true, "The weapon walk animation, from the hip and while aiming.");
            FPTweakPlugin.IsSidestepSway = Toggle(config, "Walking and leaning", "Sidestep sway", true, "Weapon leans into sidesteps and dips walking forward or back.");
            FPTweakPlugin.IsIdleHandTremor = Toggle(config, "Walking and leaning", "Idle hand tremor", true, "Tiny constant movement of the weapon.");
            FPTweakPlugin.IsLeanWeaponTurn = Toggle(config, "Walking and leaning", "Weapon turn when leaning", true, "Weapon turns toward the lean, hipfire only.");
            FPTweakPlugin.WalkLoopExaggeration = Slider(config, "Walking and leaning", "Walk motion strength", 1f, 0f, 6f, "Size of the weapon walk animation. 0 = off.");
            FPTweakPlugin.AimWalkIntensity = Slider(config, "Walking and leaning", "Walk motion while aiming", 0.5f, 0f, 4f, "Size of the walk motion seen through the sights.");
            FPTweakPlugin.SidestepSwayStrength = Slider(config, "Walking and leaning", "Sidestep sway strength", 0.1f, 0f, 5f, "Weapon leans into sidesteps and dips walking forward or back. 0 = off.");
            FPTweakPlugin.LeanWeaponYaw = Slider(config, "Walking and leaning", "Weapon turn when leaning (deg)", 15f, -45f, 45f, "Weapon turns toward the lean, hipfire only. 0 = off.");
            FPTweakPlugin.WeaponNoiseMagnitudeDeg = Slider(config, "Walking and leaning", "Idle hand tremor (deg)", 0.05f, 0f, 1f, "Tiny constant movement of the weapon. The value applies to a 3.5 kg weapon at the default of Weapon weight influence on motion; lighter weapons move less and heavier ones more. It eases while holding breath. 0 = off.");
            FPTweakPlugin.WeightInfluenceMulti = Slider(config, "Walking and leaning", "Weapon weight influence on motion", 1f, 0f, 2f, "How much the weapon weight changes the motion.");

            FPTweakPlugin.IsHeadbob = Toggle(config, "Camera motion", "Headbob", true, "Master switch for the camera steps, roll and sidestep tilt.");
            FPTweakPlugin.IsWeaponCameraBob = Toggle(config, "Camera motion", "Weapon animation camera bob", true, "Changes how far weapon animations move the camera. Off = the game's own amount for every weapon, also for those with their own value.");
            FPTweakPlugin.IsJumpCamera = Toggle(config, "Camera motion", "Jump and landing camera", true, "Camera dips and tilts on jumps, landings and ledge drops. Off = the game's own motion.");
            FPTweakPlugin.VanillaBobTunerKey = Key(config, "Camera motion", "Per-weapon camera motion tuner key", KeyCode.F2, "Opens the panel that sets Weapon animation camera bob per weapon.");
            FPTweakPlugin.HeadbobAdsAttenuation = Slider(config, "Camera motion", "Headbob while aiming", 0.3f, 0f, 1f, "Share of the hipfire amount.");
            FPTweakPlugin.SprintStepKick = Slider(config, "Camera motion", "Sprint step kick strength", 1f, 0f, 10f, "Small camera kick per sprint step; 1 = 0.5 deg down, 0.2 deg sideways. 0 = off.");
            FPTweakPlugin.HeadbobRollDeg = Slider(config, "Camera motion", "Camera roll while walking (deg)", 0.4f, 0f, 3f, "Camera rolls with each step. 0 = off.");
            FPTweakPlugin.HeadbobRollSprintDeg = Slider(config, "Camera motion", "Camera roll while sprinting (deg)", 2.4f, 0f, 6f, "Camera rolls with each step while sprinting. 0 = off.");
            FPTweakPlugin.HeadbobSidestepLeanDeg = Slider(config, "Camera motion", "Camera tilt when sidestepping (deg)", 3f, 0f, 10f, "Camera tilts toward the side you step to. 0 = off.");
            FPTweakPlugin.VanillaHeadbobIntensity = Slider(config, "Camera motion", "Weapon animation camera bob strength", 3f, 0f, 5f, "Base value for every weapon without its own value in Aero.FPTweak.Overrides.txt. 1 = the game's own, 0 = off.");
            FPTweakPlugin.JumpFeelStrength = Slider(config, "Camera motion", "Jump and landing camera strength", 2f, 0f, 3f, "Camera dips and tilts on a moving jump and its landing. 0 = the game's own motion.");
            FPTweakPlugin.JumpFallFeelStrength = Slider(config, "Camera motion", "Ledge drop camera strength", 2f, 0f, 3f, "Camera tilts and dips when dropping off a ledge. 0 = the game's own motion.");

            ViewmodelMod.Plugin._CustomWeaponPosition = Toggle(config, "Weapon position", "Custom weapon position", true, "Resting position of the weapon, the per-weapon offsets and the crouched pose. Off = the game's own position.");
            ViewmodelMod.Plugin._AimPushEnabled = Toggle(config, "Weapon position", "Shoulder push when aiming", true, "Weapon pushes out and settles as you aim in.");
            ViewmodelMod.Plugin._AimPushStrength = Slider(config, "Weapon position", "Shoulder push strength", 0.2f, 0f, 2f, "Weapon pushes out and settles as you aim in. 0 = off.");
            ViewmodelMod.Plugin._CrouchPoseStrength = Slider(config, "Weapon position", "Crouch pose strength", 1f, 0f, 2f, "How much of the crouched weapon pose is applied. 0 = off.");

            ViewmodelMod.Plugin._BracedEnabled = Toggle(config, "Active aim", "Active aim", true, "Turns active aim on or off.");
            ViewmodelMod.Plugin._BracedKey = Key(config, "Active aim", "Active aim key", KeyCode.Mouse4, "Hold to enter active aim, release to leave it.");
            ViewmodelMod.Plugin._BracedTransitionSpeed = Slider(config, "Active aim", "Active aim speed", 3.4f, 0.5f, 20f, "How fast the weapon moves into the pose.");
            ViewmodelMod.Plugin._PistolActiveAimPoseStrength = Slider(config, "Active aim", "Pistol active aim pose strength", 1f, 0f, 2f, "How much of the pistol pose is applied.");
            ViewmodelMod.Plugin._ActiveAimSettleStrength = Slider(config, "Active aim", "Active aim settle strength", 1f, 0f, 1.5f, "Bump and small head dip when the pose is reached. 0 = off.");

            FPTweakPlugin.IsSprintPose = Toggle(config, "Sprint", "Sprint pose", true, "Off = the game's own sprint pose. While it is on, the weapon also lowers when you look down; see Lower the weapon when looking down.");
            FPTweakPlugin.IsSprintCameraCoupling = Toggle(config, "Sprint", "Weapon follows the view while sprinting", true, "The weapon stays with the view in sprint turns; very fast spins let it trail. Off = the game's own trailing.");
            FPTweakPlugin.IsRunningWeapSizeOverrideEnabled = Toggle(config, "Sprint", "Same running animation for all long weapons", true, "All long weapons, not pistols, use the same running animation whatever their length.");
            FPTweakPlugin.IsSmoothSprintReturn = Toggle(config, "Sprint", "Smooth return after sprint", true, "The weapon swings back to idle on a spring after a sprint. Off = a shorter, plain ease back to idle. Part of Sprint pose, so it does nothing while that is off.");
            ViewmodelMod.Plugin._TacSprintEnabled = Toggle(config, "Sprint", "Tac sprint", true, "Sprinting becomes a tactical sprint when the weapon is light, short and handy enough.");
            FPTweakPlugin.RunPanDownStrength = Slider(config, "Sprint", "Lower the weapon when looking down", 0.5f, 0f, 2f, "Share of the raised position given up. 0 = off. Part of Sprint pose, so it does nothing while that is off.");
            ViewmodelMod.Plugin._TacSprintPoseStrength = Slider(config, "Sprint", "Tac sprint pose strength", 1f, 0f, 2f, "How much of the weapon pose is applied. 0 = the game's own pose.");
            ViewmodelMod.Plugin._TacSprintMaxWeight = Slider(config, "Sprint", "Tac sprint: heaviest weapon (kg)", 5.1f, 1f, 15f, "Heaviest weapon that can tactical sprint. Bullpups get 0.65 kg more.");
            ViewmodelMod.Plugin._TacSprintMaxCells = Whole(config, "Sprint", "Tac sprint: longest weapon (cells)", 6, 1, 10, "Longest weapon, in inventory cells, that can tactical sprint.");
            ViewmodelMod.Plugin._TacSprintMinErgonomics = Slider(config, "Sprint", "Tac sprint: lowest ergonomics", 35f, 0f, 100f, "Lowest ergonomics that can tactical sprint. 0 = no minimum.");

            FPTweakPlugin.IsCornerAdjust = Toggle(config, "Walls and corners", "Corner adjust", true, "Weapon shifts, dips and cants away from a corner.");
            FPTweakPlugin.CornerBendEnabled = Toggle(config, "Walls and corners", "Corner shots hit the screen centre", true, "Hipfire shots near a corner go where you look.");
            FPTweakPlugin.IsWallStow = Toggle(config, "Walls and corners", "Wall stow", true, "Weapon is raised when you stand against a wall. Off = the game's own stow.");
            FPTweakPlugin.IsWallPullBack = Toggle(config, "Walls and corners", "Smoother weapon pull-back at walls", true, "Off = the game's own pull-back.");
            FPTweakPlugin.StowSide = Choice(config, "Walls and corners", "Wall stow side", FPTweakPlugin.StowSideMode.Left, "Left, Right or Auto.");
            FPTweakPlugin.QuickStowFaceDistance = Slider(config, "Walls and corners", "Wall stow distance (m)", 0.5f, 0.2f, 2f, "How close to the wall it happens.");
            FPTweakPlugin.CornerPoseStrength = Slider(config, "Walls and corners", "Corner adjust strength", 1f, 0f, 2f, "Weapon shifts, dips and cants away from a corner. 0 = off.");

            AimingSettings.FovAndRmbHold = Toggle(config, "Field of view and right mouse hold", "Field of view and right mouse hold (RESTART)", true, "Aiming field of view, wider slider and zoom, with tap to aim and hold for active aim. Off = FPTweak leaves the field of view and the right mouse button alone, for another field of view mod. Takes effect after a game restart.");
            GestureSettings.ModifierKey1 = Key(config, "Field of view and right mouse hold", "Modifier key 1", KeyCode.LeftAlt, "A key that, held with the right mouse button, leaves the press to the game's own command (Alt switches magnification). None turns the slot off.");
            GestureSettings.ModifierKey2 = Key(config, "Field of view and right mouse hold", "Modifier key 2", KeyCode.LeftControl, "A second modifier key (Ctrl switches the sight). None turns the slot off.");
            AimingSettings.Trigger = Choice(config, "Field of view and right mouse hold", "Zoom trigger", ZoomTrigger.HoldRightMouseWhileAiming, "What zooms the aiming view: holding the right mouse button while aiming, holding your breath, or nothing.");
            AimingSettings.SliderWidening = Slider(config, "Field of view and right mouse hold", "Wider field of view slider by", 30f, 0f, 30f, "Degrees added at each end of the game's field of view slider, which runs from 50 to 75 without it.");
            AimingSettings.SightsFov = Slider(config, "Field of view and right mouse hold", "Aiming field of view, sights", 60f, 20f, 100f, "Camera field of view in degrees while aiming through iron sights, reflex sights and other sights that do not magnify.");
            AimingSettings.OpticsFov = Slider(config, "Field of view and right mouse hold", "Aiming field of view, optics", 60f, 20f, 100f, "Camera field of view in degrees while aiming through a sight the game marks as a magnified optic.");
            AimingSettings.Zoom = Slider(config, "Field of view and right mouse hold", "Zoom", 2f, 1f, 5f, "How many times the aiming view is magnified while zoomed (2 halves the field of view).");
            AimingSettings.SightsSensitivity = Slider(config, "Field of view and right mouse hold", "Zoom sensitivity, sights", 0.7f, 0.1f, 1f, "Mouse sensitivity factor while zoomed through sights that do not magnify (1 = unchanged).");
            AimingSettings.OpticsSensitivity = Slider(config, "Field of view and right mouse hold", "Zoom sensitivity, optics", 0.8f, 0.1f, 1f, "Mouse sensitivity factor while zoomed through a magnified optic (1 = unchanged).");
            AimingSettings.WalkSpeedPercent = Slider(config, "Field of view and right mouse hold", "Walking speed while zoomed (%)", 30f, 10f, 100f, "Walking speed in percent of the speed you moved at when the right mouse hold zoom started. Not applied to the hold breath trigger.");
            GestureSettings.HoldTime = Slider(config, "Field of view and right mouse hold", "Hold time (s)", 0.15f, 0.05f, 1f, "How long the right mouse button must be held before a press counts as a hold rather than a tap.");

            // These sliders are fixed at the values they had when they left the settings screen; a stored value that
            // differs is reported at start-up. To make one a setting again, move its commented line, which is the call
            // that bound it, into its category in place of the Locked line below it.

            // FPTweakPlugin.WalkLoopSideIntensity = Slider(config, "Walking and leaning", "Walk motion side to side", 1.1f, 0f, 3f, "Side-to-side size of the walk animation.");
            FPTweakPlugin.WalkLoopSideIntensity = FPTweakPlugin.Locked("Walking and leaning", "Walk motion side to side", 1.1f, new ConfigDescription("Side-to-side size of the walk animation.", new AcceptableValueRange<float>(0f, 3f)));
            // FPTweakPlugin.WalkLoopVerticalIntensity = Slider(config, "Walking and leaning", "Walk motion up and down", 1.1f, 0f, 3f, "Up-and-down size of the walk animation.");
            FPTweakPlugin.WalkLoopVerticalIntensity = FPTweakPlugin.Locked("Walking and leaning", "Walk motion up and down", 1.1f, new ConfigDescription("Up-and-down size of the walk animation.", new AcceptableValueRange<float>(0f, 3f)));
            // FPTweakPlugin.WalkLoopRollPushIntensity = Slider(config, "Walking and leaning", "Walk motion roll and push", 0.9f, 0f, 3f, "Roll and push size of the walk animation.");
            FPTweakPlugin.WalkLoopRollPushIntensity = FPTweakPlugin.Locked("Walking and leaning", "Walk motion roll and push", 0.9f, new ConfigDescription("Roll and push size of the walk animation.", new AcceptableValueRange<float>(0f, 3f)));
            // ViewmodelMod.Plugin._IdleHandsForwardBackwardOffset = Slider(config, "Weapon position", "Weapon position: forward/back (m)", -0.015f, -0.5f, 0.5f, "Resting position of the weapon.");
            ViewmodelMod.Plugin._IdleHandsForwardBackwardOffset = FPTweakPlugin.Locked("Weapon position", "Weapon position: forward/back (m)", -0.015f, new ConfigDescription("Resting position of the weapon.", new AcceptableValueRange<float>(-0.5f, 0.5f)));
            // ViewmodelMod.Plugin._IdleHandsUpDownOffset = Slider(config, "Weapon position", "Weapon position: up/down (m)", 0.025f, -0.5f, 0.5f, "Resting position of the weapon.");
            ViewmodelMod.Plugin._IdleHandsUpDownOffset = FPTweakPlugin.Locked("Weapon position", "Weapon position: up/down (m)", 0.025f, new ConfigDescription("Resting position of the weapon.", new AcceptableValueRange<float>(-0.5f, 0.5f)));
            // ViewmodelMod.Plugin._IdleHandsSidewaysOffset = Slider(config, "Weapon position", "Weapon position: sideways (m)", -0.04f, -0.5f, 0.5f, "Resting position of the weapon.");
            ViewmodelMod.Plugin._IdleHandsSidewaysOffset = FPTweakPlugin.Locked("Weapon position", "Weapon position: sideways (m)", -0.04f, new ConfigDescription("Resting position of the weapon.", new AcceptableValueRange<float>(-0.5f, 0.5f)));
            // FPTweakPlugin.RunCarryPitch = Slider(config, "Sprint", "Sprint pose: pitch (deg)", 20f, -60f, 60f, "Turn about the screen's left-right axis while sprinting; positive tips the muzzle down.");
            FPTweakPlugin.RunCarryPitch = FPTweakPlugin.Locked("Sprint", "Sprint pose: pitch (deg)", 20f, new ConfigDescription("Turn about the screen's left-right axis while sprinting; positive tips the muzzle down.", new AcceptableValueRange<float>(-60f, 60f)));
            // FPTweakPlugin.RunCarryYaw = Slider(config, "Sprint", "Sprint pose: yaw (deg)", 20f, -60f, 60f, "Turn about the screen's up axis while sprinting; negative swings the muzzle left.");
            FPTweakPlugin.RunCarryYaw = FPTweakPlugin.Locked("Sprint", "Sprint pose: yaw (deg)", 20f, new ConfigDescription("Turn about the screen's up axis while sprinting; negative swings the muzzle left.", new AcceptableValueRange<float>(-60f, 60f)));
            // FPTweakPlugin.RunCarryRoll = Slider(config, "Sprint", "Sprint pose: roll (deg)", 7.5f, -60f, 60f, "Cant about the view direction while sprinting; positive leans the top of the weapon left.");
            FPTweakPlugin.RunCarryRoll = FPTweakPlugin.Locked("Sprint", "Sprint pose: roll (deg)", 7.5f, new ConfigDescription("Cant about the view direction while sprinting; positive leans the top of the weapon left.", new AcceptableValueRange<float>(-60f, 60f)));
            // FPTweakPlugin.RunCarrySide = Slider(config, "Sprint", "Sprint pose: left-right (m)", 0.07f, -0.3f, 0.3f, "Weapon shift along the screen's left-right axis while sprinting; negative = left.");
            FPTweakPlugin.RunCarrySide = FPTweakPlugin.Locked("Sprint", "Sprint pose: left-right (m)", 0.07f, new ConfigDescription("Weapon shift along the screen's left-right axis while sprinting; negative = left.", new AcceptableValueRange<float>(-0.3f, 0.3f)));
            // FPTweakPlugin.RunCarryUp = Slider(config, "Sprint", "Sprint pose: up-down (m)", 0.195f, -0.3f, 0.3f, "Weapon shift along the screen's up axis while sprinting; negative = down.");
            FPTweakPlugin.RunCarryUp = FPTweakPlugin.Locked("Sprint", "Sprint pose: up-down (m)", 0.195f, new ConfigDescription("Weapon shift along the screen's up axis while sprinting; negative = down.", new AcceptableValueRange<float>(-0.3f, 0.3f)));
            // FPTweakPlugin.RunCarryForward = Slider(config, "Sprint", "Sprint pose: toward-away (m)", 0.07f, -0.3f, 0.3f, "Weapon shift along the view direction while sprinting; negative = toward you.");
            FPTweakPlugin.RunCarryForward = FPTweakPlugin.Locked("Sprint", "Sprint pose: toward-away (m)", 0.07f, new ConfigDescription("Weapon shift along the view direction while sprinting; negative = toward you.", new AcceptableValueRange<float>(-0.3f, 0.3f)));
            // ViewmodelMod.Plugin._BracedYaw = Slider(config, "Active aim", "Active aim cant (deg)", -45f, -90f, 90f, "Angle of the weapon in the pose.");
            ViewmodelMod.Plugin._BracedYaw = FPTweakPlugin.Locked("Active aim", "Active aim cant (deg)", -45f, new ConfigDescription("Angle of the weapon in the pose.", new AcceptableValueRange<float>(-90f, 90f)));
            // ViewmodelMod.Plugin._BracedForwardBackward = Slider(config, "Active aim", "Active aim: forward/back (m)", 0f, -0.5f, 0.5f, "Forward or backward shift of the weapon in active aim. Positive moves it forward.");
            ViewmodelMod.Plugin._BracedForwardBackward = FPTweakPlugin.Locked("Active aim", "Active aim: forward/back (m)", 0f, new ConfigDescription("Forward or backward shift of the weapon in active aim. Positive moves it forward.", new AcceptableValueRange<float>(-0.5f, 0.5f)));
            // ViewmodelMod.Plugin._BracedUpDown = Slider(config, "Active aim", "Active aim: up/down (m)", 0.01f, -0.5f, 0.5f, "Up or down shift of the weapon in active aim.");
            ViewmodelMod.Plugin._BracedUpDown = FPTweakPlugin.Locked("Active aim", "Active aim: up/down (m)", 0.01f, new ConfigDescription("Up or down shift of the weapon in active aim.", new AcceptableValueRange<float>(-0.5f, 0.5f)));
            // ViewmodelMod.Plugin._BracedSideways = Slider(config, "Active aim", "Active aim: sideways (m)", -0.01f, -0.5f, 0.5f, "Sideways shift of the weapon in active aim.");
            ViewmodelMod.Plugin._BracedSideways = FPTweakPlugin.Locked("Active aim", "Active aim: sideways (m)", -0.01f, new ConfigDescription("Sideways shift of the weapon in active aim.", new AcceptableValueRange<float>(-0.5f, 0.5f)));
        }
    }
}
