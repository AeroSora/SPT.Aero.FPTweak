using System;

namespace Aero.FPTweak.Motion
{
    // Step-length handling for the look-driven models (LookRateFilter, HeadFollowModel, TurnLagModel). Free of Unity
    // so the models can be tested on their own (Tests/LookModels.Tests). The settings are per-second rates that were
    // tuned as a fraction (rate x step) of a 120 Hz step. Each model converts such a rate once into a time constant
    // and eases by 1 - exp(-dt / tau), which gives the same fraction at the 120 Hz step and the same per-second
    // behaviour at any other step length.
    internal static class LookStep
    {
        // The step length the settings were tuned at (s).
        public const float CalibrationStep = 1f / 120f;

        // Time constant (s) equivalent to a per-second rate applied as a capped fraction of the calibration step. 0 =
        // follows at once (the fraction reached a full step); +infinity = never moves (rate 0 or less).
        public static float TimeConstantFromRate(float ratePerSecond)
        {
            float fraction = ratePerSecond * CalibrationStep;
            if (!(fraction > 0f)) return float.PositiveInfinity;
            if (fraction >= 1f) return 0f;
            return (float)(-CalibrationStep / Math.Log(1.0 - fraction));
        }

        // Ease fraction for one step of length dt toward a target, for time constant tau.
        public static float Fraction(float dt, float tau)
        {
            if (!(dt > 0f) || float.IsPositiveInfinity(tau)) return 0f;
            if (!(tau > 0f)) return 1f;
            return (float)(1.0 - Math.Exp(-dt / tau));
        }

        // Conversions from the setting values to the models' units. At the calibration step each reproduces the
        // step-scaled formulation the settings were tuned with (checked in Tests/LookModels.Tests).
        const float Step2 = CalibrationStep * CalibrationStep;

        // Look-speed bound (deg/s) from the look speed limit and look speed smoothing settings.
        public static float LookSpeedCap(float historyClamp, float historyScale) => historyClamp * historyScale / CalibrationStep;

        // Deadzone lead time (s) from "Deadzone trigger sensitivity" and the deadzone gain (master x weapon x state).
        public static float DeadzoneLeadSeconds(float triggerSensitivity, float gain) => Step2 * triggerSensitivity * gain;

        // Parallax turn-memory bound (deg) from the parallax backlog limit.
        public static float ParallaxMemoryLimit(float backlogLimit) => backlogLimit / CalibrationStep;

        // Parallax lag per degree of turn memory, from the parallax strength.
        public static float ParallaxLagPerDegree(float strength) => Step2 * strength;

        // Default parallax recovery rate (1/s): the fade of the remembered turn, set by "Parallax recovery speed (1/s)".
        public const float ParallaxDefaultRecoveryRate = 1f;
        // Parallax turn-memory time constant (s) at the default recovery rate.
        public static readonly float ParallaxMemoryTau = TimeConstantFromRate(ParallaxDefaultRecoveryRate);

        // Look speed (deg/s) at which fast-turn attenuation removes the parallax entirely.
        public const float ParallaxFadeSpeed = 0.1f / Step2;

        public static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }

    // Turns the look rotation sampled once per render frame into per-step look input for that frame's simulation
    // steps. Two views of the same frame turn, both summing to the actual rotation (a frame without steps carries its
    // turn to the next frame). Turn is the whole frame turn on the frame's first step and nothing on the rest; the
    // linear stages (head follow, turn memory) take this, so they react on the first step after the turn, as early as
    // the frame loop allows. SpreadYawRate and SpreadPitchRate are the frame turn over the frame's real time (deg/s;
    // a frame without steps adds its time to the next); the look-speed estimate takes these, so the fast-turn
    // attenuation sees the real look speed at every frame rate instead of a one-step burst whose size depends on the
    // frame rate.
    internal struct LookFrameRate
    {
        public float SpreadYawRate;    // deg/s, positive turning right
        public float SpreadPitchRate;  // deg/s, positive looking down (EFT pitch sign)
        float _lastYaw, _lastPitch, _pendingYaw, _pendingPitch, _pendingTime, _frameYaw, _framePitch;
        bool _has, _firstStep;

