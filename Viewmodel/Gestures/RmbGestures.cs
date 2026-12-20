using System;
using BepInEx.Configuration;
using Aero.FPTweak.Aiming;
using Comfort.Common;
using EFT;
using EFT.InputSystem;
using HarmonyLib;
using Aero.FPTweak.Motion;
using UnityEngine;
using ViewmodelMod;

namespace Aero.FPTweak.Gestures
{
    // The RMB gesture service: tap ADS, hipfire hold active aim, ADS hold zoom, and the modifier keys. Every reader
    // goes through Current, which steps the machine once per frame from whichever caller comes first (driver Update,
    // IsAiming setter hooks, the pose update), because the game can run its input before the plugin's Update in a
    // frame.
    public static class RmbGestures
    {
        // Body animator states that count as standing still.
        private const int BodyIdleHash = -1527041989;
        private const int TurnState1Hash = -31136456;
        private const int TurnState2Hash = 287005718;

        private static readonly RmbGestureMachine Machine = new RmbGestureMachine();
        private static readonly GameAimControl Aim = new GameAimControl();
        private static readonly GestureFrameClock Clock = new GestureFrameClock(Machine, ReadFrame, Aim);

        private static Player _player;
        private static object _hands;
        private static bool _rmbWasHeld;

        private static object _operation;

        // Aim binding from the game's working combinations, scanned on every rebuild (InputPreset.UpdateBindings
        // postfix) and once from InputManager._currentPreset if the bindings were built before the patch. Fails
        // closed.
        private static bool _aimBindingScanned;
        private static bool _aimBindingAllows;
        private static string _lastGestureLog;
        // Set when a gesture decision was logged; the next driver frame logs what the game actually shows.
        private static bool _readBackPending;

        // Patches the binding rebuild and adds the driver that steps the service every frame.
        internal static void Apply(Harmony harmony, GameObject host)
        {
            harmony.PatchAll(typeof(BindingsRebuiltPatch));
            host.AddComponent<GestureDriver>();
        }

        // True while the service itself changes ADS; aim gates must let that call through.
        public static bool Bypass { get; internal set; }

        // The machine stepped for the current frame. Callers name themselves for the ordering diagnostic.
        public static RmbGestureMachine Current(string caller)
        {
            Clock.EnsureUpdated(Time.frameCount, caller);
            return Machine;
        }

        // A configured modifier key is held now.
        public static bool IsModifierHeld()
        {
            return Held(GestureSettings.ModifierKey1) || Held(GestureSettings.ModifierKey2);
        }

        private static bool Held(ConfigEntry<KeyCode> e) => e != null && e.Value != KeyCode.None && Input.GetKey(e.Value);

        // The driver's frame: steps the machine if no hook did yet, then logs what it decided.
        internal static void DriverUpdate() => LogTransitions(Current("driver"));

        private static void LogTransitions(RmbGestureMachine m)
        {
            if (!DeveloperHooks.RoutineLog) return;
            if (_readBackPending)
            {
                // The decision line says what the machine chose; this says what the game shows a frame later.
                // ADS is expected on exactly while tap-ADS or zoom holds it; active aim keeps ADS off and is
                // the active aim pose, which this line does not observe.
                _readBackPending = false;
                bool expected = m.TapAdsActive || m.Zoom;
                bool aiming = Aim.IsAiming;
                PluginLog.Logger?.LogInfo("[RMB gestures] read-back: game ADS=" + aiming + ", gesture state=" + m.State
                              + (aiming == expected ? " (as decided)" : " (MISMATCH: expected ADS=" + expected + ")"));
            }
            if (_watchEvent != null)
            {
                float now = Time.realtimeSinceStartup;
                if (now > _watchUntil) _watchEvent = null;
                else
                {
                    bool expectedW = m.TapAdsActive || m.Zoom;
                    bool aimingW = Aim.IsAiming;
                    if (aimingW != expectedW)
                    {
                        PluginLog.Logger?.LogInfo("[RMB gestures] game ADS changed to " + aimingW + " " + (int)((now - _watchSince) * 1000f)
                                      + " ms / " + (Time.frameCount - _watchFrame) + " frames after " + _watchEvent
                                      + ", gesture state " + m.State + Ctx());
                        _watchEvent = null;
                    }
                }
            }
            if (m.LastEvent != null)
            {
                _readBackPending = true;
                string line = "[RMB gestures] t=" + (int)(Time.realtimeSinceStartup * 1000f) + " ms " + m.LastEvent
                              + " (stepped by " + Clock.LastStepper + ", frame " + Clock.LastSteppedFrame + ")" + Ctx();
                if (line != _lastGestureLog) PluginLog.Logger?.LogInfo(line);
                _lastGestureLog = line;
                if (m.LastEvent.StartsWith("tap:"))
                {
                    _watchEvent = m.LastEvent;
                    _watchSince = Time.realtimeSinceStartup;
                    _watchUntil = _watchSince + 0.75f;
                    _watchFrame = Time.frameCount;
                }
                m.LastEvent = null;
            }
        }

