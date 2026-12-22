using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Per-weapon idle supplement: an additive viewmodel transform applied on top of the idle pose for a specific
    // weapon, set from the tuner. Rotation is X/Y/Z Euler degrees; position is sideways, up-down and forward-back in
    // meters (the stance offset axis convention).
    public struct SupplementOffset
    {
        public float Pitch, Yaw, Roll;          // rotation X/Y/Z (degrees)
        public float Sideways, UpDown, FwdBack; // position (meters)

        public Vector3 Rotation => new Vector3(Pitch, Yaw, Roll);
        public Vector3 Position => new Vector3(Sideways, UpDown, FwdBack);
    }

    // File-based per-weapon vanilla-headbob intensity override. Each line of Aero.FPTweak.Overrides.txt, next to the
    // DLL, lists comma-separated weapon template ids, then "=" and the intensity to apply when those weapons are
    // equipped; "#" starts a full-line comment, blank lines are ignored and the last definition wins if an id repeats
    // (logged). Load() can be called at any time (the tuner's reload hotkey does) and creates the file
    // with a header and commented examples on first run.
    internal static class VanillaBobOverrideLoader
    {
        // weaponTemplateId to intensity. Built fresh each Load(); empty when the file is missing or empty.
        static Dictionary<string, float> _map = new Dictionary<string, float>(StringComparer.Ordinal);
        // weaponTemplateId to idle supplement transform (the "supp:" lines). Independent of the bob map above; both
        // live in the same file.
        static Dictionary<string, SupplementOffset> _suppMap =
            new Dictionary<string, SupplementOffset>(StringComparer.Ordinal);
        static string _resolvedPath = null;

        internal static int Count => _map.Count;
        internal static int SupplementCount => _suppMap.Count;
        internal static string ResolvedPath => _resolvedPath ?? "(not loaded)";

        // O(1) lookup. True + intensity if the weapon has an override.
        internal static bool TryGetIntensity(string templateId, out float intensity)
        {
            if (templateId == null || templateId.Length == 0)
            {
                intensity = 0f;
                return false;
            }
            return _map.TryGetValue(templateId, out intensity);
        }

        // O(1) lookup. True + supplement if the weapon has an idle supplement.
        internal static bool TryGetSupplement(string templateId, out SupplementOffset supp)
        {
            if (templateId == null || templateId.Length == 0)
            {
                supp = default;
                return false;
            }
            return _suppMap.TryGetValue(templateId, out supp);
        }

        internal static void Load()
        {
            var newMap = new Dictionary<string, float>(StringComparer.Ordinal);
            var newSuppMap = new Dictionary<string, SupplementOffset>(StringComparer.Ordinal);
            string path = ResolvePath();
            _resolvedPath = path;

            try
            {
                if (!File.Exists(path))
                {
                    WriteSeedFile(path);
                    PluginLog.LogInfo($"[VanillaBobOverrides] Created seed file at {path}. Edit to add weapon overrides.");
                    _map = newMap;
                    _suppMap = newSuppMap;
                    return;
                }

                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int lineNum = 0;
                int parsedRules = 0;
                int parsedIds = 0;

                foreach (var raw in lines)
                {
                    lineNum++;
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("#")) continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0 || eq >= line.Length - 1)
                    {
                        PluginLog.LogWarning(
                            $"[VanillaBobOverrides] Line {lineNum}: missing '=' or malformed → skipped: '{line}'");
                        continue;
                    }

                    string idsPart = line.Substring(0, eq).Trim();
                    string valuePart = line.Substring(eq + 1).Trim();

                    string[] ids = idsPart.Split(',');

                    // Supplement line: "id = supp: pitch,yaw,roll,sideways,updown,fwdback".
                    if (valuePart.StartsWith("supp:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryParseSupplement(valuePart.Substring(5), out SupplementOffset supp))
                        {
                            PluginLog.LogWarning(
                                $"[VanillaBobOverrides] Line {lineNum}: malformed supplement (need 6 numbers, angles within ±{OverrideGrid.AngleMax}, positions within ±{OverrideGrid.PositionMax.ToString(CultureInfo.InvariantCulture)}) → skipped: '{valuePart}'");
                            continue;
                        }
                        foreach (var rawId in ids)
                        {
                            string id = rawId.Trim();
                            if (id.Length == 0) continue;
                            newSuppMap[id] = supp; // last definition wins
                        }
                        continue;
                    }

                    if (!float.TryParse(valuePart, NumberStyles.Float, CultureInfo.InvariantCulture, out float intensity))
                    {
                        PluginLog.LogWarning(
                            $"[VanillaBobOverrides] Line {lineNum}: '{valuePart}' is not a number → skipped.");
                        continue;
                    }
                    if (!OverrideGrid.IsBob(intensity))
                    {
                        PluginLog.LogWarning(
                            $"[VanillaBobOverrides] Line {lineNum}: '{valuePart}' is outside 0 to {OverrideGrid.BobMax} → skipped.");
                        continue;
                    }

                    bool addedAny = false;
                    foreach (var rawId in ids)
                    {
                        string id = rawId.Trim();
                        if (id.Length == 0) continue;
                        if (newMap.TryGetValue(id, out float existing) && !Mathf.Approximately(existing, intensity))
                        {
                            PluginLog.LogInfo($"[VanillaBobOverrides] Line {lineNum}: duplicate ID '{id}' (prev={existing}, new={intensity}) → using new value.");
                        }
                        newMap[id] = intensity;
                        parsedIds++;
                        addedAny = true;
                    }
                    if (addedAny) parsedRules++;
                }

                _map = newMap;
                _suppMap = newSuppMap;
                PluginLog.LogInfo($"[VanillaBobOverrides] Loaded {parsedIds} bob IDs across {parsedRules} rules + {newSuppMap.Count} supplement(s) from {path}");
            }
            catch (Exception e)
            {
                PluginLog.LogError($"[VanillaBobOverrides] Load failed: {e.Message} — keeping prior map ({_map.Count} entries).");
            }
        }

        // Result of the last save attempt, shown in the tuner UI: the resolved path, whether it verified, any error.
        // SaveOverride sets the line for the weapon in place (OverrideFile.SetLine), keeps the rest of the file as it
        // is, and updates the in-memory map at once so the next frame uses the new value.
        internal static string LastSaveStatus = "";
        internal static string LastSavePath = "";

        internal static void SaveOverride(string templateId, float intensity)
        {
            if (string.IsNullOrEmpty(templateId))
            {
                LastSaveStatus = "ERROR: empty weapon ID";
                PluginLog.LogInfo("[VanillaBobOverrides] SaveOverride called with empty ID — ignored.");
                return;
            }

            intensity = OverrideGrid.Bob(intensity);
            _map[templateId] = intensity;
            string path = ResolvePath();
            LastSavePath = path;

            try
            {
                string value = intensity.ToString("F2", CultureInfo.InvariantCulture);
                string verifyResult = WriteLine(path, templateId, value, false);

                LastSaveStatus = verifyResult;
                PluginLog.LogInfo($"[VanillaBobOverrides] Saved {templateId} = {intensity:F2} → {path}  ({verifyResult})");
            }
            catch (Exception e)
            {
                LastSaveStatus = $"ERROR: {e.Message}";
                PluginLog.LogError($"[VanillaBobOverrides] SaveOverride to {path} failed: {e.Message}");
            }
        }

        static bool TryParseSupplement(string csv, out SupplementOffset supp)
        {
            supp = default;
            string[] parts = csv.Split(',');
            if (parts.Length != 6) return false;
            var f = new float[6];
            for (int i = 0; i < 6; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]))
                    return false;
                if (!(i < 3 ? OverrideGrid.IsAngle(f[i]) : OverrideGrid.IsPosition(f[i]))) return false;
            }
            supp = new SupplementOffset
            {
                Pitch = f[0], Yaw = f[1], Roll = f[2],
                Sideways = f[3], UpDown = f[4], FwdBack = f[5],
            };
            return true;
        }

        // Puts a supplement on the override grid (angles 0.5 deg, positions 0.005 m).
        internal static SupplementOffset Snap(SupplementOffset supp)
        {
            return new SupplementOffset
            {
                Pitch = OverrideGrid.Angle(supp.Pitch),
                Yaw = OverrideGrid.Angle(supp.Yaw),
                Roll = OverrideGrid.Angle(supp.Roll),
                Sideways = OverrideGrid.Position(supp.Sideways),
                UpDown = OverrideGrid.Position(supp.UpDown),
                FwdBack = OverrideGrid.Position(supp.FwdBack),
            };
        }

        // Persist an idle supplement for one weapon to disk and the in-memory map. Sets the line in place,
        // mirroring SaveOverride.
        internal static void SaveSupplement(string templateId, SupplementOffset supp)
        {
            if (string.IsNullOrEmpty(templateId))
            {
                LastSaveStatus = "ERROR: empty weapon ID";
                return;
            }

            supp = Snap(supp);
            _suppMap[templateId] = supp;
            string path = ResolvePath();
            LastSavePath = path;

            try
            {
                var c = CultureInfo.InvariantCulture;
                string line = string.Format(c, "{0} = supp: {1:F2}, {2:F2}, {3:F2}, {4:F3}, {5:F3}, {6:F3}",
                    templateId, supp.Pitch, supp.Yaw, supp.Roll, supp.Sideways, supp.UpDown, supp.FwdBack);
                string verify = WriteLine(path, templateId, line.Substring(templateId.Length + 3), true);

                LastSaveStatus = verify;
                PluginLog.LogInfo($"[VanillaBobOverrides] Saved supplement {templateId} → {path}  ({verify})");
            }
            catch (Exception e)
            {
                LastSaveStatus = $"ERROR: {e.Message}";
                PluginLog.LogError($"[VanillaBobOverrides] SaveSupplement to {path} failed: {e.Message}");
            }
        }

        static string ResolvePath()
        {
            // Resolve relative to the DLL's own location so the override file lives next to the DLL wherever the
            // plugin folder is installed. Fall back to the Application.dataPath-derived BepInEx/plugins/Aero.FPTweak/
            // if the assembly location is unavailable.
            string dllDir = null;
            try
            {
                dllDir = Path.GetDirectoryName(typeof(VanillaBobOverrideLoader).Assembly.Location);
            }
            catch (Exception e) { PluginLog.LogWarning("[VanillaBobOverrides] plugin folder not readable (" + e.GetType().Name + "): using the fallback path"); }

            if (string.IsNullOrEmpty(dllDir))
            {
                string gameRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                dllDir = Path.Combine(gameRoot, "BepInEx", "plugins", "Aero.FPTweak");
            }
            return Path.Combine(dllDir, "Aero.FPTweak.Overrides.txt");
        }

        // Sets "id = value" in the override file (OverrideFile.SetLine) and returns the save status text. The new text
        // goes to a temporary file beside the original and replaces it, so an interrupted save cannot leave a
        // half-written file. Throws on failure after removing the temporary file.
        static string WriteLine(string path, string id, string value, bool viewmodel)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (!File.Exists(path)) WriteSeedFile(path);

            string text = OverrideFile.SetLine(File.ReadAllText(path, Encoding.UTF8), id, value, viewmodel);
            string temp = path + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true)))
                {
                    writer.Write(text);
                    writer.Flush();
                    stream.Flush(true);
                }
                File.Replace(temp, path, null);
            }
            finally
            {
                // A completed save has already moved the file, so this only removes the rest of a failed one.
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception e) { PluginLog.LogWarning("[VanillaBobOverrides] temporary file not removed (" + e.GetType().Name + "): " + temp); }
            }

            try
            {
                return File.ReadAllText(path, Encoding.UTF8) == text
                    ? "OK (verified on disk)"
                    : "WROTE but verify-read missing the line — disk may be read-only / synced over";
            }
            catch (Exception ve) { return $"verify-read failed: {ve.Message}"; }
        }

        static void WriteSeedFile(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sb = new StringBuilder(1024);
                sb.AppendLine("# Aero.FPTweak: camera bob per weapon");
                sb.AppendLine("#");
                sb.AppendLine("# Each non-comment line assigns an intensity to one or more weapon template IDs.");
                sb.AppendLine("# Syntax:  id1, id2, id3 = intensity");
                sb.AppendLine("#");
                sb.AppendLine("# - Lines starting with '#' are comments. Blank lines are ignored.");
                sb.AppendLine("# - Whitespace around IDs and the '=' is tolerated.");
                sb.AppendLine("# - If the same ID appears in multiple lines, the LAST definition wins.");
                sb.AppendLine("# - IDs are 24-char hex template IDs from the SPT item database.");
                sb.AppendLine("# - Intensity: 0 = no bob, 1 = the game's own, higher = stronger.");
                sb.AppendLine("# - Weapons not listed here use the setting 'Weapon animation camera bob strength'.");
                sb.AppendLine("# - F4 reloads this file during play.");
                sb.AppendLine("#");
                sb.AppendLine("# IDLE SUPPLEMENT lines (separate feature; added by the tuner (F2)):");
                sb.AppendLine("#   id = supp: pitch, yaw, roll, sideways, updown, fwdback");
                sb.AppendLine("#   Adds an extra viewmodel transform on top of the idle pose for that");
                sb.AppendLine("#   weapon (rotation in degrees, position in meters). Independent of the bob value.");
                sb.AppendLine("#   Example:  5e848cc2988a8701445df1e8 = supp: -3, 0, 0, 0.02, -0.01, 0");
                sb.AppendLine("#");
                sb.AppendLine("# Examples (uncomment and replace IDs with real template IDs from the SPT item database):");
                sb.AppendLine("#");
                sb.AppendLine("# # Pump shotguns: more bob");
                sb.AppendLine("# 5e848cc2988a8701445df1e8, 54491c4f4bdc2db1078b4568 = 8");
                sb.AppendLine("#");
                sb.AppendLine("# # Specific AK variants: more bob");
                sb.AppendLine("# 5beed0f50db834001c062b12 = 4");
                sb.AppendLine("#");
                sb.AppendLine("# # Pistols: less bob");
                sb.AppendLine("# 602a9740e4b2d9eebf6a4d5e = 2");
                sb.AppendLine();
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception e)
            {
                PluginLog.LogError($"[VanillaBobOverrides] Failed to create seed file at {path}: {e.Message}");
            }
        }
    }
}