        // Parameters: yaw and pitch are this frame's look rotation (deg); steps is the number of simulation steps
        // this frame will run; stepLength is the step length (s); frameSeconds is the frame's real time (s). The rate
        // is the turn over the real time, because frames run a whole number of steps and the steps' time is uneven
        // when frame times are.
        public void BeginFrame(float yaw, float pitch, int steps, float stepLength, float frameSeconds)
        {
            if (!_has)
            {
                _lastYaw = yaw; _lastPitch = pitch; _has = true;
            }
            if (_firstStep)
            {
                // The previous frame's turn was never taken (no step ran): carry it rather than lose it.
                _pendingYaw += _frameYaw; _pendingPitch += _framePitch;
                _firstStep = false;
            }
            _pendingYaw += DeltaAngle(_lastYaw, yaw);
            _pendingPitch += pitch - _lastPitch;
            _lastYaw = yaw; _lastPitch = pitch;
            if (frameSeconds > 0f) _pendingTime += frameSeconds;
            if (steps <= 0 || !(stepLength > 0f)) return;
            float span = _pendingTime > 0f ? _pendingTime : steps * stepLength;
            SpreadYawRate = _pendingYaw / span;
            SpreadPitchRate = _pendingPitch / span;
            _frameYaw = _pendingYaw; _framePitch = _pendingPitch;
            _pendingYaw = _pendingPitch = _pendingTime = 0f;
            _firstStep = true;
        }

        // The turn (deg) this step applies: the frame's whole turn on its first step, then 0.
        public void TakeStepTurn(out float yaw, out float pitch)
        {
            if (_firstStep) { yaw = _frameYaw; pitch = _framePitch; _firstStep = false; }
            else { yaw = 0f; pitch = 0f; }
        }

        public void Reset()
        {
            SpreadYawRate = SpreadPitchRate = _pendingYaw = _pendingPitch = _pendingTime = _frameYaw = _framePitch = 0f;
            _has = _firstStep = false;
        }

        // Same result as Mathf.DeltaAngle: the shortest signed difference from current to target, in [-180, 180].
        static float DeltaAngle(float current, float target)
        {
            float d = (target - current) % 360f;
            if (d < 0f) d += 360f;
            if (d > 180f) d -= 360f;
            return d;
        }
    }

    // Smoothed look velocity, in degrees per second. YawRate is the signed yaw rate (positive = turning right) from
    // the step turn, smoothed with the look smoothing time constant. Speed is the look's overall angular speed (yaw
    // and pitch combined) from the frame-spread rates, smoothed the same way and bounded by speedCap.
    internal struct LookRateFilter
    {
        public float YawRate;
        public float Speed;
        // Smoothed yaw rate from the frame-spread rate (deg/s): steady at constant look speed.
        public float SteadyYawRate;

        public void Step(float stepYawRate, float spreadYawRate, float spreadPitchRate, float dt, float smoothingTau, float speedCap)
        {
            float a = LookStep.Fraction(dt, smoothingTau);
            YawRate += (stepYawRate - YawRate) * a;
            SteadyYawRate += (spreadYawRate - SteadyYawRate) * a;
            float speed = (float)Math.Sqrt(spreadYawRate * spreadYawRate + spreadPitchRate * spreadPitchRate);
            Speed += (speed - Speed) * a;
            Speed = LookStep.Clamp(Speed, 0f, speedCap);
        }

        public void Reset() { YawRate = 0f; SteadyYawRate = 0f; Speed = 0f; }
    }

