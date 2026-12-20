using System;
using System.Collections.Generic;

namespace Aero.FPTweak.Motion
{
    // Text edit for the override file: one saved value goes beside the lines of its own kind (headbob lines under
    // "# Headbob", viewmodel "supp:" lines under "# Viewmodel position") and the rest of the file stays as it is.
    // No Unity types, so it compiles in the tests.
    internal static class OverrideFile
    {
        const string HeadbobHeading = "# Headbob";
        const string ViewmodelHeading = "# Viewmodel position";

        // Returns the new file text with "id = value" set. A line is viewmodel when its value starts with "supp:".
        public static string SetLine(string text, string id, string value, bool viewmodel)
        {
            string eol = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = new List<string>(text.Split('\n'));
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].EndsWith("\r")) lines[i] = lines[i].Substring(0, lines[i].Length - 1);
            }
            if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);

            string newLine = id + " = " + value;
            int lastOfId = -1, lastOfKind = -1, firstViewmodel = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!TryParse(lines[i], out bool isView, out List<string> ids)) continue;
                if (isView && firstViewmodel < 0) firstViewmodel = i;
                if (isView != viewmodel) continue;
                lastOfKind = i;
                if (ids.Contains(id)) lastOfId = i;
            }

            if (lastOfId >= 0)
            {
                TryParse(lines[lastOfId], out _, out List<string> ids);
                if (ids.Count == 1) lines[lastOfId] = newLine;
                else lines.Insert(lastOfId + 1, newLine);
            }
            else if (lastOfKind >= 0)
            {
                lines.Insert(lastOfKind + 1, newLine);
            }
            else
            {
                int heading = IndexOfHeading(lines, viewmodel ? ViewmodelHeading : HeadbobHeading);
                if (heading >= 0)
                {
                    lines.Insert(heading + 1, newLine);
                }
                else if (viewmodel)
                {
                    AddSection(lines, lines.Count, ViewmodelHeading, newLine, false);
                }
                else
                {
                    int at = IndexOfHeading(lines, ViewmodelHeading);
                    if (at < 0) at = firstViewmodel;
                    if (at < 0) AddSection(lines, lines.Count, HeadbobHeading, newLine, false);
                    else AddSection(lines, at, HeadbobHeading, newLine, true);
                }
            }

            return string.Join(eol, lines) + eol;
        }

        // Inserts a heading and line at "at", with one blank line before the heading unless the line above is blank,
        // and one after the new line when it goes in front of existing text.
        static void AddSection(List<string> lines, int at, string heading, string line, bool blankAfter)
        {
            var add = new List<string>();
            if (at > 0 && lines[at - 1].Trim().Length > 0) add.Add("");
            add.Add(heading);
            add.Add(line);
            if (blankAfter) add.Add("");
            lines.InsertRange(at, add);
        }

        static int IndexOfHeading(List<string> lines, string heading)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (string.Equals(lines[i].Trim(), heading, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        // True for an entry line; comments and blank lines are never entries.
        static bool TryParse(string line, out bool viewmodel, out List<string> ids)
        {
            viewmodel = false;
            ids = null;
            string t = line.Trim();
            if (t.Length == 0 || t.StartsWith("#")) return false;
            int eq = t.IndexOf('=');
            if (eq <= 0) return false;
            viewmodel = t.Substring(eq + 1).Trim().StartsWith("supp:", StringComparison.OrdinalIgnoreCase);
            ids = new List<string>();
            foreach (string part in t.Substring(0, eq).Split(','))
            {
                string p = part.Trim();
                if (p.Length > 0) ids.Add(p);
            }
            return true;
        }
    }
}
