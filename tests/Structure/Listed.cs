using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

/// <summary>One line of a list: the reason it stands under, its name, the number behind it (1 without one) and what's said beside it.</summary>
internal sealed record Entry(string Reason, string Name, int Most, string Why);

/// <summary>The lists of what may stay as it is (shape.txt, solvers.txt): a reason, ending in ":", and under it, further in, one name a line, with a
/// number where there's something to count, and "# why" beside one that came later.</summary>
internal static class Listed {
    private static readonly Regex Line = new(@"^\s+(?<name>\S+)(\s+(?<most>\d+))?\s*(#\s*(?<why>.*))?$");

    public static List<Entry> Read(IEnumerable<string> lines, List<(string What, bool Ok, object? Saw)> wrong) {
        var all = new List<Entry>();
        string? reason = null;
        foreach(var line in lines.Select(l => l.TrimEnd())) {
            if(line.Trim() is "" or ['#', ..]) continue;
            if(!char.IsWhiteSpace(line[0])) {
                reason = line.EndsWith(':') && line.Length > 10 ? line[..^1] : null;
                if(reason == null) wrong.Add(("a reason ends in \":\", and what it's for stands under it, further in", false, line));
            }
            else if(Of(reason ?? "", line) is not { } entry) wrong.Add(("not a line of a list: write \"  Name 12  # why\", the number and the why only where needed", false, line.Trim()));
            else if(reason == null) wrong.Add(("listed under no reason: put it under the one it's for", false, entry.Name));
            else if(all.Any(e => e.Name == entry.Name && e.Reason == reason)) wrong.Add(("listed twice: take one of them off", false, entry.Name));
            else all.Add(entry);
        }
        return all;
    }

    public static Entry? Of(string reason, string line) => Line.Match(line) is { Success: true } m && !m.Groups["name"].Value.StartsWith('#')
        ? new(reason, m.Groups["name"].Value, m.Groups["most"].Success ? int.Parse(m.Groups["most"].Value) : 1, m.Groups["why"].Value.Trim()) : null;

    /// <summary>The list with each entry as it's now: a smaller number, or none (0): the line goes. All other lines stay as they are.</summary>
    public static List<string> Lowered(IEnumerable<string> lines, System.Func<Entry, int> now) {
        var left = new List<string>();
        var reason = "";
        foreach(var line in lines) {
            if(line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#') reason = line.TrimEnd().TrimEnd(':');
            if(line.Length == 0 || !char.IsWhiteSpace(line[0]) || Of(reason, line) is not { } entry || now(entry) is var most && most >= entry.Most) left.Add(line);
            else if(most > 0) left.Add($"  {entry.Name}{(most > 1 ? $" {most}" : "")}{(entry.Why.Length > 0 ? $"  # {entry.Why}" : "")}");
        }
        return left;
    }
}