    // The weapon deadzone as a head follow driven by look velocity. The head remembers the recent yaw rate (memory
    // time constant) and its yaw offset eases (follow time constant) toward that remembered rate times a lead time. A
    // steady turn at w deg/s settles at an offset of w x lead degrees; when the turn stops the memory fades and the
    // offset returns to zero. Small or slow turns build little offset, fast turns more.
    internal struct HeadFollowModel
    {
        // Remembered yaw rate (deg/s).
        public float Memory;
        // Head yaw offset (deg).
        public float Offset;

        public void Step(float yawRate, float dt, float memoryTau, float leadSeconds, float followTau)
        {
            Memory += (yawRate - Memory) * LookStep.Fraction(dt, memoryTau);
            float target = Memory * leadSeconds;
            Offset += (target - Offset) * LookStep.Fraction(dt, followTau);
        }

        public void Reset() { Memory = 0f; Offset = 0f; }

        public bool IsFinite => LookStep.Finite(Memory) && LookStep.Finite(Offset);
    }

    // One parallax axis as a damped lag of the weapon behind the view. The axis keeps a memory of the recent turn in
    // degrees, opposite in sign to the turn, fading with the memory time constant and bounded by memoryLimit. The lag
    // target is that memory times lagPerDegree; position and rotation targets chase it (chase time constant) and are
    // bounded (rotation by rotationClamp, position by half of it); the outputs ease toward the targets (smoothing
    // time constant). During a turn the weapon trails the view, and once the turn stops it returns to centre.
    internal struct TurnLagModel
    {
        // Recent turn, opposite in sign to the look (deg).
        public float Memory;
        public float PositionTarget;
        public float RotationTarget;
        public float Position;
        public float Rotation;

        // Look rate on this axis (deg/s; yaw positive right, pitch positive down).
        public void Step(float lookRate, float dt, float memoryTau, float memoryLimit, float lagPerDegree,
                         float chaseTau, float rotationClamp, float smoothTau)
        {
            Memory = Memory * (1f - LookStep.Fraction(dt, memoryTau)) - lookRate * dt;
            Memory = LookStep.Clamp(Memory, -memoryLimit, memoryLimit);

            float target = Memory * lagPerDegree;
            float chase = LookStep.Fraction(dt, chaseTau);
            PositionTarget += (target - PositionTarget) * chase;
            RotationTarget += (target - RotationTarget) * chase;

            float positionClamp = rotationClamp * 0.5f;
            RotationTarget = LookStep.Clamp(RotationTarget, -rotationClamp, rotationClamp);
            PositionTarget = LookStep.Clamp(PositionTarget, -positionClamp, positionClamp);

            float smooth = LookStep.Fraction(dt, smoothTau);
            Rotation += (RotationTarget - Rotation) * smooth;
            Position += (PositionTarget - Position) * smooth;
        }

        public void Reset() { Memory = PositionTarget = RotationTarget = Position = Rotation = 0f; }

        public bool IsFinite =>
            LookStep.Finite(Memory) && LookStep.Finite(PositionTarget) && LookStep.Finite(RotationTarget)
            && LookStep.Finite(Position) && LookStep.Finite(Rotation);
    }

    // Look sway trail (degrees). Yaw + = torso turned right of the view, Pitch + = torso pitched down. The target is
    // -rate x lag x strength, soft-limited to the maximum angle; a critically damped spring at the response frequency
    // carries the trail to it, so it eases in and out without a velocity step. Scale shrinks the stored offset.
    internal struct LookTrail
    {
        public float YawRate, UpRate, Yaw, Pitch, YawPrev, PitchPrev, YawVel, PitchVel;

