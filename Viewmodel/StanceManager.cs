using System;
using System.Globalization;
using Comfort.Common;
using EFT;
using UnityEngine;
using ViewmodelMod.Patches;

namespace ViewmodelMod
{
    // Owns the idle hand offsets, the tactical sprint state and the weapon size animator parameter.
    public static class StanceManager
    {
        // Why tactical sprint is not available this frame.
        public enum TacSprintIneligibleCause
        {
            Eligible = 0,
            SettingOff = 1,
            SprintNotEnabled = 2,
            SpeedTooLow = 3,
            StaminaExhausted = 4,
            PoseLayer = 5,
            HandsNotFirearm = 6,
            OverWeightLimit = 7,
            OverLengthLimit = 8,
            ErgoAtOrBelowLimit = 9
        }

        enum SprintPhase { Off, Engaged, Lingering }

        // Smoothly returns the weapon size parameter to its normal value after a stamina-exhausted exit.
        struct SizeFade
        {
            public bool Active;
            public float Value;
            public float Target;
            public float Velocity;
        }

        const float DefaultResetDelay = 0.35f;

        static SprintPhase _phase = SprintPhase.Off;
        static float _lingerTimer;

        static bool _bound;
        static GameWorld _boundWorld;
        static Player _boundPlayer;

        static GameWorld _worldCache;
        static int _worldCacheFrame = -1;

        static bool _idleDirty = true;
        static Vector3 _idleRotation;
        static Vector3 _idlePosition;

        static Player.FirearmController _cachedController;
        static int _cachedWidth = 1;
        static bool _cachedIsBullpup;

        static SizeFade _fade = new SizeFade { Value = 1f, Target = 1f };

        static int _causeFrame = -1;
        static int _cause;
        static string _causeDetail = "";
        static float _speedSq = -1f;

        static int _exitCode;
        static int _exitFrame = -1;

        // Cause of the last eligibility check, or -1 when it was not made this frame.
        public static int DiagIneligibleCause => _causeFrame == Time.frameCount ? _cause : -1;

        // Horizontal speed squared of the last check, or -1 when it was not made this frame.
        public static float DiagHorizontalSpeedSq => _causeFrame == Time.frameCount ? _speedSq : -1f;

        // Code of the last exit if it happened this frame, else 0.
        public static int DiagExitReason => _exitFrame == Time.frameCount ? _exitCode : 0;

        public static bool IsTacSprintActive => _phase == SprintPhase.Engaged;
        public static bool IsTacSprintOrResetting => _phase != SprintPhase.Off;
        public static bool IsAnimSizeSmoothing => _fade.Active;

        // Makes the idle offsets be read again from the settings.
        public static void PoseSettingsChanged()
        {
            _idleDirty = true;
        }

        public static void LoadPoseData()
        {
            WallStowCurves.Load();
            WallStow.LoadStowPoses();
        }

        // The game world, looked up at most once per frame.
        public static GameWorld FrameWorld()
        {
            int frame = Time.frameCount;
            if (frame != _worldCacheFrame)
            {
                _worldCache = Singleton<GameWorld>.Instance;
                _worldCacheFrame = frame;
            }
            return _worldCache;
        }

        public static bool HasFirearmInHands()
        {
            return HoldsFirearm(FrameWorld()?.MainPlayer);
        }

        static bool HoldsFirearm(Player player) => player?.HandsController is Player.FirearmController;

        // Resets all state when the world or player changes.
        public static void UpdateLifecycle()
        {
            GameWorld world = FrameWorld();
            Player player = world?.MainPlayer;
            if (world == null || player == null)
            {
                if (_bound) ClearRaidState();
                return;
            }
            if (_bound && _boundWorld == world && _boundPlayer == player) return;

            ClearRaidState();
            _bound = true;
            _boundWorld = world;
            _boundPlayer = player;
        }

        public static void Update()
        {
            Player player = FrameWorld()?.MainPlayer;
            if (player == null) return;

            WeaponPoseLayer.Current.Update(player, Time.deltaTime);
            WallStow.Update(player, Time.deltaTime);
            WeaponPoseLayer.Current.UpdateAfterWall(player);
        }

