using System.Globalization;
using EFT;
using EFT.Animations;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // One 0..1 weight per player state, computed once per frame, so every layer that reacts to a state follows the
    // same transition. Crouch is 1 - MovementContext.SmoothedPoseLevel; wall contact is |CornerPose.Side|; active aim
    // is how far the active-aim pose has travelled (SpringGetPatch.BracedPoseWeight); the pose layer weight is the
    // registered layer's PoseWeight. Aim, sprint, tac sprint and busy hands ramp linearly toward their raw flag at 1
    // / fade time and are published through smoothstep; a flag change mid-fade reverses from the current progress.
    // Published at the start of FPTweakPlugin.Update, before the fixed-step simulation. The weights re-initialise
    // when the local Player changes or after more than SharedWeightRamp.ResetGapSeconds without an update.
    internal static class SharedTransitionWeights
    {
        internal enum State { Aim, ActiveAim, Sprint, TacSprint, Crouch, WallContact, HandsBusy, CustomStance }

        const int COUNT = 8;
        internal static readonly string[] Names = { "aim", "active_aim", "sprint", "tac_sprint", "crouch", "wall", "hands_busy", "custom_stance" };

        static readonly float[] _progress = new float[COUNT];   // linear progress of ramped states
        static readonly float[] _weight = new float[COUNT];     // published weight
        static readonly bool[] _flag = new bool[COUNT];
        static readonly float[] _changedAt = new float[COUNT];
        static readonly bool[] _fadeReported = new bool[COUNT];
        static int _frame = -1;
        static bool _initialised;
        static bool _resetting;        // this update re-initialises: ramped states start at their flag, nothing is logged per state
        static Player _player;
        static float _lastUpdateTime;

        public static float Aim => _weight[(int)State.Aim];
        public static float ActiveAim => _weight[(int)State.ActiveAim];
        public static float Sprint => _weight[(int)State.Sprint];
        public static float TacSprint => _weight[(int)State.TacSprint];
        public static float Crouch => _weight[(int)State.Crouch];
        public static float WallContact => _weight[(int)State.WallContact];
        public static float HandsBusy => _weight[(int)State.HandsBusy];
        public static float CustomStance => _weight[(int)State.CustomStance];

        public static float Weight(State s) => _weight[(int)s];
        public static bool Flag(State s) => _flag[(int)s];

        // ADS wins over active aim: lerp(lerp(1, activeAim, wActiveAim), ads, wAim).
        public static float AimAttenuation(float ads, float activeAim)
        {
            return SharedWeightRamp.AimAttenuation(ads, activeAim, Aim, ActiveAim);
        }

        // ADS attenuation against a caller-chosen non-ADS value: lerp(notAds, ads, wAim * adsGate). Used by layers
        // whose active-aim and pose layer branches still read the raw flags.
        public static float AdsBlend(float notAds, float ads, float adsGate = 1f)
        {
            return Mathf.Lerp(notAds, ads, Aim * Mathf.Clamp01(adsGate));
        }

        // Layers that publish their current state attenuation for the capture columns.
        internal enum Layer { Noise, Deadzone, Walk, DirectionalSway, Headbob, SwayAdsRecentre, SwayShoulder, Parallax, LookSway }
        static readonly float[] _layerValue = { 1f, 1f, 0f, 1f, 1f, 0f, 0f, 1f, 1f };

        // Records a layer's attenuation (or blend) for this frame's capture row.
        public static void Publish(Layer layer, float value) => _layerValue[(int)layer] = value;

        // The player of the last update, for the add-on's capture columns.
        internal static Player TrackedPlayer => _player;

        // The attenuation last published for a layer, for the add-on's capture columns.
        internal static float LayerValue(Layer layer) => _layerValue[(int)layer];

        // Attenuation published by the weapon-noise layer.
        public static float NoiseAttenuation { set => Publish(Layer.Noise, value); }

        public static void Update(Player player, ProceduralWeaponAnimation pwa, Player.FirearmController fc)
        {
            int frame = Time.frameCount;
            if (frame == _frame || player == null || pwa == null) return;
            float now = Time.time;
            string reset = SharedWeightRamp.ResetReason(_initialised, ReferenceEquals(player, _player), now - _lastUpdateTime);
            _resetting = reset != null;
            float dt = _resetting ? 0f : Mathf.Max(0f, Time.deltaTime);
            _frame = frame;
            _player = player;
            _lastUpdateTime = now;

            Ramp(State.Aim, MotionReader.IsAiming, FPTweakPlugin.SharedAimFadeTime.Value, dt);
            // Active aim and the pose layer follow the progress of their own poses.
            Native(State.ActiveAim, StanceState.IsActiveAiming, ViewmodelMod.Patches.SpringGetPatch.BracedPoseWeight);
            Ramp(State.Sprint, MotionReader.IsSprinting, FPTweakPlugin.SharedSprintFadeTime.Value, dt);
            Ramp(State.TacSprint, StanceState.IsTacSprint, FPTweakPlugin.SharedTacSprintFadeTime.Value, dt);
            float crouch = player.MovementContext == null ? 0f : Mathf.Clamp01(1f - player.MovementContext.SmoothedPoseLevel);
            Native(State.Crouch, crouch > 0.01f, crouch);
            float wall = Mathf.Clamp01(Mathf.Abs(CornerPose.Side));
            Native(State.WallContact, wall > 0.01f, wall);
            Ramp(State.HandsBusy, fc != null && SprintOffset.IsHandsBusy(fc), FPTweakPlugin.SharedHandsBusyFadeTime.Value, dt);
            Native(State.CustomStance, StanceState.IsInCustomStance, ViewmodelMod.WeaponPoseLayer.Current.PoseWeight);

            if (_resetting)
            {
                _initialised = true;
                _resetting = false;
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SharedWeights] initialised ({reset}) at frame {frame}: " + Summary());
            }
        }

        static void Ramp(State s, bool on, float fadeTime, float dt)
        {
            int i = (int)s;
            Flag(i, on);
            _progress[i] = _resetting ? SharedWeightRamp.ResetProgress(on) : SharedWeightRamp.Step(_progress[i], on, fadeTime, dt);
            _weight[i] = SharedWeightRamp.Ease(_progress[i]);
            ReportFade(i, on);
        }

        static void Native(State s, bool on, float weight)
        {
            int i = (int)s;
            Flag(i, on);
            _progress[i] = weight;
            _weight[i] = weight;
            ReportFade(i, on);
        }

        static void Flag(int i, bool on)
        {
            if (!_resetting && on == _flag[i]) return;
            _flag[i] = on;
            _changedAt[i] = Time.time;
            _fadeReported[i] = _resetting;   // a re-initialised state is not a transition
            if (_resetting) return;
            if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[SharedWeights] {Names[i]} {(on ? "on" : "off")} at frame {Time.frameCount}, weight {_weight[i]:F2}");
        }

        // One line when a weight finishes its fade, with the time it took from the flag change.
        static void ReportFade(int i, bool on)
        {
            if (!DeveloperHooks.RoutineLog) return;
            if (_fadeReported[i]) return;
            float target = on ? 1f : 0f;
            if (Mathf.Abs(_weight[i] - target) > 0.01f) return;
            _fadeReported[i] = true;
            PluginLog.Logger?.LogInfo($"[SharedWeights] {Names[i]} weight reached {target:F0} after {Time.time - _changedAt[i]:F2} s");
        }

        static string Summary()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < COUNT; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Names[i]).Append('=').Append(_weight[i].ToString("F2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        internal static void ReleaseRaidReferences()
        {
            _player = null;
        }
    }
}