        public void Step(float spreadYawRate, float spreadPitchDownRate, float dt, float smoothingSeconds, float lagSeconds,
                         float strength, float verticalStrength, float maxAngle, float response)
        {
            YawPrev = Yaw; PitchPrev = Pitch;
            float k = 1f - (float)Math.Exp(-dt / smoothingSeconds);
            YawRate += (spreadYawRate - YawRate) * k;
            UpRate += (-spreadPitchDownRate - UpRate) * k;
            float yawTarget = Limit(-YawRate * lagSeconds * strength, maxAngle);
            float pitchTarget = Limit(UpRate * lagSeconds * strength * verticalStrength, maxAngle);
            float w = response;
            YawVel += (w * w * (yawTarget - Yaw) - 2f * w * YawVel) * dt;
            PitchVel += (w * w * (pitchTarget - Pitch) - 2f * w * PitchVel) * dt;
            Yaw += YawVel * dt;
            Pitch += PitchVel * dt;
        }

        // Multiplies the stored offset and its velocity by k; the smoothed rates and the Prev values stay.
        public void Scale(float k) { Yaw *= k; Pitch *= k; YawVel *= k; PitchVel *= k; }

        static float Limit(float v, float max) => max <= 1e-4f ? 0f : max * Tanh(v / max);

        static float Tanh(float x)
        {
            if (x > 9f) return 1f;
            if (x < -9f) return -1f;
            float e = (float)Math.Exp(2f * x);
            return (e - 1f) / (e + 1f);
        }

        public void Reset() { YawRate = UpRate = Yaw = Pitch = YawPrev = PitchPrev = YawVel = PitchVel = 0f; }

        public bool IsFinite => LookStep.Finite(Yaw) && LookStep.Finite(Pitch) && LookStep.Finite(YawRate) && LookStep.Finite(UpRate)
                                && LookStep.Finite(YawVel) && LookStep.Finite(PitchVel);
    }

    // Fraction of the stored hipfire sway kept as the aim weight rises, so it fades out with the aim.
    internal static class AimCarry
    {
        public static float Keep(float previousAim, float aim)
        {
            if (aim <= previousAim) return 1f;
            float k = (1f - aim) / (1f - previousAim);
            return k < 0f ? 0f : (k > 1f ? 1f : k);
        }
    }

    // Weapon look-sway settings the sway gains and chains read.
    internal struct SwaySettings
    {
        public float Strength, InputClamp, FinalClamp, AdsClamp, PositionSpeed, RotationSpeed, ReturnSpeed, LagBlend;
    }

    // Per-step gains, bounds and time constants for the slide and yaw chains.
    internal struct SwayGainSet
    {
        public float SlideGain, SlideTau, YawGain, YawBound, YawTau, ReturnTau;
    }

    // Gains for the look-driven weapon slide and yaw: which stance and weapon weight scale them.
    internal static class SwayGains
    {
        const float WeightShiftKg = 1f, WeightCapKg = 8f;

        // Weight the look sway feels: raw kg capped at 8, plus 1 kg; 0 stays 0.
        public static float EffectiveWeight(float rawKg) => rawKg > 0f && LookStep.Finite(rawKg) ? Math.Min(rawKg, WeightCapKg) + WeightShiftKg : 0f;

        // Look sway weight: the 8 kg cap and +1 kg shift apply to real kg, then "Weapon weight influence on motion"
        // scales it.
        public static float LookSwayWeight(float rawKg, float influence) => influence > 0f && LookStep.Finite(influence) ? EffectiveWeight(rawKg) * influence : 0f;

        // The parallax feels this weight: capped at WeightCapKg so heavy guns stop growing it.
        public static float MotionWeight(float rawKg, float influence) => rawKg > 0f && LookStep.Finite(rawKg) && influence > 0f && LookStep.Finite(influence) ? Math.Min(rawKg, WeightCapKg) * influence : 0f;

        static float Mix(float a, float b, float t) => a + (b - a) * LookStep.Clamp(t, 0f, 1f);

        // Bounded look input from the smoothed yaw rate (deg/s).
        public static float Input(float yawRate, in SwaySettings s)
        {
            float step = LookStep.CalibrationStep;
            return LookStep.Clamp(yawRate * step * step * s.Strength, -s.InputClamp, s.InputClamp);
        }