        public static Vector3 PoseRotation(bool isAiming)
        {
            RefreshIdle();
            return _idleRotation;
        }

        public static Vector3 PosePosition(bool isAiming)
        {
            RefreshIdle();
            return _idlePosition;
        }

        static void RefreshIdle()
        {
            if (!_idleDirty) return;
            bool custom = Plugin._CustomWeaponPosition?.Value ?? true;
            _idleRotation = custom ? IdleVector(Plugin._IdleHandsPitchRotation, Plugin._IdleHandsYawRotation, Plugin._IdleHandsRollRotation) : Vector3.zero;
            _idlePosition = custom ? IdleVector(Plugin._IdleHandsSidewaysOffset, Plugin._IdleHandsUpDownOffset, Plugin._IdleHandsForwardBackwardOffset) : Vector3.zero;
            _idleDirty = false;
        }

        // A vector from three settings, each read as 0 when unbound.
        static Vector3 IdleVector(BepInEx.Configuration.ConfigEntry<float> x, BepInEx.Configuration.ConfigEntry<float> y, BepInEx.Configuration.ConfigEntry<float> z)
            => new Vector3(x?.Value ?? 0f, y?.Value ?? 0f, z?.Value ?? 0f);

        // Short-name parts that mark a bullpup weapon.
        static readonly string[] BullpupNameParts = { "aug", "p90", "mdr", "rfb" };

