using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Aero.FPTweak.Motion
{
    // Start-up maintenance of aero.fptweak.cfg around the binding of every setting. Begin (before the first Bind)
    // turns ConfigFile.SaveOnConfigSet off and records the stored keys, which BepInEx keeps in OrphanedEntries until a
    // Bind takes them. Finish (after the last Bind) copies the file, as it was read, to a time-stamped backup if
    // anything is to change, and writes nothing if the backup fails. It moves a value stored under an old name to the
    // new name unless the new name was also stored, carries values of the numbered and older layouts to the release
    // categories (ConfigRegroup: the new name wins, a fixed setting with another stored value is reported), keeps a number
    // stored under the name of a switch out of the switch's Bind and carries it to the slider, removes stray
    // keys, saves once and restores SaveOnConfigSet, also when start-up threw (FPTweakPlugin calls it from a finally).
    internal static class StrayConfigCleanup
    {
        static Dictionary<ConfigDefinition, string> _storedBeforeBind;
        static bool _saveOnSet = true;
        static bool _begun;
        static int _takenOut;

        static Dictionary<ConfigDefinition, string> Orphans(ConfigFile config) =>
            AccessTools.Property(typeof(ConfigFile), "OrphanedEntries")?.GetValue(config) as Dictionary<ConfigDefinition, string>;

        public static void Begin(ConfigFile config, ManualLogSource log)
        {
            _saveOnSet = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            _begun = true;
            _takenOut = 0;
            var orphans = Orphans(config);
            _storedBeforeBind = orphans != null ? new Dictionary<ConfigDefinition, string>(orphans) : null;
            if (orphans != null)
            {
                // A number stored under the name of a switch is a slider's value; it is taken out so BepInEx does not hand it to the switch.
                foreach (var kv in orphans.ToList())
                {
                    if (!ConfigRegroup.IsSliderUnderSwitchName(kv.Key.Section, kv.Key.Key, kv.Value)) continue;
                    orphans.Remove(kv.Key);
                    _takenOut++;
                }
            }
            if (_storedBeforeBind == null)
                log.LogWarning("[ConfigCleanup] the stored-entry list is not available in this BepInEx version; renames and stray entries are left alone");
        }

        public static void Finish(ConfigFile config, ManualLogSource log)
        {
            if (!_begun) return;
            _begun = false;
            bool write = true;
            try
            {
                var orphans = Orphans(config);
                if (orphans == null || _storedBeforeBind == null) return;

                string folder = Path.GetDirectoryName(config.ConfigFilePath);
                var retired = new[] { ConfigMigration.RetiredFovFile, ConfigMigration.RetiredGestureFile };
                var sources = new Dictionary<(string Section, string Key), string>[2];
                for (int i = 0; i < retired.Length; i++)
                {
                    string source = Path.Combine(folder, retired[i]);
                    sources[i] = new Dictionary<(string Section, string Key), string>();
                    if (!File.Exists(source)) continue;
                    try
                    {
                        sources[i] = ReadIni(File.ReadAllText(source));
                    }
                    catch (Exception e)
                    {
                        write = false;
                        log.LogWarning($"[ConfigCleanup] could not read {retired[i]} ({e.GetType().Name}: {e.Message}); nothing is saved this start-up, so the import is tried again next start");
                        return;
                    }
                }
                ConfigMigration.Applied imported = ConfigRegroup.ImportRetired(sources[0], sources[1], (s, k) => _storedBeforeBind.ContainsKey(new ConfigDefinition(s, k)));
                bool importing = imported.Writes.Count > 0 || imported.Losses.Count > 0;

                if (orphans.Count == 0 && !importing && _takenOut == 0)
                {
                    log.LogInfo("[ConfigCleanup] no renamed or stray entries in the config file");
                    return;
                }

                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var sourceBackups = new string[retired.Length];
                if (importing)
                {
                    for (int i = 0; i < retired.Length; i++)
                    {
                        string source = Path.Combine(folder, retired[i]);
                        if (!File.Exists(source)) continue;
                        sourceBackups[i] = source + ".before-fptweak-import-" + stamp + ".bak";
                        try
                        {
                            File.Copy(source, sourceBackups[i], false);
                        }
                        catch (Exception e)
                        {
                            write = false;
                            log.LogWarning($"[ConfigCleanup] could not back up {retired[i]} ({e.GetType().Name}: {e.Message}); nothing is saved this start-up, so the import is tried again next start");
                            return;
                        }
                    }
                }

                string path = config.ConfigFilePath;
                string backup = path + ".before-cleanup-" + stamp + ".bak";
                if (File.Exists(path))
                {
                    try
                    {
                        File.Copy(path, backup, false);
                    }
                    catch (Exception e)
                    {
                        write = false;
                        log.LogWarning($"[ConfigCleanup] could not back up {path} ({e.GetType().Name}: {e.Message}); the file is left untouched this start-up");
                        return;
                    }
                }

                int migrated = 0, keptCurrent = 0;
                var failed = new List<string>();
                foreach (string[] r in ConfigRenames.Table)
                {
                    var oldDef = new ConfigDefinition(r[0], r[1]);
                    if (!orphans.TryGetValue(oldDef, out string stored)) continue;
                    var newDef = new ConfigDefinition(r[2], r[3]);
                    if (_storedBeforeBind.ContainsKey(newDef))
                    {
                        // Both names were stored: the value under the current name is the newer one.
                        orphans.Remove(oldDef);
                        keptCurrent++;
                        continue;
                    }
                    if (!config.ContainsKey(newDef))
                    {
                        if (ConfigMigration.ReadsKey(r[2], r[3])) continue; // not a rename: the release migration below carries it
                        failed.Add($"[{r[0]}] {r[1]} (no setting [{r[2]}] {r[3]})");
                        continue;
                    }
                    config[newDef].SetSerializedValue(stored);
                    orphans.Remove(oldDef);
                    migrated++;
                }
                if (migrated > 0)
                    log.LogInfo($"[ConfigCleanup] carried {migrated} values over to renamed settings");
                if (keptCurrent > 0)
                    log.LogInfo($"[ConfigCleanup] {keptCurrent} renamed settings were stored under both names; kept the value under the current name and dropped the old copy");
                if (failed.Count > 0)
                    log.LogWarning($"[ConfigCleanup] {failed.Count} renamed settings had no target and were not carried over: {string.Join("; ", failed)}");

                // Release layout: carry stored values over to the release settings (older files through the numbered layout, then
                // to the categories of ConfigRegroup), and say what cannot be carried.
                var snapshot = new Dictionary<(string Section, string Key), string>();
                foreach (var kv in _storedBeforeBind) snapshot[(kv.Key.Section, kv.Key.Key)] = kv.Value;
                ConfigMigration.Applied plan = ConfigRegroup.ApplyPlan(snapshot, (s, k) => config.ContainsKey(new ConfigDefinition(s, k)), ConfigRenames.Table);
                foreach (var w in plan.Writes)
                    config[new ConfigDefinition(w.Key.Section, w.Key.Key)].SetSerializedValue(w.Value);
                if (plan.Writes.Count > 0)
                    log.LogInfo($"[ConfigCleanup] carried {plan.Writes.Count} values over to the release layout");
                foreach (ConfigLoss loss in plan.Losses)
                    log.LogWarning($"[ConfigCleanup] '{loss.OldSection}/{loss.OldKey}' = {loss.Value} was not carried over: {loss.Reason}; the old value is in the backup");

                // Stored values of the retired field of view and gesture settings, once (see
                // ConfigRegroup.ImportRetired).
                foreach (var w in imported.Writes)
                    config[new ConfigDefinition(w.Key.Section, w.Key.Key)].SetSerializedValue(w.Value);
                if (imported.Writes.Count > 0)
                    log.LogInfo($"[ConfigCleanup] carried {imported.Writes.Count} values over from {ConfigMigration.RetiredFovFile} and {ConfigMigration.RetiredGestureFile}");
                foreach (ConfigLoss loss in imported.Losses)
                {
                    int i = sources[0].ContainsKey((loss.OldSection, loss.OldKey)) ? 0 : 1;
                    log.LogWarning($"[ConfigCleanup] '{loss.OldSection}/{loss.OldKey}' = {loss.Value} from {retired[i]} was not carried over: {loss.Reason}; the old value is in {sourceBackups[i]}");
                }

                // Fixed entries are no longer settings: a stored value that differs from the constant is lost; say so
                // once.
                var storedValues = new Dictionary<(string Section, string Key), string>();
                foreach (var kv in orphans) storedValues[(kv.Key.Section, kv.Key.Key)] = kv.Value;
                foreach (ConfigLoss loss in ConfigMigration.FixedLosses(storedValues))
                    log.LogWarning($"[ConfigCleanup] '{loss.OldSection}/{loss.OldKey}' = {loss.Value} is now fixed at {loss.Reason.Substring(loss.Reason.LastIndexOf(' ') + 1)}; the old value is in the backup");

                List<string> removed = orphans.Keys.Select(k => "[" + k.Section + "] " + k.Key).OrderBy(s => s, StringComparer.Ordinal).ToList();
                orphans.Clear();
                if (removed.Count > 0)
                    log.LogInfo($"[ConfigCleanup] removed {removed.Count} stray entries that no current setting reads (backup: {backup}): {string.Join("; ", removed)}");
                else
                    log.LogInfo($"[ConfigCleanup] backup: {backup}");
            }
            catch (Exception e)
            {
                log.LogWarning($"[ConfigCleanup] cleanup failed ({e.GetType().Name}: {e.Message}); stray entries are kept");
            }
            finally
            {
                config.SaveOnConfigSet = _saveOnSet;
                _storedBeforeBind = null;
                if (write)
                {
                    try { config.Save(); }
                    catch (Exception e) { log.LogWarning($"[ConfigCleanup] saving the config failed ({e.GetType().Name}: {e.Message})"); }
                }
            }
        }
            // Section lines and "key = value" lines of a BepInEx settings file; comments and blank lines are skipped.
        static Dictionary<(string Section, string Key), string> ReadIni(string text)
        {
            var result = new Dictionary<(string Section, string Key), string>();
            string section = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (line[0] == '[' && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2); continue; }
                int eq = line.IndexOf('=');
                if (eq > 0 && section != null) result[(section, line.Substring(0, eq).Trim())] = line.Substring(eq + 1).Trim();
            }
            return result;
        }
    }
}
