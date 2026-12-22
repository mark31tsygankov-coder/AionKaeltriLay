namespace AionKaeltri.Core;

/// <summary>Минимальная правка INI с сохранением остального содержимого и оформления.</summary>
public static class IniPatcher
{
    public static bool Apply(string path, Dictionary<string, Dictionary<string, string>> changes)
    {
        if (changes.Count == 0 || !File.Exists(path)) return false;
        var raw = File.ReadAllText(path);
        var nl = raw.Contains("\r\n") ? "\r\n" : "\n";
        var lines = raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
        var changed = false;

        foreach (var (section, kv) in changes)
        {
            var sIdx = lines.FindIndex(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase));
            if (sIdx < 0)
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add($"[{section}]");
                sIdx = lines.Count - 1;
                changed = true;
            }
            var end = lines.FindIndex(sIdx + 1, l => l.TrimStart().StartsWith("["));
            if (end < 0) end = lines.Count;
            foreach (var (key, val) in kv)
            {
                var idx = -1;
                for (var i = sIdx + 1; i < end; i++)
                {
                    var t = lines[i].Trim();
                    var eq = t.IndexOf('=');
                    if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                }
                if (idx >= 0)
                {
                    var indent = new string(lines[idx].TakeWhile(char.IsWhiteSpace).ToArray());
                    var nw = $"{indent}{key} = {val}";
                    if (lines[idx] != nw) { lines[idx] = nw; changed = true; }
                }
                else
                {
                    var ins = end;
                    while (ins > sIdx + 1 && lines[ins - 1].Trim().Length == 0) ins--;
                    lines.Insert(ins, $"\t{key} = {val}");
                    end++; changed = true;
                }
            }
        }
        if (changed) File.WriteAllText(path, string.Join(nl, lines));
        return changed;
    }
}
