// Pure offline converter from the older, larger configuration layout to the 80-entry release layout.
// Plain C# on purpose: no BepInEx, Unity or game types, so it compiles for net8 (tests) and net472 (the plugin).
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Aero.FPTweak.Motion
{
    // One stored value that the release layout cannot carry.
    public sealed class ConfigLoss
    {
        public ConfigLoss(string oldSection, string oldKey, string value, string reason)
        {
            OldSection = oldSection; OldKey = oldKey; Value = value; Reason = reason;
        }

        public string OldSection { get; private set; }
        public string OldKey { get; private set; }
        public string Value { get; private set; }
        public string Reason { get; private set; }
    }

    public static class ConfigMigration
    {
        public sealed class Result
        {
            // The 80 release entries, keyed by new (section, key); values as cfg text.
            public Dictionary<(string Section, string Key), string> Values = new Dictionary<(string Section, string Key), string>();
            // Stored entries the release layout leaves alone (Private add-on and unknown keys), unchanged.
            public Dictionary<(string Section, string Key), string> Passthrough = new Dictionary<(string Section, string Key), string>();
            public List<ConfigLoss> Losses = new List<ConfigLoss>();
        }

        const double Tol = 1e-4;

        const string General = "01 General", Look = "02 Look Sway", Dir = "03 Directional Sway", Par = "04 Parallax",
            Bob = "06 Camera Headbob", Wbn = "07 Weapon Bob & Noise", Head = "08 Head, Deadzone & Lean", Stn = "09 Stances",
            Ads = "10 ADS", Aim = "11 Active Aim", Spr = "12 Sprint", Tac = "13 Tac Sprint", Crc = "14 Crouch",
            Col = "15 Weapon Collision (Drawback & Stow)", Tun = "16 Per-Weapon & Tuner", Cor = "17 Corner Adjust & Smart Lean",
            Jmp = "20 Jump & Landing";

        public const string S1 = "1 Looking around", S2 = "2 Walking and leaning", S3 = "3 Camera motion", S4 = "4 Weapon position",
            S5 = "5 Active aim and right mouse button", S6 = "6 Sprint", S7 = "7 Walls and corners", S8 = "8 Field of view and zoom";

        sealed class Entry
        {
            public string Section, Key, Default;
            public Func<Ctx, string> Rule; // null result: none of the old keys is stored
        }

        sealed class Ctx
        {
            public IReadOnlyDictionary<(string Section, string Key), string> Stored;
            public HashSet<(string, string)> Known = new HashSet<(string, string)>();
            public List<ConfigLoss> Losses = new List<ConfigLoss>();

            public string Get(string s, string k)
            {
                Known.Add((s, k));
                string v;
                return Stored.TryGetValue((s, k), out v) && v != null ? v.Trim() : null;
            }

            public bool? Bool(string s, string k)
            {
                string v = Get(s, k);
                if (v == null) return null;
                if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
                return null;
            }

            public double? Num(string s, string k)
            {
                string v = Get(s, k);
                double d;
                if (v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                return null;
            }

            public void Loss(string s, string k, string reason)
            {
                string v;
                Stored.TryGetValue((s, k), out v);
                Losses.Add(new ConfigLoss(s, k, v == null ? "" : v.Trim(), reason));
            }
        }

        static string Fmt(double d)
        {
            return Math.Round(d, 6).ToString("0.######", CultureInfo.InvariantCulture);
        }

        static bool Same(string a, string b)
        {
            double x, y;
            if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                return Math.Abs(x - y) <= Tol;
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        static Func<Ctx, string> Rename(string s, string k)
        {
            return c => c.Get(s, k);
        }

        // switch false gives 0, else the strength
        static Func<Ctx, string> Gated(string ss, string sk, string vs, string vk)
        {
            return c =>
            {
                bool? sw = c.Bool(ss, sk);
                string v = c.Get(vs, vk);
                if (sw == false) return "0";
                return v;
            };
        }

        // switch on gives 1, off gives 0; the listed fixed components must equal their constants
        static Func<Ctx, string> Flag(string ss, string sk, params string[] components)
        {
            return c =>
            {
                bool? sw = c.Bool(ss, sk);
                for (int i = 0; i + 2 < components.Length; i += 3)
                {
                    string v = c.Get(components[i], components[i + 1]);
                    if (v != null && sw != false && !Same(v, components[i + 2]))
                        c.Loss(components[i], components[i + 1], "Fixed in the release at " + components[i + 2]);
                }
                if (sw == null) return null;
                return sw.Value ? "1" : "0";
            };
        }

        static string SprintPose(Ctx c)
        {
            string v = c.Get(Spr, "Sprint pose model");
            if (v == null) return null;
            if (string.Equals(v, "ScreenOffset", StringComparison.OrdinalIgnoreCase)) return "true";
            if (string.Equals(v, "Vanilla", StringComparison.OrdinalIgnoreCase)) return "false";
            c.Loss(Spr, "Sprint pose model", "Unknown pose model; the release has only on (ScreenOffset) and off (Vanilla)");
            return "true";
        }

        static string LookSwayActive(Ctx c)
        {
            string v = c.Get(Look, "Look sway during active aim");
            string w = c.Get(Look, "Weapon sway during active aim");
            if (w != null && !Same(w, v ?? "0.25"))
                c.Loss(Look, "Weapon sway during active aim", "Merged into Look sway in active aim, which takes Look sway during active aim");
            return v;
        }

        static string ViewDelay(Ctx c)
        {
            bool? en = c.Bool(Head, "Enable weapon deadzone");
            double? m = c.Num(Head, "Deadzone strength (master)");
            double? n = c.Num(Head, "Deadzone strength normally");
            if (en == null && m == null && n == null) return null;
            if (en == false) return "0";
            return Fmt((m ?? 2.5) * (n ?? 1));
        }

        static string ViewDelayAiming(Ctx c)
        {
            double? ads = c.Num(Head, "Deadzone strength during ADS");
            double? n = c.Num(Head, "Deadzone strength normally");
            if (ads == null) return null;
            if (n == null) return Fmt(ads.Value);
            if (Math.Abs(n.Value) < 1e-12)
            {
                c.Loss(Head, "Deadzone strength normally", "Zero has no ratio; View delay while aiming takes the ADS value as it is");
                return Fmt(ads.Value);
            }
            return Fmt(ads.Value / n.Value);
        }

        static string SprintKick(Ctx c)
        {
            bool? en = c.Bool(Bob, "Punch: enable footstep camera punch");
            double? p = c.Num(Bob, "Punch: pitch impulse SPRINT (deg)");
            double? y = c.Num(Bob, "Punch: yaw impulse SPRINT (deg)");
            if (en == null && p == null && y == null) return null;
            if (en == false) return "0";
            double pitch = p ?? 0.5;
            if (y != null && Math.Abs(y.Value - 0.4 * pitch) > Tol)
                c.Loss(Bob, "Punch: yaw impulse SPRINT (deg)", "Yaw is fixed at 0.4 times the pitch in the release");
            return Fmt(pitch / 0.5);
        }

        static string LedgeDrop(Ctx c)
        {
            bool? jump = c.Bool(Jmp, "Enable jump and landing motion");
            bool? ledge = c.Bool(Jmp, "Ledge drop motion");
            string fall = c.Get(Jmp, "Fall strength");
            if (jump == false || ledge == false) return "0"; // either switch off turned the fall motion off
            return fall;
        }

        static string WallStow(Ctx c)
        {
            string quick = c.Get(Col, "Quick stow when face on wall");
            bool on = c.Bool(Col, "Quick stow when face on wall") ?? true;
            bool? custom = c.Bool(Col, "Custom stow pose");
            if (custom.HasValue && custom.Value != on)
                c.Loss(Col, "Custom stow pose", on
                    ? "Wall stow always uses the stow pose in the release"
                    : "Wall stow is off in the release, and the stow pose is off with it");
            return quick;
        }

        static string TacWeight(Ctx c)
        {
            string limit = c.Get(Tac, "Tac sprint: weight limit (kg)");
            double? bull = c.Num(Tac, "Tac sprint: bullpup weight limit (kg)");
            double lim;
            if (!double.TryParse(limit ?? "5.1", NumberStyles.Float, CultureInfo.InvariantCulture, out lim)) lim = 5.1;
            if (bull != null && Math.Abs(bull.Value - (lim + 0.65)) > Tol)
                c.Loss(Tac, "Tac sprint: bullpup weight limit (kg)", "Bullpups get 0.65 kg more than the limit in the release");
            return limit;
        }

        static Entry E(string s, string k, string def, Func<Ctx, string> rule)
        {
            return new Entry { Section = s, Key = k, Default = def, Rule = rule };
        }

        // The release layout: (new section, new key, release default, rule from the old entries).
        static readonly Entry[] Table =
        {
            E(S1, "Look sway strength", "2", Gated(Look, "Enable look sway", Look, "Look sway strength")),
            E(S1, "Look sway while aiming", "0.15", Rename(Look, "Look sway during ADS")),
            E(S1, "Look sway in active aim", "0.25", LookSwayActive),
            E(S1, "Look sway turning point", "2.2", Rename(Look, "Look sway pivot")),
            E(S1, "Look sway up/down", "0.5", Rename(Look, "Look sway vertical strength")),
            E(S1, "Weapon slide strength", "0.1", Rename(Look, "Weapon sway strength")),
            E(S1, "Weapon weight influence on motion", "1", Rename(General, "Weapon weight influence on motion")),
            E(S1, "Parallax strength", "6", Gated(Par, "Enable parallax", Par, "Parallax strength (master)")),
            E(S1, "Parallax while aiming", "0.7", Rename(Par, "Parallax strength during ADS")),
            E(S1, "Shot kick strength", "0.1", Rename(Par, "Shot kick strength")),
            E(S1, "View delay strength", "2.5", ViewDelay),
            E(S1, "View delay while aiming", "1.5", ViewDelayAiming),
            E(S1, "Head tilt on low sights (deg)", "7", Gated(Head, "ADS head tilt: enable", Head, "ADS head tilt: low sight tilt (deg)")),
            E(S1, "Head tilt on high sights (deg)", "1.5", Gated(Head, "ADS head tilt: enable", Head, "ADS head tilt: high sight tilt (deg)")),

            E(S2, "Walk motion strength", "1", Rename(Wbn, "MW walk animation: exaggeration")),
            E(S2, "Walk motion while aiming", "0.5", Rename(Wbn, "MW walk animation: ADS walk intensity")),
            E(S2, "Walk motion side to side", "1.1", Rename(Wbn, "MW walk animation: side-to-side intensity")),
            E(S2, "Walk motion up and down", "1.1", Rename(Wbn, "MW walk animation: up-down intensity")),
            E(S2, "Walk motion roll and push", "0.9", Rename(Wbn, "MW walk animation: roll and push intensity")),
            E(S2, "Sidestep sway strength", "0.1", Gated(Dir, "Enable directional sway", Dir, "Directional sway strength (master)")),
            E(S2, "Idle hand tremor (deg)", "0.05", Gated(Wbn, "Weapon noise: enable", Wbn, "Weapon noise: magnitude (deg)")),
            E(S2, "Weapon turn when leaning (deg)", "15", Gated(Head, "Enable lean weapon rotation", Head, "Lean weapon yaw at full lean (deg)")),

            E(S3, "Headbob", "true", Rename(Bob, "Enable headbob (master)")),
            E(S3, "Headbob while aiming", "0.3", Rename(Bob, "Headbob during ADS")),
            E(S3, "Sprint step kick strength", "1", SprintKick),
            E(S3, "Camera roll while walking (deg)", "0.4", Gated(Bob, "Procedural roll: enable opposite-foot roll", Bob, "Procedural roll: magnitude WALK (deg)")),
            E(S3, "Camera roll while sprinting (deg)", "2.4", Gated(Bob, "Procedural roll: enable opposite-foot roll", Bob, "Procedural roll: magnitude SPRINT (deg)")),
            E(S3, "Camera tilt when sidestepping (deg)", "3", Gated(Bob, "Sidestep lean: enable Black Mesa tilt", Bob, "Sidestep lean: magnitude (deg)")),
            E(S3, "Weapon animation camera bob", "3", Rename(Tun, "Vanilla headbob intensity (master)")),
            E(S3, "Per-weapon camera motion tuner key", "F2", Rename(Tun, "Vanilla bob tuner: hotkey")),
            E(S3, "Jump and landing camera strength", "2", Gated(Jmp, "Enable jump and landing motion", Jmp, "Jump strength")),
            E(S3, "Ledge drop camera strength", "2", LedgeDrop),

            E(S4, "Weapon position: forward/back (m)", "-0.015", Rename(Stn, "Idle hands: forward/back (m)")),
            E(S4, "Weapon position: up/down (m)", "0.025", Rename(Stn, "Idle hands: up/down (m)")),
            E(S4, "Weapon position: sideways (m)", "-0.04", Rename(Stn, "Idle hands: sideways (m)")),
            E(S4, "Crouch pose strength", "1", Flag(Crc, "Enable crouch viewmodel offset")),
            E(S4, "Shoulder push when aiming", "0.2", Gated(Ads, "Advanced ADS transitions", Ads, "ADS shoulder throw intensity")),

            E(S5, "Active aim", "true", Rename(Aim, "Enable active aim")),
            E(S5, "Active aim key", "Mouse4", Rename(Aim, "Active aim: keybind")),
            E(S5, "Right mouse button gestures", "true", Rename(Aim, "Enable hybrid aiming")),
            E(S5, "Hold time (s)", "0.15", null),
            E(S5, "Modifier key 1", "LeftAlt", null),
            E(S5, "Modifier key 2", "LeftControl", null),
            E(S5, "Active aim speed", "3.4", Rename(Aim, "Active aim: transition speed")),
            E(S5, "Active aim cant (deg)", "-45", Rename(Aim, "Active aim hands: yaw (deg)")),
            E(S5, "Active aim: forward/back (m)", "0", Rename(Aim, "Active aim hands: forward/back (m)")),
            E(S5, "Active aim: up/down (m)", "0.01", Rename(Aim, "Active aim hands: up/down (m)")),
            E(S5, "Active aim: sideways (m)", "-0.01", Rename(Aim, "Active aim hands: sideways (m)")),
            E(S5, "Pistol active aim pose strength", "1", null),
            E(S5, "Active aim settle strength", "1", Flag(Aim, "Enable active aim settle",
                Aim, "Active aim settle: jab (m)", "-0.2", Aim, "Active aim settle: head dip (deg)", "0.2")),

            E(S6, "Sprint pose", "true", SprintPose),
            E(S6, "Sprint pose: pitch (deg)", "20", Rename(Spr, "Sprint offset: pitch (deg)")),
            E(S6, "Sprint pose: yaw (deg)", "20", Rename(Spr, "Sprint offset: yaw (deg)")),
            E(S6, "Sprint pose: roll (deg)", "7.5", Rename(Spr, "Sprint offset: roll (deg)")),
            E(S6, "Sprint pose: left-right (m)", "0.07", Rename(Spr, "Sprint offset: left-right (m)")),
            E(S6, "Sprint pose: up-down (m)", "0.195", Rename(Spr, "Sprint offset: up-down (m)")),
            E(S6, "Sprint pose: toward-away (m)", "0.07", Rename(Spr, "Sprint offset: toward-away (m)")),
            E(S6, "Lower the weapon when looking down", "0.5", Rename(Spr, "Running pan-down: strength")),
            E(S6, "Same running animation for all long weapons", "true", Rename(Spr, "Force uniform running animation")),
            E(S6, "Weapon follows the view while sprinting", "true", Rename(Spr, "Sprint camera coupling")),
            E(S6, "Return time after sprint (s)", "0.6", Gated(Spr, "Sprint exit: stretch the return to idle", Spr, "Sprint exit: return time (s)")),
            E(S6, "Tac sprint", "true", Rename(Tac, "Enable tac sprint")),
            E(S6, "Tac sprint: heaviest weapon (kg)", "5.1", TacWeight),
            E(S6, "Tac sprint: longest weapon (cells)", "6", Rename(Tac, "Tac sprint: length limit (cells)")),
            E(S6, "Tac sprint: lowest ergonomics", "35", Rename(Tac, "Tac sprint: minimum ergonomics")),
            E(S6, "Tac sprint pose strength", "1", Flag(Tac, "Enable tac sprint viewmodel offset")),

            E(S7, "Corner adjust strength", "1", Flag(Cor, "Corner adjust: enable",
                Cor, "Corner adjust: sideways shift (m)", "0.07", Cor, "Corner adjust: dip (m)", "0.03", Cor, "Corner adjust: cant (deg)", "20")),
            E(S7, "Corner shots hit the screen centre", "true", Rename(Cor, "Corner adjust: bend shots to screen centre")),
            E(S7, "Wall stow", "true", WallStow),
            E(S7, "Wall stow distance (m)", "0.5", Rename(Col, "Quick stow face distance (m)")),
            E(S7, "Wall stow side", "Left", Rename(Col, "Stow side")),
            E(S7, "Smoother weapon pull-back at walls", "true", Rename(Col, "Tune weapon drawback near walls")),

            // No entry of the old layout feeds these; the files of the retired plugins are read in their own step.
            E(S8, "Wider field of view slider by", "30", null),
            E(S8, "Aiming field of view, sights", "60", null),
            E(S8, "Aiming field of view, optics", "60", null),
            E(S8, "Zoom trigger", "HoldRightMouseWhileAiming", null),
            E(S8, "Zoom", "2", null),
            E(S8, "Zoom sensitivity, sights", "0.7", null),
            E(S8, "Zoom sensitivity, optics", "0.8", null),
            E(S8, "Walking speed while zoomed (%)", "30", null),
        };

        static (string, string, string) F(string s, string k, string v) { return (s, k, v); }
        static (string, string) P(string s, string k) { return (s, k); }
        static (string, string) D(string s, string k) { return (s, k); }

        // Old entries that become constants in the release. A stored value that differs is reported as a loss.
        static readonly (string Section, string Key, string Value)[] Fixed =
        {
            F("01 General", "Movement detection threshold (advanced)", "0.001"),
            F("02 Look Sway", "Look speed smoothing (advanced)", "80"),
            F("02 Look Sway", "Look speed limit (advanced)", "0.1"),
            F("02 Look Sway", "Look sway lag (s)", "0.02"),
            F("02 Look Sway", "Look sway max angle (deg)", "10"),
            F("02 Look Sway", "Look sway response (1/s)", "6"),
            F("02 Look Sway", "Weapon sway position strength", "0.75"),
            F("02 Look Sway", "Weapon sway rotation strength", "2"),
            F("02 Look Sway", "Weapon sway position speed (1/s)", "15"),
            F("02 Look Sway", "Weapon sway rotation speed (1/s)", "6"),
            F("02 Look Sway", "Weapon sway return speed (1/s)", "30"),
            F("02 Look Sway", "Weapon sway rotation input clamp (advanced)", "0.01"),
            F("02 Look Sway", "Weapon sway rotation final clamp (advanced)", "0.06"),
            F("02 Look Sway", "Weapon sway during ADS clamp", "0"),
            F("02 Look Sway", "Weapon sway trailing blend", "0.5"),
            F("02 Look Sway", "Weapon sway settle speed (1/s)", "90"),
            F("02 Look Sway", "Movement sway about the look sway pivot", "true"),
            F("03 Directional Sway", "Directional sway change speed", "3"),
            F("03 Directional Sway", "Directional sway during ADS", "0.3"),
            F("03 Directional Sway", "Directional sway during active aim", "0.3"),
            F("03 Directional Sway", "Sidestep X position offset", "0.015"),
            F("03 Directional Sway", "Sidestep Z position offset", "0.015"),
            F("03 Directional Sway", "Sidestep Z lean strength", "0.005"),
            F("03 Directional Sway", "Forward/back X pitch strength", "0.003"),
            F("04 Parallax", "Parallax drift size", "1"),
            F("04 Parallax", "Parallax target catchup speed", "20"),
            F("04 Parallax", "Parallax output smoothing", "10"),
            F("04 Parallax", "Parallax recovery speed (1/s)", "1"),
            F("04 Parallax", "Parallax max magnitude (rifles)", "0.02"),
            F("04 Parallax", "Parallax max magnitude (pistols)", "0.015"),
            F("04 Parallax", "Pistol parallax extra strength", "1.5"),
            F("04 Parallax", "Parallax during active aim", "0"),
            F("04 Parallax", "Parallax weapon balance factor (advanced)", "1"),
            F("04 Parallax", "Parallax vertical strength", "0.5"),
            F("04 Parallax", "Shot kick recovery speed", "50"),
            F("04 Parallax", "Shot kick weapon-weight scale", "1"),
            F("06 Camera Headbob", "Headbob during active aim", "1"),
            F("06 Camera Headbob", "Punch: pitch impulse (deg)", "0"),
            F("06 Camera Headbob", "Punch: yaw impulse (deg)", "0"),
            F("06 Camera Headbob", "Punch: decay speed", "20"),
            F("06 Camera Headbob", "Procedural roll: lerp speed", "3"),
            F("06 Camera Headbob", "Sidestep lean: lerp speed", "4"),
            F("07 Weapon Bob & Noise", "MW walk animation: reduction during active aim", "0.5"),
            F("07 Weapon Bob & Noise", "MW walk animation: hipfire motion kept in ADS", "0.4"),
            F("07 Weapon Bob & Noise", "MW walk animation: full-strength speed (m/s)", "0.8"),
            F("07 Weapon Bob & Noise", "Smooth walk bob and sprint offset between frames", "true"),
            F("07 Weapon Bob & Noise", "Weapon noise: frequency", "2"),
            F("07 Weapon Bob & Noise", "Weapon noise: ADS attenuation", "1"),
            F("07 Weapon Bob & Noise", "Weapon noise: active-aim attenuation", "1"),
            F("08 Head, Deadzone & Lean", "Lean weapon roll at full lean (deg)", "0"),
            F("08 Head, Deadzone & Lean", "Lean weapon pitch at full lean (deg)", "0"),
            F("08 Head, Deadzone & Lean", "Lean weapon roll \u2014 ADS (deg)", "0"),
            F("08 Head, Deadzone & Lean", "Lean weapon pitch \u2014 ADS (deg)", "0"),
            F("08 Head, Deadzone & Lean", "Lean weapon yaw \u2014 ADS (deg)", "0"),
            F("08 Head, Deadzone & Lean", "Lean weapon rotation speed", "7"),
            F("08 Head, Deadzone & Lean", "Deadzone during active aim", "0.5"),
            F("08 Head, Deadzone & Lean", "Head follow weapon speed", "35"),
            F("08 Head, Deadzone & Lean", "Deadzone trigger sensitivity", "7.5"),
            F("08 Head, Deadzone & Lean", "Deadzone memory decay (advanced)", "9"),
            F("08 Head, Deadzone & Lean", "Head yaw scale with deadzone", "1.5"),
            F("08 Head, Deadzone & Lean", "ADS head tilt: low sight height (m)", "0.035"),
            F("08 Head, Deadzone & Lean", "ADS head tilt: high sight height (m)", "0.085"),
            F("09 Stances", "Idle baseline: transition speed", "1"),
            F("09 Stances", "Idle hands: pitch (deg)", "0"),
            F("09 Stances", "Idle hands: yaw (deg)", "0"),
            F("09 Stances", "Idle hands: roll (deg)", "0"),
            F("10 ADS", "Affect stance transition too", "true"),
            F("10 ADS", "Scale by weapon stats", "true"),
            F("10 ADS", "ADS transition stat intensity", "1"),
            F("10 ADS", "Stance transition stat intensity", "1"),
            F("10 ADS", "Shoulder throw: forward amount (m)", "0.02"),
            F("10 ADS", "Shoulder throw: up amount (m)", "-0.015"),
            F("10 ADS", "Shoulder throw: yaw (deg)", "6"),
            F("10 ADS", "Shoulder throw: pitch (deg)", "-3"),
            F("10 ADS", "Shoulder throw: roll (deg)", "-1.5"),
            F("10 ADS", "Shoulder throw: speed", "2"),
            F("10 ADS", "Shoulder settle speed", "1.5"),
            F("10 ADS", "Shoulder throw: duration (s)", "0.15"),
            F("11 Active Aim", "Active aim: damping", "0.7"),
            F("11 Active Aim", "Active aim: look sway reduction", "0.5"),
            F("11 Active Aim", "Active aim: movement sway reduction", "0.85"),
            F("11 Active Aim", "Disable left stance while active aiming", "true"),
            F("11 Active Aim", "Active aim hands: pitch (deg)", "0"),
            F("11 Active Aim", "Active aim hands: roll (deg)", "0"),
            F("11 Active Aim", "Pistol active aim: pitch (deg)", "0"),
            F("11 Active Aim", "Pistol active aim: yaw (deg)", "-35"),
            F("11 Active Aim", "Pistol active aim: roll (deg)", "0"),
            F("11 Active Aim", "Pistol active aim: forward/back (m)", "0"),
            F("11 Active Aim", "Pistol active aim: up/down (m)", "0.1"),
            F("11 Active Aim", "Pistol active aim: sideways (m)", "-0.05"),
            F("11 Active Aim", "Active aim settle: dip timing", "0.97"),
            F("11 Active Aim", "Active aim settle: dip recovery (s)", "2"),
            F("12 Sprint", "Sprint viewmodel stickiness (less lag while running)", "1"),
            F("12 Sprint", "Sprint coupling break threshold (deg/s)", "450"),
            F("12 Sprint", "Sprint offset: blend speed", "4"),
            F("12 Sprint", "Sprint offset: exit settle time (s)", "0.4"),
            F("12 Sprint", "Running pan-down: full at look-down angle (deg)", "60"),
            F("12 Sprint", "Uniform running animation: weapon length (cells)", "5"),
            F("12 Sprint", "Uniform running animation: minimum weapon length (cells)", "3"),
            F("13 Tac Sprint", "Adjust right elbow during tac sprint", "true"),
            F("13 Tac Sprint", "Tac sprint right elbow: right offset (m)", "0"),
            F("13 Tac Sprint", "Tac sprint right elbow: up offset (m)", "-0.3"),
            F("13 Tac Sprint", "Tac sprint right elbow: forward offset (m)", "0"),
            F("13 Tac Sprint", "Tac sprint: reset delay (s)", "0.5"),
            F("13 Tac Sprint", "Tac sprint: compact hold amount", "1.9"),
            F("13 Tac Sprint", "Tac sprint offset: transition speed", "4"),
            F("13 Tac Sprint", "Tac sprint offset: damping", "0.4"),
            F("13 Tac Sprint", "Tac-to-normal handoff damping (tac layer)", "0.5"),
            F("13 Tac Sprint", "Stamina-exhausted exit speed", "0.6"),
            F("13 Tac Sprint", "Tac sprint hands: pitch (deg)", "-15"),
            F("13 Tac Sprint", "Tac sprint hands: yaw (deg)", "0"),
            F("13 Tac Sprint", "Tac sprint hands: roll (deg)", "5"),
            F("13 Tac Sprint", "Tac sprint hands: forward/back (m)", "-0.05"),
            F("13 Tac Sprint", "Tac sprint hands: up/down (m)", "-0.05"),
            F("13 Tac Sprint", "Tac sprint hands: sideways (m)", "0.05"),
            F("14 Crouch", "Crouch: transition speed", "3"),
            F("14 Crouch", "Crouch: damping", "3"),
            F("14 Crouch", "Crouch: ADS transition speed", "4"),
            F("14 Crouch", "Crouch: ADS damping", "2"),
            F("14 Crouch", "Crouch hands: pitch (deg)", "0"),
            F("14 Crouch", "Crouch hands: yaw (deg)", "-15"),
            F("14 Crouch", "Crouch hands: roll (deg)", "0"),
            F("14 Crouch", "Crouch hands: forward/back (m)", "-0.02"),
            F("14 Crouch", "Crouch hands: up/down (m)", "-0.02"),
            F("14 Crouch", "Crouch hands: sideways (m)", "-0.05"),
            F("15 Weapon Collision (Drawback & Stow)", "Weapon drawback blend speed", "9"),
            F("15 Weapon Collision (Drawback & Stow)", "Weapon drawback engage speed", "14"),
            F("15 Weapon Collision (Drawback & Stow)", "Weapon drawback return speed", "8"),
            F("15 Weapon Collision (Drawback & Stow)", "Stow transition time (s)", "0.3"),
            F("15 Weapon Collision (Drawback & Stow)", "Stow exit time (s)", "0.375"),
            F("15 Weapon Collision (Drawback & Stow)", "Right stow: left elbow lower (m)", "0.2"),
            F("15 Weapon Collision (Drawback & Stow)", "Right stow correction: pitch (deg)", "-5.433645E-07"),
            F("15 Weapon Collision (Drawback & Stow)", "Right stow correction: yaw (deg)", "15.08108"),
            F("15 Weapon Collision (Drawback & Stow)", "Right stow correction: roll (deg)", "-15.08108"),
            F("15 Weapon Collision (Drawback & Stow)", "Right stow correction: left-right (m)", "-0.01081081"),
            F("15 Weapon Collision (Drawback & Stow)", "Right stow correction: toward-away (m)", "0.002702702"),
            F("15 Weapon Collision (Drawback & Stow)", "Right stow correction: up-down (m)", "-0.05945946"),
            F("15 Weapon Collision (Drawback & Stow)", "Stow left elbow: right offset (m)", "-0.15"),
            F("15 Weapon Collision (Drawback & Stow)", "Stow left elbow: up offset (m)", "-0.5"),
            F("15 Weapon Collision (Drawback & Stow)", "Stow left elbow: forward offset (m)", "0"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: side wall sensing", "true"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: side probe offset (m)", "0.2"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: bend distance smoothing (s)", "0.25"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: hold time (s)", "0.3"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: release time (s)", "0.35"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: side switch margin", "0.15"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: side switch time (s)", "0.2"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: aim distance when nothing is hit (m)", "50"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: minimum aim distance (m)", "1"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: side reach (m)", "1"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: view padding (deg)", "20"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: view padding reach (m)", "2"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: response time (s)", "0.15"),
            F("17 Corner Adjust & Smart Lean", "Corner adjust: strength while aiming", "0.04953272"),
            F("18 Shared Transitions", "Aim fade time (s)", "0.25"),
            F("18 Shared Transitions", "Sprint fade time (s)", "0.25"),
            F("18 Shared Transitions", "Tac sprint fade time (s)", "0.25"),
            F("18 Shared Transitions", "Busy hands fade time (s)", "0.12"),
            F("20 Jump & Landing", "Takeoff dip strength", "0.4"),
            F("20 Jump & Landing", "Landing dip strength", "0.8"),
            F("20 Jump & Landing", "Airborne camera tilt", "0.1"),
            F("20 Jump & Landing", "Ledge drop: start delay (s)", "0.3"),
            F("20 Jump & Landing", "Ledge drop: full at (s)", "1"),
            F("20 Jump & Landing", "Suppress vanilla airborne motion reaction", "true"),
            F("98 Developer", "Active-aim cross-axis correction", "true"),
            F("Aero.SettingsBridge", "Modifier held when RMB goes down", "PrioritizeEftCommand"),
            F("Aero.SettingsBridge", "Modifier pressed during an RMB hold", "PassToEft"),
        };

        // Old entries that move to the private add-on: left in place.
        static readonly (string Section, string Key)[] Private =
        {
            P("04 Parallax", "Parallax during custom stance"),
            P("08 Head, Deadzone & Lean", "Deadzone during custom stance"),
            P("09 Stances", "Stance gesture key"),
            P("09 Stances", "Stance gesture threshold (deg)"),
            P("09 Stances", "Stance crossfade hand-off"),
            P("09 Stances", "Heavy weapon reduced stances"),
            P("09 Stances", "Patrol: auto stance"),
            P("09 Stances", "Patrol: delay (s)"),
            P("09 Stances", "Patrol: transition speed"),
            P("09 Stances", "Pistol patrol: transition speed"),
            P("09 Stances", "Stance benefits"),
            P("09 Stances", "High ready: movement speed (x)"),
            P("09 Stances", "High ready: movement speed while aiming (x)"),
            P("09 Stances", "High ready: aim speed (x)"),
            P("09 Stances", "High ready: arm stamina regen (x)"),
            P("09 Stances", "High ready: stops torso stamina regen"),
            P("09 Stances", "Low ready: movement speed while aiming (x)"),
            P("09 Stances", "Low ready: strafe speed while aiming (x)"),
            P("09 Stances", "Low ready: backward speed while aiming (x)"),
            P("09 Stances", "Low ready: aim speed (x)"),
            P("09 Stances", "Low ready: arm stamina regen (x)"),
            P("09 Stances", "Low ready: torso stamina regen (x)"),
            P("09 Stances", "High ready: sprint speed (x)"),
            P("09 Stances", "Stance change sound volume"),
            P("09 Stances", "High ready: transition speed"),
            P("09 Stances", "High ready: trim pitch (deg)"),
            P("09 Stances", "High ready: trim yaw (deg)"),
            P("09 Stances", "High ready: trim roll (deg)"),
            P("09 Stances", "High ready: trim sideways (m)"),
            P("09 Stances", "High ready: trim up/down (m)"),
            P("09 Stances", "High ready: trim forward/back (m)"),
            P("09 Stances", "Low ready: transition speed"),
            P("09 Stances", "Low ready: trim pitch (deg)"),
            P("09 Stances", "Low ready: trim yaw (deg)"),
            P("09 Stances", "Low ready: trim roll (deg)"),
            P("09 Stances", "Low ready: trim sideways (m)"),
            P("09 Stances", "Low ready: trim up/down (m)"),
            P("09 Stances", "Low ready: trim forward/back (m)"),
            P("10 ADS", "Stance shoulder throw intensity"),
            P("15 Weapon Collision (Drawback & Stow)", "Short stock: at walls"),
            P("15 Weapon Collision (Drawback & Stow)", "Short stock: speed"),
            P("15 Weapon Collision (Drawback & Stow)", "Short stock: effective shortening"),
            P("15 Weapon Collision (Drawback & Stow)", "Short stock: travel scale"),
            P("98 Developer", "Corner adjust: log sensor readings"),
            P("98 Developer", "Test: hold the active-aim key"),
            P("98 Developer", "Test: request stance"),
            P("98 Developer", "Test: disable running pan-down"),
            P("98 Developer", "Diagnostics: log shot path"),
            P("98 Developer", "Enable weapon-distance catchnet"),
            P("98 Developer", "Weapon catchnet distance (m)"),
            P("98 Developer", "Enable diagnostic logging"),
            P("98 Developer", "Diagnostics: stance layer test offset"),
            P("98 Developer", "Diagnostics: hand layer test offset"),
            P("99 Pose Editor", "Pose editor key"),
        };

        // Old entries with no effect today; dropped without a loss.
        static readonly (string Section, string Key)[] Deleted =
        {
            D(Ads, "ADS transition speed"), D(Ads, "Reset positions when aiming"),
            D(Ads, "ADS hands: pitch (deg)"), D(Ads, "ADS hands: yaw (deg)"), D(Ads, "ADS hands: roll (deg)"),
            D(Ads, "ADS hands: forward/back (m)"), D(Ads, "ADS hands: up/down (m)"), D(Ads, "ADS hands: sideways (m)"),
            D("98 Developer", "MW walk animation: native timing"), D("Aero.SettingsBridge", "Modifier key 3"),
            D("15 Weapon Collision (Drawback & Stow)", "Weapon drawback recovery time (s)"),
        };

        // Stored values of Fixed entries that differ from the constant (same parse and tolerance as Migrate). Other
        // keys are ignored.
        public static List<ConfigLoss> FixedLosses(IReadOnlyDictionary<(string Section, string Key), string> stored)
        {
            var losses = new List<ConfigLoss>();
            foreach (var f in Fixed)
            {
                string v;
                if (stored.TryGetValue((f.Section, f.Key), out v) && v != null && !Same(v, f.Value))
                    losses.Add(new ConfigLoss(f.Section, f.Key, v, "Fixed in the release at " + f.Value));
            }
            return losses;
        }

        public sealed class Applied
        {
            public Dictionary<(string Section, string Key), string> Writes = new Dictionary<(string Section, string Key), string>();
            public List<ConfigLoss> Losses = new List<ConfigLoss>();
        }

        static HashSet<(string, string)> _reads;

        // True for every old key a Table rule reads, and for the Fixed and Deleted keys.
        public static bool ReadsKey(string section, string key)
        {
            if (_reads == null)
            {
                var c = new Ctx { Stored = new Dictionary<(string Section, string Key), string>() };
                foreach (Entry e in Table)
                    if (e.Rule != null) e.Rule(c);
                foreach (var f in Fixed) c.Known.Add((f.Section, f.Key));
                foreach (var d in Deleted) c.Known.Add(d);
                _reads = c.Known;
            }
            return _reads.Contains((section, key));
        }

        // What start-up writes into the release settings that are bound, from the stored file. Old-name renames are
        // applied first (the new name takes the old value unless stored); a value already stored under a release name
        // wins. Losses are those whose old key is not bound (a bound key keeps its value) and that FixedLosses does
        // not already report.
        public static Applied ApplyPlan(IReadOnlyDictionary<(string Section, string Key), string> stored,
            Func<string, string, bool> isBound, IEnumerable<string[]> renames)
        {
            var copy = new Dictionary<(string Section, string Key), string>();
            foreach (var kv in stored) copy[kv.Key] = kv.Value;
            foreach (string[] r in renames)
            {
                string v;
                if (copy.TryGetValue((r[0], r[1]), out v) && !copy.ContainsKey((r[2], r[3]))) copy[(r[2], r[3])] = v;
            }
            Result result = Migrate(copy);
            var applied = new Applied();
            foreach (var kv in result.Values)
                if (isBound(kv.Key.Section, kv.Key.Key) && !stored.ContainsKey(kv.Key)) applied.Writes[kv.Key] = kv.Value;
            var fixedKeys = new HashSet<(string, string)>();
            foreach (var f in Fixed) fixedKeys.Add((f.Section, f.Key));
            foreach (ConfigLoss l in result.Losses)
                if (!isBound(l.OldSection, l.OldKey) && !fixedKeys.Contains((l.OldSection, l.OldKey))) applied.Losses.Add(l);
            return applied;
        }

        // Converts stored values (old layout, new layout or a mix) to the release layout. Where an old key is stored
        // it wins; else a stored new key is kept; else the release default is used.
        public static Result Migrate(IReadOnlyDictionary<(string Section, string Key), string> stored)
        {
            var c = new Ctx { Stored = stored };
            var r = new Result();
            var newKeys = new HashSet<(string, string)>();
            foreach (Entry e in Table)
            {
                newKeys.Add((e.Section, e.Key));
                string v = e.Rule == null ? null : e.Rule(c);
                if (v == null)
                {
                    string cur;
                    v = stored.TryGetValue((e.Section, e.Key), out cur) && cur != null ? cur.Trim() : e.Default;
                }
                r.Values[(e.Section, e.Key)] = v;
            }
            foreach (var f in Fixed)
            {
                c.Known.Add((f.Section, f.Key));
                string v;
                if (stored.TryGetValue((f.Section, f.Key), out v) && v != null && !Same(v, f.Value))
                    c.Loss(f.Section, f.Key, "Fixed in the release at " + f.Value);
            }
            foreach (var d in Deleted) c.Known.Add(d);
            foreach (var kv in stored)
            {
                if (c.Known.Contains((kv.Key.Section, kv.Key.Key)) || newKeys.Contains((kv.Key.Section, kv.Key.Key))) continue;
                r.Passthrough[(kv.Key.Section, kv.Key.Key)] = kv.Value;
            }
            r.Losses = c.Losses;
            return r;
        }
            // Settings files of the other plugins whose features moved into the release. They are read once and never
            // written.
        public const string RetiredFovFile = "aero.fov.cfg", RetiredGestureFile = "aero.settingsbridge.cfg";

        static readonly (string Section, string Key, string NewSection, string NewKey)[] RetiredCopies =
        {
            ("Field of view", "Aiming field of view, sights", S8, "Aiming field of view, sights"),
            ("Field of view", "Aiming field of view, magnified optics", S8, "Aiming field of view, optics"),
            ("Zoom", "Zoom sensitivity multiplier, optics", S8, "Zoom sensitivity, optics"),
            ("Zoom", "Zoom sensitivity multiplier, other sights", S8, "Zoom sensitivity, sights"),
            ("Zoom", "Walk speed while zoomed (RMB hold), percent", S8, "Walking speed while zoomed (%)"),
            ("RMB gestures", "RMB hold threshold (seconds)", S5, "Hold time (s)"),
            ("RMB gestures", "Modifier key 1", S5, "Modifier key 1"),
            ("RMB gestures", "Modifier key 2", S5, "Modifier key 2"),
        };

        // Maps the stored values of the retired field of view and gesture settings to the release entries. A release
        // entry that was already stored is neither written nor reported, so the import runs once.
        public static Applied ImportRetired(IReadOnlyDictionary<(string Section, string Key), string> fov,
            IReadOnlyDictionary<(string Section, string Key), string> gestures, Func<string, string, bool> alreadyStored)
        {
            var a = new Applied();
            Func<IReadOnlyDictionary<(string Section, string Key), string>, string, string, string> get = (d, s, k) =>
            {
                string v;
                return d != null && d.TryGetValue((s, k), out v) && v != null ? v.Trim() : null;
            };
            foreach (var c in RetiredCopies)
            {
                string v = get(c.Section == "RMB gestures" ? gestures : fov, c.Section, c.Key);
                if (v != null && !alreadyStored(c.NewSection, c.NewKey)) a.Writes[(c.NewSection, c.NewKey)] = v;
            }

            string trigger = get(fov, "Zoom", "Zoom trigger");
            if (trigger != null && !alreadyStored(S8, "Zoom trigger"))
            {
                if (trigger == "RmbHoldInAds") a.Writes[(S8, "Zoom trigger")] = "HoldRightMouseWhileAiming";
                else if (trigger == "HoldBreath" || trigger == "Off") a.Writes[(S8, "Zoom trigger")] = trigger;
                else a.Losses.Add(new ConfigLoss("Zoom", "Zoom trigger", trigger, "unknown zoom trigger"));
            }

            if (!alreadyStored(S8, "Zoom"))
            {
                string optics = get(fov, "Zoom", "Zoom field of view multiplier, optics");
                string sights = get(fov, "Zoom", "Zoom field of view multiplier, other sights");
                double m, zoom = 0;
                if (optics != null)
                {
                    if (double.TryParse(optics, NumberStyles.Float, CultureInfo.InvariantCulture, out m) && m > 0)
                    {
                        zoom = 1 / m;
                        a.Writes[(S8, "Zoom")] = Fmt(zoom);
                    }
                    else a.Losses.Add(new ConfigLoss("Zoom", "Zoom field of view multiplier, optics", optics, "not a multiplier above 0"));
                }
                if (sights != null)
                {
                    bool carried = zoom > 0 && double.TryParse(sights, NumberStyles.Float, CultureInfo.InvariantCulture, out m) && m > 0
                        && Math.Round(1 / m, 2) == Math.Round(zoom, 2);
                    if (!carried)
                        a.Losses.Add(new ConfigLoss("Zoom", "Zoom field of view multiplier, other sights", sights,
                            zoom > 0 ? "the release has one zoom for every sight, taken from the optics multiplier (" + Fmt(zoom) + "x)" : "no zoom could be taken from the optics multiplier"));
                }
            }

            if (!alreadyStored(S5, "Hold time (s)"))
            {
                string third = get(gestures, "RMB gestures", "Modifier key 3");
                if (third != null && third != "None")
                    a.Losses.Add(new ConfigLoss("RMB gestures", "Modifier key 3", third, "the release has two modifier keys"));
                foreach (var rule in new[] { ("Modifier held when RMB goes down", "PrioritizeEftCommand"), ("Modifier pressed during an RMB hold", "PassToEft") })
                {
                    string v = get(gestures, "RMB gestures", rule.Item1);
                    if (v != null && v != rule.Item2)
                        a.Losses.Add(new ConfigLoss("RMB gestures", rule.Item1, v, "fixed in the release at " + rule.Item2));
                }
            }
            return a;
        }
    }
}
