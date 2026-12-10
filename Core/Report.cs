namespace UweFixes.Core;

/// <summary>Why an edit wasn't applied: its record (or the record an entry points to) isn't loaded; the value is already the fixed one; or something
/// else changed it (another mod, a translation, a UWE update).</summary>
public enum ProblemKind { Missing, AlreadyFixed, Changed, AlreadyThere }

public sealed record Problem(Edit Edit, ProblemKind Kind, string Text);

/// <summary>One fix's result: how many of its edits were applied (a main or Meitou fix: all or none), and the first edit that wasn't.</summary>
public sealed record FixOutcome(Fix Fix, int Applied, Problem? First)
{
    public bool Whole => Applied == Fix.Edits.Count;
}

/// <summary>What the data pass did. <see cref="Last"/> keeps the session's report for the console command.</summary>
public sealed class Report
{
    public static Report? Last { get; set; }

    public List<FixOutcome> Fixes { get; } = [];
    public List<(Fix Fix, Problem Problem)> SkippedLines { get; } = [];
    public int Changes { get; set; }

    public void Add(FixOutcome outcome) => Fixes.Add(outcome);

    IEnumerable<FixOutcome> Of(FixGroup g) => Fixes.Where(f => f.Fix.Group == g);

    /// <summary>"applied 61 of 61 fixes and 725 of 725 text lines, and 5 of 5 Meitou-only fixes".</summary>
    public string Summary
    {
        get
        {
            var main = Of(FixGroup.Main).ToList();
            var text = Of(FixGroup.Text).ToList();
            var meitou = Of(FixGroup.Meitou).ToList();
            return $"applied {main.Count(f => f.Whole)} of {main.Count} fixes, {text.Sum(f => f.Applied)} of {text.Sum(f => f.Fix.Edits.Count)} text lines "
                + $"and {meitou.Count(f => f.Whole)} of {meitou.Count} Meitou-only fixes";
        }
    }

    /// <summary>The summary, then each fix left out with its reason (the first <paramref name="most"/>), then the text lines left out by reason.</summary>
    public IEnumerable<string> Lines(int most = 20)
    {
        yield return Summary;
        var left = Fixes.Where(f => f.Fix.Group != FixGroup.Text && !f.Whole).ToList();
        if (left.Count > 0)
            yield return $"{left.Count} fix(es) left out, because a value they change isn't UWE v32's any more (another mod, a translation or a UWE update changed it):";
        foreach (var f in left.Take(most)) yield return $"  {f.Fix.Id}: {Reason(f.First!)}";
        if (left.Count > most) yield return $"  ... and {left.Count - most} more (console: uwefixes all)";
        foreach (var g in SkippedLines.GroupBy(x => x.Problem.Kind))
            yield return $"{g.Count()} text line(s) left out: {Word(g.Key)}";
        foreach (var (fix, problem) in SkippedLines.Take(most)) yield return $"  {fix.Id}: {problem.Text}";
        if (SkippedLines.Count > most) yield return $"  ... and {SkippedLines.Count - most} more (console: uwefixes all)";
    }

    static string Reason(Problem p) => $"{Word(p.Kind)}: {p.Text}";

    static string Word(ProblemKind k) => k switch
    {
        ProblemKind.AlreadyFixed => "already fixed",
        ProblemKind.Missing => "a record isn't loaded",
        ProblemKind.AlreadyThere => "its new record's id is taken",
        _ => "changed by something else",
    };
}
