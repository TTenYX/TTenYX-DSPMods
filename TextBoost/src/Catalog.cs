using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace TextBoost
{
    // One catalogued control: a section/key plus every hierarchy suffix the game uses for it.
    internal sealed class Control
    {
        internal readonly string Section, Key;
        internal Control(string section, string key) { Section = section; Key = key; }
        internal string Id => Section + "/" + Key;
    }

    internal static class Paths
    {
        internal static string Segment(string name)
        {
            const string clone = "(Clone)";
            while (name.EndsWith(clone, StringComparison.Ordinal)) name = name.Substring(0, name.Length - clone.Length);
            return name.IndexOfAny(Escapes) < 0 ? name : name.Replace("%", "%25").Replace("/", "%2F").Replace("\t", "%09").Replace("\r", "%0D").Replace("\n", "%0A");
        }
        private static readonly char[] Escapes = { '%', '/', '\t', '\r', '\n' };
        internal static string Validate(string path, bool absolute)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 4096 || (path[0] == '/') != absolute) throw new FormatException("Expected " + (absolute ? "full" : "suffix") + " hierarchy path: " + path);
            var names = (absolute ? path.Substring(1) : path).Split('/');
            if (names.Length < 2 || names.Length > 128) throw new FormatException("Expected at least owner and control: " + path);
            for (int i = 0; i < names.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(names[i]) || names[i] == "." || names[i] == ".." || names[i].IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0) throw new FormatException("Invalid hierarchy path: " + path);
                while (names[i].EndsWith("(Clone)", StringComparison.Ordinal)) names[i] = names[i].Substring(0, names[i].Length - 7);
                if (names[i].Length == 0) throw new FormatException("Empty object name: " + path);
            }
            return (absolute ? "/" : "") + string.Join("/", names);
        }
    }

    // Suffix trie over the shipped path table. A control is identified by the longest catalogued suffix
    // of the live hierarchy, which survives clones, pooling and window renames.
    internal sealed class Catalog
    {
        internal readonly SortedSet<string> Sections = new SortedSet<string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, Control> Suffixes = new Dictionary<string, Control>(StringComparer.Ordinal);
        internal string BaselineVersion { get; private set; } = "";
        private sealed class Node { internal readonly Dictionary<string, Node> Next = new Dictionary<string, Node>(StringComparer.Ordinal); internal Control Hit; }
        private readonly Node root = new Node();
        internal static Catalog Read(TextReader reader)
        {
            var c = new Catalog(); string line; int n = 0;
            while ((line = reader.ReadLine()) != null)
            {
                n++;
                if (line.Length == 0) continue;
                if (line[0] == '#')
                {
                    if (c.BaselineVersion.Length == 0) c.BaselineVersion = VersionToken(line);
                    continue;
                }
                var p = line.Split('\t');
                if (p.Length != 6 || !IdPart(p[0]) || !IdPart(p[1]) || string.IsNullOrWhiteSpace(p[2]) || string.IsNullOrWhiteSpace(p[3])
                    || !int.TryParse(p[4], NumberStyles.None, CultureInfo.InvariantCulture, out int size) || size < 0 || size > 300)
                    throw new FormatException("Invalid control row " + n);
                string path = Paths.Validate(p[5], false);
                if (c.Suffixes.ContainsKey(path)) throw new FormatException("Duplicate path: " + path);
                var control = new Control(p[0], p[1]);
                var names = path.Split('/');
                var node = c.root;
                for (int i = names.Length - 1; i >= 0; i--) { if (!node.Next.TryGetValue(names[i], out var child)) node.Next.Add(names[i], child = new Node()); node = child; }
                if (node.Hit != null) throw new FormatException("Ambiguous path: " + path);
                node.Hit = control;
                c.Suffixes.Add(path, control);
                c.Sections.Add(p[0]);
            }
            if (c.Suffixes.Count == 0) throw new FormatException("Empty control catalog");
            return c;
        }

        // The shipped header carries the game build the hierarchy paths were captured on.
        private static string VersionToken(string line)
        {
            foreach (var token in line.Split(new[] { ' ', '\t', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int dots = 0;
                bool digits = true;
                foreach (var ch in token)
                {
                    if (ch == '.') dots++;
                    else if (ch < '0' || ch > '9') { digits = false; break; }
                }
                if (digits && dots >= 3) return token;
            }
            return "";
        }
        private static bool IdPart(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (var ch in s) if (!(ch >= 'A' && ch <= 'Z' || ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '.' || ch == '_' || ch == '-')) return false;
            return true;
        }
        internal Control Match(string full)
        {
            var node = root; Control best = null; var names = full.Split('/');
            for (int i = names.Length - 1; i >= 0 && names[i].Length != 0; i--)
            { if (!node.Next.TryGetValue(names[i], out var next)) break; node = next; if (node.Hit != null) best = node.Hit; }
            return best;
        }
    }
}
