using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Guides;

public enum GuideMode
{
    [System.ComponentModel.Description("How-to")] HowTo,
    [System.ComponentModel.Description("Test evidence")] TestEvidence,
}

public enum StepStatus { NotRun, Pass, Fail, Blocked }

public enum ClickAction { None, Click, RightClick, DoubleClick }

public enum TargetKind { Unknown, Button, Link, Field, CheckBox, RadioButton, List, ListItem, MenuItem, Tab, TreeItem, Text }

/// <summary>What was under the pointer when a step was captured. Never logged.</summary>
public sealed class ClickTarget
{
    public ClickAction Action { get; set; }
    public TargetKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string WindowTitle { get; set; } = "";
    public string AppName { get; set; } = "";
}

/// <summary>One step of a guide. The image and its annotations live outside the model (see
/// <see cref="IStepContent"/>) so a long guide keeps only PNG bytes, keyed by <see cref="Id"/>.
/// Titles and descriptions mark bold text with <c>**...**</c> (see <see cref="StepText.Runs"/>).</summary>
public sealed class GuideStep
{
    public string Id { get; set; } = NewId();
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTime Time { get; set; }

    /// <summary>A text-only step with no image. Notes are not numbered.</summary>
    public bool IsNote { get; set; }

    /// <summary>Size of the step image in pixels (0 for a note).</summary>
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }

    /// <summary>Where the click happened, in image pixels, when it was inside the image.</summary>
    public PointI? Click { get; set; }

    public string Expected { get; set; } = "";
    public string Actual { get; set; } = "";
    public string Comment { get; set; } = "";
    public StepStatus Status { get; set; }

    public GuideStep Clone() => (GuideStep)MemberwiseClone();

    /// <summary>A short random id; unique enough within one guide and stable across save and load.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 12);
}

public sealed class Guide
{
    public string Title { get; set; } = "";
    public GuideMode Mode { get; set; }
    public DateTime Created { get; set; }
    public string Tester { get; set; } = "";
    public string Environment { get; set; } = "";
    public string TestCase { get; set; } = "";

    /// <summary>Guide-level terms that are always hidden (the global list lives in settings).</summary>
    public List<string> AlwaysHide { get; set; } = new List<string>();

    public List<GuideStep> Steps { get; set; } = new List<GuideStep>();

    public GuideStep? Find(string id)
    {
        foreach (var s in Steps) if (s.Id == id) return s;
        return null;
    }

    public int IndexOf(string id)
    {
        for (int i = 0; i < Steps.Count; i++) if (Steps[i].Id == id) return i;
        return -1;
    }

    /// <summary>The step's number as shown to the user: 1, 2, 3 ... over the steps that are not
    /// notes. 0 for a note or a step that is not in the guide.</summary>
    public int NumberOf(GuideStep step)
    {
        int n = 0;
        foreach (var s in Steps)
        {
            if (!s.IsNote) n++;
            if (ReferenceEquals(s, step)) return s.IsNote ? 0 : n;
        }
        return 0;
    }

    /// <summary>The number the next captured step gets.</summary>
    public int NextNumber
    {
        get
        {
            int n = 1;
            foreach (var s in Steps) if (!s.IsNote) n++;
            return n;
        }
    }

    /// <summary>A copy of the guide-level fields (not the steps); used by undo.</summary>
    internal Guide CloneHeader() => new Guide
    {
        Title = Title,
        Mode = Mode,
        Created = Created,
        Tester = Tester,
        Environment = Environment,
        TestCase = TestCase,
        AlwaysHide = new List<string>(AlwaysHide),
    };

    internal void CopyHeaderFrom(Guide other)
    {
        Title = other.Title;
        Mode = other.Mode;
        Created = other.Created;
        Tester = other.Tester;
        Environment = other.Environment;
        TestCase = other.TestCase;
        AlwaysHide = new List<string>(other.AlwaysHide);
    }
}

/// <summary>The stored image and annotations of each step, by step id. Notes have neither.</summary>
public interface IStepContent
{
    /// <summary>The step image as PNG, or null when there is none.</summary>
    byte[]? GetPng(string stepId);

    /// <summary>The <see cref="Annotations.AnnotationSerializer"/> JSON, or null when there is none.</summary>
    string? GetAnnotationsJson(string stepId);
}

/// <summary>Step images with every annotation (and redaction) burned in, for export.</summary>
public interface IStepImages
{
    /// <summary>The flattened PNG, or null when the step has no image.</summary>
    byte[]? GetFlattenedPng(string stepId);
}

/// <summary>A simple in-memory <see cref="IStepContent"/>, as returned by <see cref="GuidePackage.Load"/>.</summary>
public sealed class MemoryStepContent : IStepContent
{
    private readonly Dictionary<string, byte[]> _png = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _json = new Dictionary<string, string>(StringComparer.Ordinal);

    public void SetPng(string stepId, byte[]? png)
    {
        if (png == null) _png.Remove(stepId);
        else _png[stepId] = png;
    }

    public void SetAnnotationsJson(string stepId, string? json)
    {
        if (json == null) _json.Remove(stepId);
        else _json[stepId] = json;
    }

    public byte[]? GetPng(string stepId) => _png.TryGetValue(stepId, out var b) ? b : null;

    public string? GetAnnotationsJson(string stepId) => _json.TryGetValue(stepId, out var j) ? j : null;
}
