using System;
using System.Collections.Generic;
using SPT.Reflection.Patching;

namespace Aero.FPTweak.Motion
{
    // Registers patches by feature group. If one patch of a group fails to enable, the group's patches are rolled
    // back and only that feature is off; a group whose required group is off is turned off too.
    internal static class PatchRegistration
    {
        internal static readonly string[] NoRequirements = new string[0];

        sealed class Group
        {
            public string Name;
            public string[] Requires;
            public ModulePatch[] Members;
            public bool On;
        }

        // The requirement list for Register, written without braces.
        internal static string[] Requires(params string[] groups) => groups;

        static readonly List<Group> Groups = new List<Group>();

        internal static bool Register(string name, string[] requires, params ModulePatch[] patches)
        {
            var group = new Group { Name = name, Requires = requires ?? NoRequirements, Members = patches ?? new ModulePatch[0], On = true };
            Groups.RemoveAll(g => g.Name == name);
            Groups.Add(group);

            for (int k = 0; k < group.Members.Length; k++)
            {
                var member = group.Members[k];
                if (member == null) continue;
                try
                {
                    member.Enable();
                }
                catch (Exception e)
                {
                    group.On = false;
                    string line = "[Patches] " + name + " is off: " + member.GetType().Name + " failed: " + e.Message;
                    line += Rollback(group, k);
                    PluginLog.LogError(line);
                    return false;
                }
            }
            return true;
        }

        internal static void Settle()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var group in Groups)
                {
                    if (!group.On) continue;
                    string missing = null;
                    foreach (var req in group.Requires)
                    {
                        if (!IsOn(req)) { missing = req; break; }
                    }
                    if (missing == null) continue;

                    group.On = false;
                    changed = true;
                    string line = "[Patches] " + group.Name + " is off: requires " + missing + ", which is off";
                    line += Rollback(group, group.Members.Length - 1);
                    PluginLog.LogError(line);
                }
            }
        }

        internal static bool IsOn(string name)
        {
            foreach (var group in Groups)
                if (group.Name == name) return group.On;
            return false;
        }

        internal static void Clear() => Groups.Clear();

        // Disables members 0..last, each in its own try; returns the text to append for failed rollbacks.
        static string Rollback(Group group, int last)
        {
            string text = "";
            for (int i = 0; i <= last && i < group.Members.Length; i++)
            {
                var member = group.Members[i];
                if (member == null) continue;
                try
                {
                    member.Disable();
                }
                catch (Exception e)
                {
                    text += "; rollback of " + member.GetType().Name + " failed, its patches may remain: " + e.Message;
                }
            }
            return text;
        }
    }
}
