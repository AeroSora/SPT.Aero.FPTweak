// Pure offline mapping from the numbered settings layout to the release categories, and the list of settings that are
// fixed. Plain C# on purpose: no BepInEx, Unity or game types, so it compiles for net8 (tests) and net472 (the plugin).
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Aero.FPTweak.Motion
{
    // ConfigMigration brings every older file to the numbered layout; this class takes that result on to the categories the
    // settings screen shows. A value stored under a numbered name has to be carried here by hand, because
    // ConfigMigration.ApplyPlan writes only names that are not stored. A value already stored under the new name wins.
    public static class ConfigRegroup
    {
        const string C1 = "Looking around";
        const string C2 = "Walking and leaning";
        const string C3 = "Camera motion";
        const string C4 = "Weapon position";
        const string C5 = "Active aim";
        const string C6 = "Sprint";
        const string C7 = "Walls and corners";
        const string C8 = "Field of view and right mouse hold";

        // Numbered section and key, the category the setting is in now, and the name it has there. The name differs from the key
        // where a switch took the key (earlier files store the slider under the key, so a value stored there that is not a
        // boolean is the slider's).
        static readonly (string From, string Key, string To, string Name)[] Moves =
        {
            (ConfigMigration.S1, "Parallax strength", C1, "Parallax strength"),
            (ConfigMigration.S1, "Parallax while aiming", C1, "Parallax while aiming"),
            (ConfigMigration.S1, "Parallax on iron sights", C1, "Parallax on iron sights"),
            (ConfigMigration.S1, "Parallax without a stock", C1, "Parallax without a stock"),
            (ConfigMigration.S1, "Parallax without a stock on iron sights", C1, "Parallax without a stock on iron sights"),
            (ConfigMigration.S1, "Look sway strength", C1, "Look sway strength"),
            (ConfigMigration.S1, "Look sway up/down", C1, "Look sway up/down"),
            (ConfigMigration.S1, "Look sway while aiming", C1, "Look sway while aiming"),
            (ConfigMigration.S1, "Look sway in active aim", C1, "Look sway in active aim"),
            (ConfigMigration.S1, "Look sway turning point", C1, "Look sway turning point"),
            (ConfigMigration.S1, "View delay strength", C1, "View delay strength"),
            (ConfigMigration.S1, "View delay while aiming", C1, "View delay while aiming"),
            (ConfigMigration.S1, "Weapon slide strength", C1, "Weapon slide strength"),
            (ConfigMigration.S1, "Shot kick strength", C1, "Shot kick strength"),
            (ConfigMigration.S1, "Head tilt on low sights (deg)", C1, "Head tilt on low sights (deg)"),
            (ConfigMigration.S1, "Head tilt on high sights (deg)", C1, "Head tilt on high sights (deg)"),
            (ConfigMigration.S2, "Walk motion strength", C2, "Walk motion strength"),
            (ConfigMigration.S2, "Walk motion while aiming", C2, "Walk motion while aiming"),
            (ConfigMigration.S2, "Sidestep sway strength", C2, "Sidestep sway strength"),
            (ConfigMigration.S2, "Weapon turn when leaning (deg)", C2, "Weapon turn when leaning (deg)"),
            (ConfigMigration.S2, "Idle hand tremor (deg)", C2, "Idle hand tremor (deg)"),
            (ConfigMigration.S1, "Weapon weight influence on motion", C2, "Weapon weight influence on motion"),
            (ConfigMigration.S3, "Headbob", C3, "Headbob"),
            (ConfigMigration.S3, "Per-weapon camera motion tuner key", C3, "Per-weapon camera motion tuner key"),
            (ConfigMigration.S3, "Headbob while aiming", C3, "Headbob while aiming"),
            (ConfigMigration.S3, "Sprint step kick strength", C3, "Sprint step kick strength"),
            (ConfigMigration.S3, "Camera roll while walking (deg)", C3, "Camera roll while walking (deg)"),
            (ConfigMigration.S3, "Camera roll while sprinting (deg)", C3, "Camera roll while sprinting (deg)"),
            (ConfigMigration.S3, "Camera tilt when sidestepping (deg)", C3, "Camera tilt when sidestepping (deg)"),
            (ConfigMigration.S3, "Weapon animation camera bob", C3, "Weapon animation camera bob strength"),
            (ConfigMigration.S3, "Jump and landing camera strength", C3, "Jump and landing camera strength"),
            (ConfigMigration.S3, "Ledge drop camera strength", C3, "Ledge drop camera strength"),
            (ConfigMigration.S4, "Shoulder push when aiming", C4, "Shoulder push strength"),
            (ConfigMigration.S4, "Crouch pose strength", C4, "Crouch pose strength"),
            (ConfigMigration.S5, "Active aim", C5, "Active aim"),
            (ConfigMigration.S5, "Active aim key", C5, "Active aim key"),
            (ConfigMigration.S5, "Active aim speed", C5, "Active aim speed"),
            (ConfigMigration.S5, "Pistol active aim pose strength", C5, "Pistol active aim pose strength"),
            (ConfigMigration.S5, "Active aim settle strength", C5, "Active aim settle strength"),
            (ConfigMigration.S6, "Sprint pose", C6, "Sprint pose"),
            (ConfigMigration.S6, "Weapon follows the view while sprinting", C6, "Weapon follows the view while sprinting"),
            (ConfigMigration.S6, "Same running animation for all long weapons", C6, "Same running animation for all long weapons"),
            (ConfigMigration.S6, "Tac sprint", C6, "Tac sprint"),
            (ConfigMigration.S6, "Lower the weapon when looking down", C6, "Lower the weapon when looking down"),
            (ConfigMigration.S6, "Tac sprint pose strength", C6, "Tac sprint pose strength"),
            (ConfigMigration.S6, "Tac sprint: heaviest weapon (kg)", C6, "Tac sprint: heaviest weapon (kg)"),
            (ConfigMigration.S6, "Tac sprint: longest weapon (cells)", C6, "Tac sprint: longest weapon (cells)"),
            (ConfigMigration.S6, "Tac sprint: lowest ergonomics", C6, "Tac sprint: lowest ergonomics"),
            (ConfigMigration.S7, "Wall stow", C7, "Wall stow"),
            (ConfigMigration.S7, "Smoother weapon pull-back at walls", C7, "Smoother weapon pull-back at walls"),
            (ConfigMigration.S7, "Corner shots hit the screen centre", C7, "Corner shots hit the screen centre"),
            (ConfigMigration.S7, "Wall stow side", C7, "Wall stow side"),
            (ConfigMigration.S7, "Wall stow distance (m)", C7, "Wall stow distance (m)"),
            (ConfigMigration.S7, "Corner adjust strength", C7, "Corner adjust strength"),
            (ConfigMigration.S5, "Modifier key 1", C8, "Modifier key 1"),
            (ConfigMigration.S5, "Modifier key 2", C8, "Modifier key 2"),
            (ConfigMigration.S8, "Zoom trigger", C8, "Zoom trigger"),
            (ConfigMigration.S8, "Wider field of view slider by", C8, "Wider field of view slider by"),
            (ConfigMigration.S8, "Aiming field of view, sights", C8, "Aiming field of view, sights"),
            (ConfigMigration.S8, "Aiming field of view, optics", C8, "Aiming field of view, optics"),
            (ConfigMigration.S8, "Zoom", C8, "Zoom"),
            (ConfigMigration.S8, "Zoom sensitivity, sights", C8, "Zoom sensitivity, sights"),
            (ConfigMigration.S8, "Zoom sensitivity, optics", C8, "Zoom sensitivity, optics"),
            (ConfigMigration.S8, "Walking speed while zoomed (%)", C8, "Walking speed while zoomed (%)"),
            (ConfigMigration.S5, "Hold time (s)", C8, "Hold time (s)"),
        };

        // Settings that are fixed: numbered section and key, and the value they are fixed at.
        static readonly (string From, string Key, string Value)[] Fixed =
        {
            (ConfigMigration.S2, "Walk motion side to side", "1.1"),
            (ConfigMigration.S2, "Walk motion up and down", "1.1"),
            (ConfigMigration.S2, "Walk motion roll and push", "0.9"),
            (ConfigMigration.S4, "Weapon position: forward/back (m)", "-0.015"),
            (ConfigMigration.S4, "Weapon position: up/down (m)", "0.025"),
            (ConfigMigration.S4, "Weapon position: sideways (m)", "-0.04"),
            (ConfigMigration.S6, "Sprint pose: pitch (deg)", "20"),
            (ConfigMigration.S6, "Sprint pose: yaw (deg)", "20"),
            (ConfigMigration.S6, "Sprint pose: roll (deg)", "7.5"),
            (ConfigMigration.S6, "Sprint pose: left-right (m)", "0.07"),
            (ConfigMigration.S6, "Sprint pose: up-down (m)", "0.195"),
            (ConfigMigration.S6, "Sprint pose: toward-away (m)", "0.07"),
            (ConfigMigration.S5, "Active aim cant (deg)", "-45"),
            (ConfigMigration.S5, "Active aim: forward/back (m)", "0"),
            (ConfigMigration.S5, "Active aim: up/down (m)", "0.01"),
            (ConfigMigration.S5, "Active aim: sideways (m)", "-0.01"),
        };

        // The former switch of the right mouse button gestures, stored in its release category or in the numbered one. The
        // switch that replaced it also covers the field of view, so a stored off is reported instead of carried over.
        const string FormerGestures = "Right mouse button gestures";

        static Dictionary<(string, string), (string, string)> _byOldName;

        static Dictionary<(string, string), (string, string)> ByOldName
        {
            get
            {
                if (_byOldName == null)
                {
                    var map = new Dictionary<(string, string), (string, string)>();
                    foreach (var m in Moves) map[(m.From, m.Key)] = (m.To, m.Name);
                    _byOldName = map;
                }
                return _byOldName;
            }
        }

        // The numbered sections of the layout this class starts from.
        public static bool IsNumbered(string section)
        {
            return section == ConfigMigration.S1 || section == ConfigMigration.S2 || section == ConfigMigration.S3 || section == ConfigMigration.S4
                || section == ConfigMigration.S5 || section == ConfigMigration.S6 || section == ConfigMigration.S7 || section == ConfigMigration.S8;
        }

        // The release section and name of a numbered setting, or null if it has none (fixed settings and unknown keys).
        public static (string Section, string Key)? NewName(string section, string key)
        {
            (string, string) to;
            return ByOldName.TryGetValue((section, key), out to) ? (to) : ((string, string)?)null;
        }

        // True for a value stored in a release category under the name a switch has, when it is a number: the value of the
        // slider of earlier files, which has another name now. A stored boolean there is the switch's value.
        public static bool IsSliderUnderSwitchName(string section, string key, string value)
        {
            bool b;
            if (value == null || bool.TryParse(value.Trim(), out b)) return false;
            foreach (var m in Moves)
                if (m.Key != m.Name && m.To == section && m.Key == key) return true;
            return false;
        }

        // The numbered names of the fixed settings with the value each is fixed at.
        public static IEnumerable<(string Section, string Key, string Value)> FixedSettings()
        {
            return Fixed;
        }

        static bool Same(string a, string b)
        {
            double x, y;
            if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                return Math.Abs(x - y) < 1e-4;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // What start-up writes into the settings that are bound, from the stored file: ConfigMigration's plan, moved to the
        // release names. A fixed setting whose value differs from the constant is reported as a loss, with its numbered name.
        public static ConfigMigration.Applied ApplyPlan(IReadOnlyDictionary<(string Section, string Key), string> stored,
            Func<string, string, bool> isBound, IEnumerable<string[]> renames)
        {
            ConfigMigration.Applied plan = ConfigMigration.ApplyPlan(stored, (s, k) => IsNumbered(s) || isBound(s, k), renames);
            var applied = new ConfigMigration.Applied();
            foreach (var m in Moves)
            {
                // The slider's present name wins, then its name under the key, then the numbered name, then the plan's write.
                string value;
                if (stored.ContainsKey((m.To, m.Name)) || !isBound(m.To, m.Name)) continue;
                if (!(stored.TryGetValue((m.To, m.Key), out value) && IsSliderUnderSwitchName(m.To, m.Key, value)))
                    if (!stored.TryGetValue((m.From, m.Key), out value) || value == null)
                        if (!plan.Writes.TryGetValue((m.From, m.Key), out value)) continue;
                applied.Writes[(m.To, m.Name)] = value.Trim();
            }
            foreach (var f in Fixed)
            {
                string value;
                if (!stored.TryGetValue((f.From, f.Key), out value) || value == null)
                    if (!plan.Writes.TryGetValue((f.From, f.Key), out value)) continue;
                if (!Same(value, f.Value))
                    applied.Losses.Add(new ConfigLoss(f.From, f.Key, value.Trim(), "now fixed at " + f.Value));
            }
            string section = C8;
            string gestures;
            if (!stored.TryGetValue((C8, FormerGestures), out gestures) || gestures == null)
            {
                section = ConfigMigration.S5;
                if (!stored.TryGetValue((section, FormerGestures), out gestures) || gestures == null)
                {
                    plan.Writes.TryGetValue((section, FormerGestures), out gestures);
                }
            }
            bool on;
            if (gestures != null && bool.TryParse(gestures.Trim(), out on) && !on)
                applied.Losses.Add(new ConfigLoss(section, FormerGestures, gestures.Trim(), "'Field of view and right mouse hold (RESTART)' replaces it and would also switch the field of view off"));
            applied.Losses.AddRange(plan.Losses);
            return applied;
        }

        // ConfigMigration.ImportRetired with the names moved to the release names. A setting counts as stored when its
        // release name is stored, so the retired files are read once.
        public static ConfigMigration.Applied ImportRetired(IReadOnlyDictionary<(string Section, string Key), string> fov,
            IReadOnlyDictionary<(string Section, string Key), string> gestures, Func<string, string, bool> alreadyStored)
        {
            ConfigMigration.Applied plan = ConfigMigration.ImportRetired(fov, gestures, (s, k) =>
            {
                var name = NewName(s, k);
                return alreadyStored(s, k) || (name != null && alreadyStored(name.Value.Section, name.Value.Key));
            });
            var applied = new ConfigMigration.Applied();
            foreach (var w in plan.Writes)
            {
                var name = NewName(w.Key.Section, w.Key.Key);
                applied.Writes[name != null ? name.Value : w.Key] = w.Value;
            }
            applied.Losses.AddRange(plan.Losses);
            return applied;
        }
    }
}
