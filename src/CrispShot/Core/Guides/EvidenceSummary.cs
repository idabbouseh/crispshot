using System;
using System.Collections.Generic;
using System.Globalization;

namespace CrispShot.Core.Guides;

/// <summary>One row of the evidence summary table: step, title, status, time.</summary>
public sealed class EvidenceRow
{
    public EvidenceRow(int number, string title, StepStatus status, DateTime time, string stepId)
    {
        Number = number;
        Title = title;
        Status = status;
        Time = time;
        StepId = stepId;
    }

    public int Number { get; }

    /// <summary>The title without bold markers.</summary>
    public string Title { get; }

    public StepStatus Status { get; }
    public DateTime Time { get; }
    public string StepId { get; }
    public string StatusLabel => EvidenceSummary.Label(Status);
    public string TimeLabel => EvidenceSummary.FormatTime(Time);
}

/// <summary>Counts per status and the summary rows for Test evidence mode. Notes are not test
/// steps, so they are left out.</summary>
public sealed class EvidenceSummary
{
    private readonly int[] _counts = new int[4];

    private EvidenceSummary(List<EvidenceRow> rows)
    {
        Rows = rows;
        foreach (var r in rows) _counts[(int)r.Status]++;
    }

    public IReadOnlyList<EvidenceRow> Rows { get; }
    public int Total => Rows.Count;
    public int NotRun => _counts[(int)StepStatus.NotRun];
    public int Passed => _counts[(int)StepStatus.Pass];
    public int Failed => _counts[(int)StepStatus.Fail];
    public int Blocked => _counts[(int)StepStatus.Blocked];

    public int Count(StepStatus status) => _counts[(int)status];

    /// <summary>"6 steps: 4 passed, 1 failed, 1 blocked, 0 not run".</summary>
    public string Headline =>
        Total.ToString(CultureInfo.InvariantCulture) + (Total == 1 ? " step: " : " steps: ") +
        Passed.ToString(CultureInfo.InvariantCulture) + " passed, " +
        Failed.ToString(CultureInfo.InvariantCulture) + " failed, " +
        Blocked.ToString(CultureInfo.InvariantCulture) + " blocked, " +
        NotRun.ToString(CultureInfo.InvariantCulture) + " not run";

    public static EvidenceSummary From(Guide guide)
    {
        if (guide == null) throw new ArgumentNullException(nameof(guide));
        var rows = new List<EvidenceRow>();
        int n = 0;
        foreach (var s in guide.Steps)
        {
            if (s.IsNote) continue;
            n++;
            rows.Add(new EvidenceRow(n, StepText.Plain(s.Title), s.Status, s.Time, s.Id));
        }
        return new EvidenceSummary(rows);
    }

    public static string Label(StepStatus status) => status switch
    {
        StepStatus.Pass => "Pass",
        StepStatus.Fail => "Fail",
        StepStatus.Blocked => "Blocked",
        _ => "Not run",
    };

    /// <summary>Times in exports are culture-independent so the output is deterministic.</summary>
    public static string FormatTime(DateTime time) => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public static string FormatDate(DateTime time) => time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