        public static void Compute(float aim, bool cheekWeld, bool pistol, float weightKg, float sprintBoost,
                                   in SwaySettings s, out SwayGainSet g)
        {
            float w = Math.Max(weightKg, 0.01f);
            float slideGain = cheekWeld ? -1f * Mix(1f, 0f, aim) : 0.5f * (pistol ? 1f : Mix(1f, 0.7f, aim));
            float slideRate = s.PositionSpeed / w * (cheekWeld ? Mix(0.7f, 1f, aim) : Mix(1f, 1.25f, aim));
            float yawRate = s.RotationSpeed / w * (cheekWeld ? Mix(1f, 2f, aim) : 0.5f) * sprintBoost;
            g.SlideGain = slideGain * weightKg;
            g.SlideTau = LookStep.TimeConstantFromRate(slideRate);
            g.YawGain = (cheekWeld ? Mix(1f, -0.25f, aim) : 1f) * weightKg;
            g.YawBound = Mix(1f, s.AdsClamp * s.InputClamp, aim);
            g.YawTau = LookStep.TimeConstantFromRate(yawRate);
            g.ReturnTau = LookStep.TimeConstantFromRate(s.ReturnSpeed);
        }
    }

    // One axis of weapon sway as four eased stages: a follow of the target (bounded by limit), a quick eased copy of
    // it, a trailing copy that eases toward that copy's previous value, and an output easing toward a blend of the
    // last two. The output is sampled between the last two steps for rendering. The two eased copies run at the
    // settle rate (default 90/s); the six-argument Step uses the original 18/s.
    internal struct SwayChain
    {
        public float Follow, Near, Trail, Out, OutPrev;

        public const float OriginalSettleRate = 18f, DefaultSettleRate = 90f;
        static readonly float OriginalSettleTau = LookStep.TimeConstantFromRate(OriginalSettleRate);

        public void Step(float target, float dt, float followTau, float limit, float blend, float returnTau)
            => Step(target, dt, followTau, limit, blend, returnTau, OriginalSettleTau);

        public void Step(float target, float dt, float followTau, float limit, float blend, float returnTau, float settleTau)
        {
            float previousNear = Near;
            Follow += (target - Follow) * LookStep.Fraction(dt, followTau);
            Follow = LookStep.Clamp(Follow, -limit, limit);
            Near += (Follow - Near) * LookStep.Fraction(dt, settleTau);
            Trail += (previousNear - Trail) * LookStep.Fraction(dt, settleTau);
            float mix = Near + (Trail - Near) * LookStep.Clamp(blend, 0f, 1f);
            OutPrev = Out;
            Out += (mix - Out) * LookStep.Fraction(dt, returnTau);
        }

        public float Sample(float a) => OutPrev + (Out - OutPrev) * a;

        // Multiplies the stored stages by k (OutPrev stays).
        public void Scale(float k) { Follow *= k; Near *= k; Trail *= k; Out *= k; }

        public void Reset() { Follow = Near = Trail = Out = OutPrev = 0f; }

        public bool IsFinite => LookStep.Finite(Follow) && LookStep.Finite(Near) && LookStep.Finite(Trail)
                                && LookStep.Finite(Out) && LookStep.Finite(OutPrev);
    }

    // The drop in metres along camera-up of the raised sprint viewmodel as the player looks down (EFT pitch, + =
    // down). Free of Unity so it can be tested on its own (Tests/RunPanDown.Tests).
    internal static class RunPanDownModel
    {
        public static float Drop(float raiseM, float lookDownDeg, float fullAngleDeg, float strength, float weight)
        {
            if (!(raiseM > 0f) || !(strength > 0f) || !(weight > 0f)) return 0f;
            float t = fullAngleDeg > 0f ? lookDownDeg / fullAngleDeg : (lookDownDeg > 0f ? 1f : 0f);
            if (!(t > 0f)) t = 0f;
            if (t > 1f) t = 1f;
            return strength * raiseM * t * weight;
        }
    }
}