        private static string _watchEvent;
        private static float _watchSince, _watchUntil;
        private static int _watchFrame;
        private static float _lastAdsOnLog = -10f;

        // The game turned ADS on outside a gesture (diagnostic, at most once per 0.5 s).
        public static void NoteGameAdsOn()
        {
            if (!DeveloperHooks.RoutineLog) return;
            try
            {
                float now = Time.realtimeSinceStartup;
                if (now - _lastAdsOnLog < 0.5f) return;
                _lastAdsOnLog = now;
                var sb = new System.Text.StringBuilder();
                var frames = new System.Diagnostics.StackTrace(1, false).GetFrames();
                int n = 0;
                if (frames != null)
                    foreach (var fr in frames)
                    {
                        var mt = fr.GetMethod();
                        string tn = mt?.DeclaringType?.FullName ?? "?";
                        if (tn.StartsWith("HarmonyLib") || tn.StartsWith("System.Reflection") || tn.Contains("DMD<")
                            || (mt?.Name ?? "").StartsWith("DMD<")) continue;
                        sb.Append(n == 0 ? "" : " <- ").Append(tn).Append('.').Append(mt?.Name);
                        if (++n >= 4) break;
                    }
                PluginLog.Logger?.LogInfo("[RMB gestures] t=" + (int)(now * 1000f) + " ms game ADS on outside a gesture, from " + sb + Ctx());
            }
            catch (Exception e) { PluginLog.Logger?.LogInfo("[RMB gestures] ADS-on diagnostic failed: " + e.GetType().Name + ": " + e.Message); }
        }

        private static string Ctx()
        {
            try
            {
                string sight = "none", adj = "none", zoom = "none", scope = "none", op = "none", trig = "none";
                var player = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
                var mod = player?.ProceduralWeaponAnimation?.CurrentAimingMod;
                if (mod != null)
                {
                    string name = mod.Item?.ShortName;
                    try { if (name != null) name = name.Localized(); } catch { }
                    sight = (mod.Item?.StringTemplateId ?? "none") + " " + (name ?? "none");
                    adj = (mod.AdjustableOpticData != null).ToString();
                    zoom = mod.GetCurrentOpticZoom().ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                    scope = mod.SelectedScopeIndex + "/" + mod.SelectedScopeMode;
                }
                var fc = player?.HandsController as Player.FirearmController;
                if (fc != null)
                {
                    op = fc.CurrentOperation?.GetType().Name ?? "none";
                    trig = fc.IsTriggerPressed.ToString();
                }
                return " | sight " + sight + ", adjustable=" + adj + ", zoom " + zoom + ", scope " + scope + ", op " + op
                       + ", trigger " + trig;
            }
            catch (Exception e) { return " | sight ? (" + e.GetType().Name + ")"; }
        }

        private static GestureFrame ReadFrame()
        {
            var player = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
            if (!ReferenceEquals(player, _player))
            {
                // Raid start or end, or a new local player: start clean.
                _player = player;
                _hands = null;
                Machine.Reset(null, "local player changed");
            }
            Aim.Player = player;

            var hands = player?.HandsController;
            bool handsChanged = _hands != null && !ReferenceEquals(hands, _hands);
            _hands = hands;

            // A new operation on the same firearm that does not apply aiming (reload, mod change, utility) cancels.
            var operation = (hands as Player.FirearmController)?.CurrentOperation;
            bool operationChanged = !handsChanged && _operation != null && operation != null
                                    && !ReferenceEquals(operation, _operation);
            _operation = operation;
            // Reloads and magazine checks keep active aim; other aim-refusing operations still cancel.
            bool cancel = GestureSignals.Cancel(handsChanged, operationChanged, GestureSignals.OperationKeepsGesture(OperationAllowsAim(operation), Machine.ActiveAim, OperationKeepsActiveAim(operation)));
            if (AimingSettings.On && !_aimBindingScanned) ScanCurrentPreset();

            Machine.HoldThreshold = GestureSettings.HoldTime.Value;
            Machine.ZoomOnRmbHold = AimingSettings.Trigger.Value == ZoomTrigger.HoldRightMouseWhileAiming;
            Machine.GesturesEnabled = AimingSettings.On && player != null && (Plugin._BracedEnabled?.Value ?? false)
                                      && _aimBindingAllows
                                      && hands is Player.FirearmController;

            bool held = Input.GetMouseButton(1);
            var f = new GestureFrame
            {
                // Down/Up from the held state across steps, so a frame skipped by no caller still pairs up.
                RmbDown = held && !_rmbWasHeld,
                RmbHeld = held,
                RmbUp = !held && _rmbWasHeld,
                ModifierHeld = IsModifierHeld(),
                Moving = IsMoving(player),
                Sprinting = player != null && player.IsSprintEnabled,
                CursorLocked = GestureSignals.InGameFocus(Cursor.lockState == CursorLockMode.Locked, Application.isFocused),
                Cancel = cancel,
                DeltaTime = Time.deltaTime
            };
            _rmbWasHeld = held;
            return f;
        }

