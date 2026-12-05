using Microsoft.CodeAnalysis.Text;

namespace RoslynMcp.Core.Editing;

/// <summary>Turns character-level text changes into compact whole-line before/after pairs.</summary>
internal static class LineChangeBuilder
{
    public static IReadOnlyList<LineChange> Build(SourceText before, IReadOnlyList<TextChange> changes)
    {
        var ranges = new List<(int Start, int End, List<TextChange> Changes)>();
        foreach (var change in changes.OrderBy(c => c.Span.Start))
        {
            var start = before.Lines.GetLineFromPosition(change.Span.Start).LineNumber;
            var end = before.Lines.GetLineFromPosition(change.Span.End).LineNumber;
            if (ranges.Count > 0 && start <= ranges[^1].End)
            {
                var last = ranges[^1];
                last.Changes.Add(change);
                ranges[^1] = (last.Start, Math.Max(last.End, end), last.Changes);
            }
            else
            {
                ranges.Add((start, end, [change]));
            }
        }

        return ranges.Select(r =>
        {
            var span = TextSpan.FromBounds(before.Lines[r.Start].Start, before.Lines[r.End].End);
            var oldText = before.GetSubText(span);
            var shifted = r.Changes.Select(c => new TextChange(new TextSpan(c.Span.Start - span.Start, c.Span.Length), c.NewText ?? string.Empty));
            return new LineChange(r.Start + 1, r.End + 1, oldText.ToString(), oldText.WithChanges(shifted).ToString());
        }).ToArray();
    }
}