        // True when the short name contains any bullpup name part, ignoring case.
        static bool HasBullpupNamePart(string shortName)
        {
            foreach (var part in BullpupNameParts)
                if (shortName.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static void ClearRaidState()
        {
            WeaponPoseLayer.Current.Reset();
            Aero.FPTweak.Motion.CornerPose.Reset();
            Aero.FPTweak.Motion.SprintOffset.Reset();
            Aero.FPTweak.Motion.SprintExitFade.Reset();
            WallStow.Reset();
            IsAimingSetterPatch.ResetTap();

            _phase = SprintPhase.Off;
            _lingerTimer = 0f;
            _bound = false;
            _boundWorld = null;
            _boundPlayer = null;
            _worldCache = null;
            _worldCacheFrame = -1;
            _idleDirty = true;
            _cachedController = null;
            _cachedWidth = 1;
            _fade = new SizeFade { Value = 1f, Target = 1f };
        }

        static bool SetCause(TacSprintIneligibleCause cause, string detail)
        {
            _cause = (int)cause;
            _causeDetail = detail;
            return false;
        }

        // Checks every rule in order and records the first one that fails.
        static bool CheckEligible(Player player)
        {
            _causeFrame = Time.frameCount;
            _speedSq = -1f;

            if (Plugin._TacSprintEnabled?.Value != true)
                return SetCause(TacSprintIneligibleCause.SettingOff, "setting off");
            if (!player.IsSprintEnabled)
                return SetCause(TacSprintIneligibleCause.SprintNotEnabled, "sprint not enabled");

            var controller = player.MovementContext?.CharacterController;
            if (controller != null)
            {
                Vector3 v = controller.velocity;
                float v2 = v.x * v.x + v.z * v.z;
                _speedSq = v2;
                if (!(v2 > 1f))
                    return SetCause(TacSprintIneligibleCause.SpeedTooLow,
                        string.Format(CultureInfo.InvariantCulture, "speed v^2={0:F2} <= 1", v2));
            }

            if (player.Physical.Stamina.Exhausted)
                return SetCause(TacSprintIneligibleCause.StaminaExhausted, "stamina exhausted");
            if (WeaponPoseLayer.Current.BlocksTacSprint) return SetCause(TacSprintIneligibleCause.PoseLayer, "weapon pose layer");

            var fc = player.HandsController as Player.FirearmController;
            if (fc == null)
                return SetCause(TacSprintIneligibleCause.HandsNotFirearm, "hands not a firearm");

            if (!ReferenceEquals(fc, _cachedController))
            {
                _cachedController = fc;
                _cachedWidth = fc.Item.CalculateCellSize().X;
                var template = fc.Item.Template;
                string shortName = template.ShortNameLocalizationKey.ToString();
                _cachedIsBullpup =
                    template.Name.IndexOf("bullpup", StringComparison.OrdinalIgnoreCase) >= 0
                    || HasBullpupNamePart(shortName);
            }

            const float BULLPUP_EXTRA_KG = 0.65f;
            float weightLimit = Plugin._TacSprintMaxWeight.Value + (_cachedIsBullpup ? BULLPUP_EXTRA_KG : 0f);
            float weight = fc.Item.TotalWeight;
            if (!(weight <= weightLimit))
                return SetCause(TacSprintIneligibleCause.OverWeightLimit,
                    string.Format(CultureInfo.InvariantCulture, "weight {0:F2} > {1:F2} kg", weight, weightLimit));

            int lengthLimit = Plugin._TacSprintMaxCells.Value;
            if (!(_cachedWidth <= lengthLimit))
                return SetCause(TacSprintIneligibleCause.OverLengthLimit,
                    string.Format(CultureInfo.InvariantCulture, "length {0} > {1}", _cachedWidth, lengthLimit));

            float ergo = fc.Item.ErgonomicsTotal;
            float ergoLimit = Plugin._TacSprintMinErgonomics.Value;
            if (!(ergo > ergoLimit))
                return SetCause(TacSprintIneligibleCause.ErgoAtOrBelowLimit,
                    string.Format(CultureInfo.InvariantCulture, "ergo {0:F1} <= {1:F1}", ergo, ergoLimit));

            _cause = (int)TacSprintIneligibleCause.Eligible;
            _causeDetail = "eligible";
            return true;
        }

        // True when the player is moving fast enough to count as sprinting.
        internal static bool IsActuallySprinting(Player player)
        {
            if (!player.IsSprintEnabled) return false;
            var controller = player.MovementContext?.CharacterController;
            if (controller == null) return true;
            Vector3 v = controller.velocity;
            return v.x * v.x + v.z * v.z > 1f;
        }

        // Runs the tactical sprint state machine for one frame.
        public static void TickTacSprint()
        {
            if (_phase == SprintPhase.Off && Plugin._TacSprintEnabled?.Value != true) return;

            Player player = FrameWorld()?.MainPlayer;
            if (player == null) return;

            if (_phase == SprintPhase.Lingering)
            {
                _lingerTimer -= Time.deltaTime;
                if (player.IsSprintEnabled && HasFirearmInHands() && CheckEligible(player))
                {
                    _phase = SprintPhase.Off;
                    _lingerTimer = 0f;
                    Engage(player);
                }
                else if (_lingerTimer <= 0f)
                {
                    TurnOff(player, "reset delay ended", 0);
                }
                return;
            }

            if (_phase == SprintPhase.Engaged && !HasFirearmInHands())
            {
                TurnOff(player, "hands not a firearm", 11);
                return;
            }

            if (player.ProceduralWeaponAnimation?.IsAiming ?? false)
            {
                if (_phase == SprintPhase.Engaged) TurnOff(player, "aim started", 10);
                return;
            }

            if (CheckEligible(player))
            {
                Engage(player);
            }
            else if (_phase == SprintPhase.Engaged)
            {
                if (IsActuallySprinting(player) && player.Physical.Stamina.Exhausted)
                    FadeOut(player);
                else
                    Linger(player);
            }
        }

        static void Engage(Player player)
        {
            if (!HoldsFirearm(player)) return;
            if (_phase != SprintPhase.Engaged) LogTacTransition(player, true, "eligible");
            _fade.Active = false;
            WriteSize(player, Plugin._TacSprintViewmodelSize?.Value ?? 2f);
            _phase = SprintPhase.Engaged;
        }

        static void FadeOut(Player player)
        {
            _exitCode = 4;
            _exitFrame = Time.frameCount;
            LogTacTransition(player, false, "stamina exhausted, smooth exit");
            _phase = SprintPhase.Off;
            _lingerTimer = 0f;

            float target = 1f;
            if (HoldsFirearm(player))
            {
                target = _cachedWidth;
                if (Aero.FPTweak.Motion.FPTweakPlugin.IsRunningWeapSizeOverrideEnabled?.Value == true
                    && !Aero.FPTweak.Motion.HeldWeaponState.IsPistol
                    && _cachedWidth >= (Aero.FPTweak.Motion.FPTweakPlugin.RunningOverrideMinCellWidth?.Value ?? 4))
                {
                    target = Aero.FPTweak.Motion.FPTweakPlugin.RunningWeapSizeOverride?.Value ?? 4f;
                }
            }

            _fade.Target = target;
            _fade.Value = Plugin._TacSprintViewmodelSize?.Value ?? 2f;
            _fade.Velocity = 0f;
            _fade.Active = true;
        }

        static void Linger(Player player)
        {
            _exitCode = _cause;
            _exitFrame = Time.frameCount;
            LogTacTransition(player, false, "not eligible: " + _causeDetail + ", reset delay");

            float delay = Plugin._TacSprintReturnDelay?.Value ?? DefaultResetDelay;
            if (delay <= 0f)
            {
                TurnOff(player, "not eligible: " + _causeDetail + ", no reset delay", 0);
                return;
            }
            _phase = SprintPhase.Lingering;
            _lingerTimer = delay;
        }

        static void TurnOff(Player player, string reason, int code)
        {
            if (_phase == SprintPhase.Engaged && code != 0)
            {
                _exitCode = code;
                _exitFrame = Time.frameCount;
            }
            if (_phase != SprintPhase.Off) LogTacTransition(player, false, reason);
            _phase = SprintPhase.Off;
            _lingerTimer = 0f;
            WriteSize(player, HoldsFirearm(player) ? _cachedWidth : 1f);
        }

        // Advances the size fade that follows a stamina-exhausted exit.
        public static void UpdateAnimatorSmooth()
        {
            if (!_fade.Active) return;

            Player player = FrameWorld()?.MainPlayer;
            if (player == null)
            {
                _fade.Active = false;
                return;
            }
            if (!HoldsFirearm(player))
            {
                _fade.Active = false;
                WriteSize(player, 1f);
                return;
            }
            if (!IsActuallySprinting(player))
            {
                _fade.Active = false;
                WriteSize(player, _cachedWidth);
                return;
            }

            float smoothTime = 0.5f / Mathf.Clamp(Plugin._TacSprintExhaustedExitSpeed?.Value ?? 1f, 0.5f, 20f);
            _fade.Value = Mathf.SmoothDamp(_fade.Value, _fade.Target, ref _fade.Velocity, smoothTime);
            WriteSize(player, _fade.Value);
            if (Mathf.Abs(_fade.Value - _fade.Target) < 1e-4f) _fade.Active = false;
        }

        static void WriteSize(Player player, float value)
        {
            player.BodyAnimatorCommon.SetFloat(PlayerAnimator.WEAPON_SIZE_MODIFIER_PARAM_HASH, value);
        }

        static void LogTacTransition(Player player, bool on, string reason)
        {
            if (!Aero.FPTweak.Motion.DeveloperHooks.RoutineLog) return;

            var fc = player.HandsController as Player.FirearmController;
            var controller = player.MovementContext?.CharacterController;
            float speed = -1f;
            if (controller != null)
            {
                Vector3 v = controller.velocity;
                speed = new Vector2(v.x, v.z).magnitude;
            }

            string weaponText;
            if (fc?.Item != null)
            {
                var item = fc.Item;
                weaponText = item.ShortName + " id=" + item.Id
                    + " weight=" + item.TotalWeight.ToString("F2")
                    + " cellsX=" + _cachedWidth
                    + " ergo=" + item.ErgonomicsTotal.ToString("F1");
            }
            else
            {
                weaponText = "hands=" + (player.HandsController?.GetType().Name ?? "none");
            }

            string text = "[TacSprint] " + (on ? "ON" : "OFF") + " (" + reason + ") frame=" + Time.frameCount
                + " sprintEnabled=" + player.IsSprintEnabled
                + " speed=" + speed.ToString("F2")
                + " op=" + (fc?.CurrentOperation?.GetType().Name ?? "-")
                + " " + weaponText;
            Plugin.Logger?.LogInfo(text);
        }
    }
}
