using BepInEx.Bootstrap;
using Comfort.Common;
using EFT;
using EFT.Animations;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Jump and landing camera motion: a pitch dip on a moving jump's takeoff, a pitch follow of vertical speed while
    // airborne, and a fall-speed-scaled dip on touchdown. Ledge drops get the tilt and landing dip, ramped in by fall
    // duration. The pitch is added to HeadRotation in HeadRotationPatch (the game's own head-rotation pipeline, so
    // motion vectors stay consistent); the weapon only follows the view. While a feel episode is airborne, EFT's own
    // MotionReaction effector is masked off and restored 0.6 s after touchdown so the vanilla thud does not double
    // it. Local player only.
    internal static class JumpFeel
    {
        // Damped spring for the dips plus a smoothed tilt, in degrees; positive pitch = down.
        static float _dipPos, _dipVel, _tilt, _tiltTarget;
        // Current total jump pitch in degrees; 0 when idle.
        public static float Pitch { get; private set; }

        static bool _wasJump, _wasGrounded = true, _wasVaulting;
        static bool _episode, _dropEpisode;
        static float _peakFall, _dropSince;

        static bool _maskCleared;
        static float _maskRestoreAt = float.MaxValue;
        static ProceduralWeaponAnimation _maskedPwa;
        static Player _player;

        // Aero.Movement's climb assist lifts the player after a short climb; that must not count as a landing.
        static bool _movementLookedUp;
        static object _movementPlugin;
        static System.Reflection.PropertyInfo _climbAssistingProp;

        public static bool Enabled => (FPTweakPlugin.IsJumpCamera?.Value ?? false) && ((FPTweakPlugin.JumpFeelStrength?.Value ?? 0f) > 0f || (FPTweakPlugin.JumpFallFeelStrength?.Value ?? 0f) > 0f);

        // Render-rate tick from FPTweakPlugin.Update.
        public static void Tick(float deltaTime)
        {
            Player player = Singleton<GameWorld>.Instance?.MainPlayer;
            MovementContext mc = player?.MovementContext;
            if (player == null || mc == null) { Reset(); _player = null; return; }
            // A new local player (next raid) starts from a clean episode; the old PWA gets its mask back first.
            if (!ReferenceEquals(player, _player)) { Reset(); _player = player; }
            if (!Enabled)
            {
                // The state is kept current, so switching the effect on later plays no old landing.
                _tiltTarget = 0f;
                _episode = _dropEpisode = false;
                _wasJump = mc.CurrentState is JumpPlayerState;
                _wasGrounded = mc.IsGrounded;
                _wasVaulting = IsVaulting(mc);
                RestoreMask();
            }
            else UpdateEpisode(player, mc);

            // The dip is a damped spring stepped exactly, so any frame time is stable.
            if (deltaTime <= 0f) return;
            ViewmodelMod.DampedSpring step = ViewmodelMod.DampedSpring.For(60f, 10f, deltaTime);
            float dipPos = _dipPos * step.PositionFromPosition + _dipVel * step.PositionFromVelocity;
            _dipVel = _dipPos * step.VelocityFromPosition + _dipVel * step.VelocityFromVelocity;
            _dipVel = Mathf.Clamp(_dipVel, -160f, 160f);
            _dipPos = Mathf.Clamp(dipPos, -25f, 25f);
            _tilt = Mathf.Lerp(_tilt, _tiltTarget, 1f - Mathf.Exp(-6f * deltaTime));
            if (float.IsNaN(_dipPos) || float.IsInfinity(_dipPos) || float.IsNaN(_dipVel) || float.IsInfinity(_dipVel)
                || float.IsNaN(_tilt) || float.IsInfinity(_tilt))
            {
                _dipPos = _dipVel = _tilt = 0f;
            }
            Pitch = Mathf.Clamp(_dipPos + _tilt, -30f, 30f);
        }

        public static void Reset()
        {
            // Undo the MotionReaction mask on the PWA that was changed before dropping the reference to it.
            RestoreMask();
            _dipPos = _dipVel = _tilt = _tiltTarget = 0f;
            Pitch = 0f;
            _episode = _dropEpisode = false;
            _wasJump = false; _wasGrounded = true; _wasVaulting = false;
            _maskCleared = false; _maskRestoreAt = float.MaxValue; _maskedPwa = null;
        }

        static bool IsVaulting(MovementContext mc) =>
            mc.PlayerAnimatorGetIsVaulting() || mc.CurrentState is VaultState || mc.CurrentState is ClimbState || MovementClimbAssisting();

        static void UpdateEpisode(Player player, MovementContext mc)
        {
            bool inJump = mc.CurrentState is JumpPlayerState;
            bool grounded = mc.IsGrounded;
            float vy = player.Velocity.y;
            // A vault or climb has its own motion and gets no feel while it runs; a fall after it does.
            bool vaulting = IsVaulting(mc);
            float strengthJump = FPTweakPlugin.JumpFeelStrength.Value;
            float strengthFall = FPTweakPlugin.JumpFallFeelStrength.Value;

            if (inJump && !_wasJump)
            {
                // Jump in place stays vanilla: only jumps started with movement input get the feel.
                bool moving = (mc.CurrentState as JumpPlayerState)?._initialMagnitude > 0.5f;
                _peakFall = 0f;
                _dropEpisode = false;
                _episode = moving && !vaulting && strengthJump > 0f;
                if (_episode) _dipVel += FPTweakPlugin.JumpTakeoffDip.Value * strengthJump * 160f;
                if (_episode && DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo("[JumpFeel] jump");
            }
            else if (strengthFall > 0f && !inJump && !grounded && !vaulting && !_episode
                     && (_wasGrounded || _wasVaulting))
            {
                _peakFall = 0f;
                _dropEpisode = true;
                _dropSince = Time.time;
                _episode = true;
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo("[JumpFeel] drop" + (_wasVaulting ? " (after vault)" : ""));
            }

            if (vaulting && _episode) { _episode = false; _dropEpisode = false; _tiltTarget = 0f; }

            // Drop intensity ramps linearly with fall duration from the start delay (0%) to "full at" (100%).
            float scale = 1f;
            if (_dropEpisode)
            {
                float span = Mathf.Max(0.01f, FPTweakPlugin.JumpDropFullAt.Value - FPTweakPlugin.JumpDropStartDelay.Value);
                scale = Mathf.Clamp01((Time.time - _dropSince - FPTweakPlugin.JumpDropStartDelay.Value) / span);
            }
            bool active = _episode && !vaulting && scale > 0f;
            float strength = _dropEpisode ? strengthFall : strengthJump;

            UpdateMotionMask(player, !grounded && active);

            if (grounded && !_wasGrounded && _episode)
            {
                float fallScale = Mathf.Clamp(_peakFall / 4f, 0.5f, 2f);
                if (scale > 0f) _dipVel += FPTweakPlugin.JumpLandingDip.Value * fallScale * scale * strength * 160f;
                if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[JumpFeel] land drop={_dropEpisode} scale={scale:F2} peakFall={_peakFall:F2}");
                _episode = false;
                _dropEpisode = false;
            }

            if (!grounded && active)
            {
                _peakFall = Mathf.Max(_peakFall, -vy);
                _tiltTarget = -vy * FPTweakPlugin.JumpAirborneTilt.Value * 12f * scale * strength;
            }
            else if (grounded) _tiltTarget = 0f;

            _wasJump = inJump;
            _wasGrounded = grounded;
            _wasVaulting = vaulting;
        }

        // EFT's MotionReaction effector is the vanilla airborne camera/weapon reaction; it drowns the takeoff dip.
        static void UpdateMotionMask(Player player, bool airborneEpisode)
        {
            var pwa = player.ProceduralWeaponAnimation;
            if (pwa == null) return;
            if (!FPTweakPlugin.JumpSuppressVanillaMotion.Value) { RestoreMask(); return; }
            if (airborneEpisode)
            {
                if ((pwa.Mask & EProceduralAnimationMask.MotionReaction) != 0)
                {
                    pwa.Mask &= ~EProceduralAnimationMask.MotionReaction;
                    _maskCleared = true;
                    _maskedPwa = pwa;
                }
                _maskRestoreAt = float.MaxValue;
            }
            else if (_maskCleared)
            {
                if (_maskRestoreAt == float.MaxValue) _maskRestoreAt = Time.time + 0.6f;
                if (Time.time >= _maskRestoreAt) RestoreMask();
            }
        }

        static void RestoreMask()
        {
            if (!_maskCleared) return;
            if (_maskedPwa != null) _maskedPwa.Mask |= EProceduralAnimationMask.MotionReaction;
            _maskCleared = false;
            _maskedPwa = null;
            _maskRestoreAt = float.MaxValue;
        }

        internal static bool MovementClimbAssisting()
        {
            if (!_movementLookedUp)
            {
                _movementLookedUp = true;
                if (Chainloader.PluginInfos.TryGetValue("aero.movement", out var info) && info.Instance != null)
                {
                    _movementPlugin = info.Instance;
                    _climbAssistingProp = info.Instance.GetType().GetProperty("ClimbAssisting",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                }
                PluginLog.Logger?.LogInfo("[JumpFeel] Aero.Movement climb assist " + (_climbAssistingProp != null ? "found" : "not present"));
            }
            if (_climbAssistingProp == null) return false;
            try { return (bool)_climbAssistingProp.GetValue(_movementPlugin); }
            catch (System.Exception e) { _climbAssistingProp = null; PluginLog.LogWarning("[JumpFeel] Aero.Movement climb assist read failed, no longer read: " + e.GetType().Name + ": " + e.Message); return false; }
        }
    }
}
