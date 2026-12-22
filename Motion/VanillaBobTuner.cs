using System;
using System.Text;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // In-game live tuner for per-weapon vanilla bob intensity: a hotkey-toggled IMGUI panel (the
    // setting "Per-weapon camera motion tuner key", F2 by default). While open, the slider's value supersedes both
    // the master and the file override for the equipped weapon, so the bob can be judged in real time; "Save" commits the value for this
    // weapon id into Aero.FPTweak.Overrides.txt. The panel closes with the same key or with Escape.
    internal static class VanillaBobTuner
    {
        public static bool IsOpen;

        // Live override value: while the tuner is open and the equipped weapon matches _sessionWeaponId, this is what
        // the additive path uses instead of the file or master value.
        static float _liveValue = 1f;
        static string _sessionWeaponId = "";

        // Idle-supplement live values (second section). Same live-override contract as _liveValue: while the tuner is
        // open and the equipped weapon matches the session, the pose layer's idle path uses these instead of the file
        // values, so dragging updates the viewmodel in real time.
        static SupplementOffset _liveSupp;

        // Status feedback under the buttons (e.g. "Saved at 12:34:56").
        static string _statusMsg = "";
        static float _statusUntil = 0f;

        // GUI state.
        static readonly Rect _winRect = new Rect(40f, 100f, 560f, 470f);
        static GUIStyle _labelStyle;
        static GUIStyle _buttonStyle;
        static GUIStyle _hintStyle;
        static Texture2D _bg;

        // True if the tuner is actively overriding the current weapon's intensity.
        public static bool TryGetLiveOverride(string currentWeaponId, out float value)
        {
            value = 0f;
            if (!IsOpen) return false;
            if (currentWeaponId == null || currentWeaponId.Length == 0) return false;
            if (currentWeaponId != _sessionWeaponId) return false;
            value = _liveValue;
            return true;
        }

        // True if the tuner is live-editing this weapon's idle supplement; the idle path uses it in place of the file
        // value for real-time drag.
        public static bool TryGetLiveSupplement(string currentWeaponId, out SupplementOffset supp)
        {
            supp = default;
            if (!IsOpen) return false;
            if (currentWeaponId == null || currentWeaponId.Length == 0) return false;
            if (currentWeaponId != _sessionWeaponId) return false;
            supp = _liveSupp;
            return true;
        }

        public static void PollHotkey()
        {
            KeyCode key = FPTweakPlugin.VanillaBobTunerKey?.Value ?? KeyCode.None;
            if (key != KeyCode.None && Input.GetKeyDown(key))
            {
                ToggleOpen();
            }
            if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                IsOpen = false;
            }
            if (Input.GetKeyDown(KeyCode.F4)) VanillaBobOverrideLoader.Load();
        }

        static void ToggleOpen()
        {
            IsOpen = !IsOpen;
            if (IsOpen)
            {
                SyncToCurrentWeapon();
            }
        }

        // Refresh the slider to reflect the currently effective intensity for the equipped weapon (file override if
        // present, else master).
        static void SyncToCurrentWeapon()
        {
            string id = Patch_VanillaHeadbobScale.DiagCurrentWeaponId;
            _sessionWeaponId = id;
            if (id.Length > 0 && VanillaBobOverrideLoader.TryGetIntensity(id, out float ov))
                _liveValue = ov;
            else
                _liveValue = FPTweakPlugin.VanillaHeadbobIntensity?.Value ?? 1f;

            // Idle supplement section: file value if present, else zero (no offset).
            if (id.Length > 0 && VanillaBobOverrideLoader.TryGetSupplement(id, out SupplementOffset s))
                _liveSupp = s;
            else
                _liveSupp = default;
        }

        public static void Render()
        {
            if (!IsOpen) return;
            // OnGUI fires Layout and Repaint per frame. Render in both: Layout sets the layout state, Repaint paints.
            // Skipping either breaks GUILayout.
            EnsureStyles();

            // Force the cursor visible and unlocked while the menu is open. The game keeps re-locking the cursor for
            // camera look during a raid, so this is re-asserted each OnGUI pass; once the menu closes the cursor is
            // left alone.
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;

            // Refresh the session if the weapon changed while the tuner is open.
            string currentId = Patch_VanillaHeadbobScale.DiagCurrentWeaponId;
            if (currentId != _sessionWeaponId)
            {
                SyncToCurrentWeapon();
            }

            GUI.DrawTexture(_winRect, _bg, ScaleMode.StretchToFill);

            GUILayout.BeginArea(new Rect(_winRect.x + 12f, _winRect.y + 10f, _winRect.width - 24f, _winRect.height - 20f));

            GUILayout.Label("--- Aero.FPTweak: per-weapon camera motion tuner ---", _labelStyle);

            if (!FPTweakPlugin.IsWeaponCameraBob.Value) GUILayout.Label("Weapon animation camera bob is off in the settings: the intensity has no effect.", _hintStyle);

            if (_sessionWeaponId.Length == 0)
            {
                GUILayout.Label("(no weapon equipped — equip a firearm to tune)", _hintStyle);
            }
            else
            {
                GUILayout.Label($"Weapon ID:  {_sessionWeaponId}", _labelStyle);

                bool hasFileOverride = VanillaBobOverrideLoader.TryGetIntensity(_sessionWeaponId, out float fileVal);
                if (hasFileOverride)
                    GUILayout.Label($"File override exists:  {fileVal:F2}x  →  will be overwritten on save.", _hintStyle);
                else
                    GUILayout.Label($"No file override yet — currently using master ({FPTweakPlugin.VanillaHeadbobIntensity.Value:F2}x).", _hintStyle);
            }

            GUILayout.Space(8f);

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Intensity: {_liveValue,5:F2}x", _labelStyle, GUILayout.Width(160f));
            float dragged = GUILayout.HorizontalSlider(_liveValue, 0f, OverrideGrid.BobMax, GUILayout.Width(280f));
            if (dragged != _liveValue) _liveValue = OverrideGrid.Bob(dragged);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            GUI.enabled = _sessionWeaponId.Length > 0;
            string saveLabel = _sessionWeaponId.Length > 0
                ? $"Save  '{_sessionWeaponId}' = {_liveValue:F2}  →  Aero.FPTweak.Overrides.txt"
                : "Save (equip a weapon)";
            if (GUILayout.Button(saveLabel, _buttonStyle))
            {
                _liveValue = OverrideGrid.Bob(_liveValue);
                VanillaBobOverrideLoader.SaveOverride(_sessionWeaponId, _liveValue);
                _statusMsg = $"Saved {_sessionWeaponId} = {_liveValue:F2}";
                _statusUntil = Time.unscaledTime + 3f;
            }
            GUI.enabled = true;

            if (Time.unscaledTime < _statusUntil)
            {
                GUILayout.Label(_statusMsg, _labelStyle);
            }

            // Idle supplement section.
            GUILayout.Space(10f);
            GUILayout.Label("--- Weapon position offset (this weapon) ---", _labelStyle);
            GUILayout.Label("Extra offset while idle: not aiming, sprinting, crouching or in active aim. Needs Custom weapon position on.", _hintStyle);

            _liveSupp.Pitch    = SuppSlider("Pitch (deg)",     _liveSupp.Pitch,    -OverrideGrid.AngleMax, OverrideGrid.AngleMax, SnapAngle);
            _liveSupp.Yaw      = SuppSlider("Yaw (deg)",       _liveSupp.Yaw,      -OverrideGrid.AngleMax, OverrideGrid.AngleMax, SnapAngle);
            _liveSupp.Roll     = SuppSlider("Roll (deg)",      _liveSupp.Roll,     -OverrideGrid.AngleMax, OverrideGrid.AngleMax, SnapAngle);
            _liveSupp.Sideways = SuppSlider("Sideways (m)",    _liveSupp.Sideways, -OverrideGrid.PositionMax, OverrideGrid.PositionMax, SnapPosition);
            _liveSupp.UpDown   = SuppSlider("Up/Down (m)",     _liveSupp.UpDown,   -OverrideGrid.PositionMax, OverrideGrid.PositionMax, SnapPosition);
            _liveSupp.FwdBack  = SuppSlider("Fwd/Back (m)",    _liveSupp.FwdBack,  -OverrideGrid.PositionMax, OverrideGrid.PositionMax, SnapPosition);

            GUILayout.Space(4f);
            GUI.enabled = _sessionWeaponId.Length > 0;
            if (GUILayout.Button("Save idle supplement  →  Aero.FPTweak.Overrides.txt", _buttonStyle))
            {
                _liveSupp = VanillaBobOverrideLoader.Snap(_liveSupp);
                VanillaBobOverrideLoader.SaveSupplement(_sessionWeaponId, _liveSupp);
                _statusMsg = $"Saved supplement for {_sessionWeaponId}";
                _statusUntil = Time.unscaledTime + 3f;
            }
            if (GUILayout.Button("Reset supplement to zero (not saved until you click Save)", _buttonStyle))
            {
                _liveSupp = default;
            }
            GUI.enabled = true;

            // Persistent: the last save's resolved path and verification status. Surfaces the "saved but vanished
            // after restart" case: if the status says "WROTE but verify-read missing the line", the disk was
            // read-only or something synced over it.
            if (!string.IsNullOrEmpty(VanillaBobOverrideLoader.LastSavePath))
            {
                GUILayout.Space(4f);
                GUILayout.Label("Last save path: " + VanillaBobOverrideLoader.LastSavePath, _hintStyle);
                GUILayout.Label("Last save status: " + VanillaBobOverrideLoader.LastSaveStatus, _hintStyle);
            }

            GUILayout.Space(4f);
            KeyCode hk = FPTweakPlugin.VanillaBobTunerKey?.Value ?? KeyCode.None;
            GUILayout.Label($"Hotkey: {hk}  (toggle close) — or Escape", _hintStyle);

            GUILayout.EndArea();
        }

        // Static fields so the method groups are not turned into a new delegate on every OnGUI call.
        static readonly Func<float, float> SnapAngle = OverrideGrid.Angle;
        static readonly Func<float, float> SnapPosition = OverrideGrid.Position;

        // One labelled supplement slider row. Returns the value, snapped only when the slider moved, so opening the
        // tuner leaves the current value alone.
        static float SuppSlider(string label, float value, float min, float max, Func<float, float> snap)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label}: {value,7:F3}", _labelStyle, GUILayout.Width(170f));
            float dragged = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(300f));
            if (dragged != value) value = snap(dragged);
            GUILayout.EndHorizontal();
            return value;
        }

        static void EnsureStyles()
        {
            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    alignment = TextAnchor.UpperLeft,
                    wordWrap = false,
                    richText = false,
                    font = Font.CreateDynamicFontFromOSFont("Consolas", 13)
                };
                _labelStyle.normal.textColor = new Color(0.95f, 1f, 0.95f, 1f);
            }
            if (_buttonStyle == null)
            {
                _buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 13,
                    font = Font.CreateDynamicFontFromOSFont("Consolas", 13)
                };
            }
            if (_hintStyle == null)
            {
                _hintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.UpperLeft,
                    font = Font.CreateDynamicFontFromOSFont("Consolas", 12)
                };
                _hintStyle.normal.textColor = new Color(0.75f, 0.85f, 0.75f, 1f);
            }
            if (_bg == null)
            {
                _bg = new Texture2D(1, 1);
                _bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.75f));
                _bg.Apply();
            }
        }
    }
}