        internal static bool OperationKeepsActiveAim(object operation)
        {
            return operation is Player.FirearmController.BaseReloadOperation
                   || (operation is Player.FirearmController.UtilityOperation u
                       && u._utilityOperationType == Player.FirearmController.UtilityOperation.EUtilityType.CheckMagazine);
        }

        // Operations whose SetAiming applies aim in SPT 4.1: Idling except UtilityOperation (empty SetAiming),
        // FireOperationBase and its fire operations, LauncherIdling except LauncherUtilityOperation. All others
        // (FirearmOperation's ProhibitedCall, reloads, mod changes) refuse or drop aim.
        public static bool OperationAllowsAim(object operation)
        {
            if (operation == null) return true;
            if (operation is Player.FirearmController.UtilityOperation) return false;
            if (operation is Player.FirearmController.LauncherUtilityOperation) return false;
            return operation is Player.FirearmController.Idling
                   || operation is Player.FirearmController.FireOperationBase
                   || operation is Player.FirearmController.LauncherIdling;
        }

        // Called after the game rebuilds its working combinations (InputPreset.UpdateBindings postfix).
        internal static void OnBindingsRebuilt(InputPreset preset)
        {
            var combos = preset?._workingKeyCombinations;
            if (combos == null) return;
            var infos = new System.Collections.Generic.List<BindingInfo>(combos.Length);
            EPressType? aimType = null;
            foreach (var c in combos)
            {
                if (!(c is InputKeyCombination k) || k.GameKey != EGameKey.Aim) continue;
                bool bare = k.InputKeys != null && k.InputKeys.Length == 1 && k.InputKeys[0] is InputKey key
                            && key.Key == KeyCode.Mouse1;
                infos.Add(new BindingInfo { IsAim = true, BareRmb = bare, IsPress = k.Type == EPressType.Press });
                if (bare) aimType = k.Type;
            }
            bool allows = GestureSignals.AimBindingAllowsGestures(infos);
            bool changed = !_aimBindingScanned || allows != _aimBindingAllows;
            _aimBindingScanned = true;
            _aimBindingAllows = allows;
            if (changed)
                PluginLog.Logger?.LogInfo("[RMB gestures] bindings scanned: Aim on bare RMB " + (aimType?.ToString() ?? "not bound")
                              + (allows ? " - gestures available" : " - RMB gestures off (vanilla RMB; hold-breath zoom still works)"));
        }

        private static readonly System.Reflection.FieldInfo CurrentPresetField =
            AccessTools.Field(typeof(InputManager), "_currentPreset");
        private static bool _presetFieldWarned;

        private static void ScanCurrentPreset()
        {
            if (CurrentPresetField == null)
            {
                if (!_presetFieldWarned) PluginLog.Logger?.LogWarning("[RMB gestures] InputManager._currentPreset not found; gestures stay off until EFT rebuilds its bindings.");
                _presetFieldWarned = true;
                return;
            }
            if (CurrentPresetField.GetValue(null) is InputPreset preset) OnBindingsRebuilt(preset);
        }

        private static bool IsMoving(Player player)
        {
            var state = player?.MovementContext?.CurrentState;
            if (state == null) return false;
            int hash = state.AnimatorStateHash;
            return hash != BodyIdleHash && hash != TurnState1Hash && hash != TurnState2Hash;
        }

        // ADS changes on the local player's firearm, through the virtual SetAim so every side effect fires and Fika's
        // controller override sends the aim packet. IsAiming is never force-written: a hands operation can defer
        // SetAim (routine under Fika StrictSync), and forcing aim into a pending operation wedges the observed
        // player. The caller gets the real result and follows it.
        private sealed class GameAimControl : IAimControl
        {
            public Player Player;

            public bool IsAiming => (Player?.HandsController as Player.FirearmController)?.IsAiming ?? false;

            public bool TrySetAim(bool value)
            {
                var fc = Player?.HandsController as Player.FirearmController;
                if (fc == null) return !value;
                Bypass = true;
                try { fc.SetAim(value); }
                finally { Bypass = false; }
                return fc.IsAiming == value;
            }
        }
    }
}
