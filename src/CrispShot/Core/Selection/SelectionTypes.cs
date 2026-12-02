namespace CrispShot.Core.Selection;

/// <summary>What happens with a selection. Mirrors the shell's SelectionMode without depending on it.</summary>
public enum OverlayMode { Capture, Edit, Text, Record, Scroll }

/// <summary>Where the selection state machine is.</summary>
public enum SelectionPhase
{
    /// <summary>Nothing pressed: the window under the pointer is highlighted.</summary>
    Hover,
    /// <summary>Left button down but not yet moved far enough to count as a drag.</summary>
    Pressed,
    /// <summary>Dragging out a free rectangle.</summary>
    Dragging,
    /// <summary>A selection exists and stays editable (handles, move, nudge) until Enter.</summary>
    Adjusting,
    /// <summary>Committed, cancelled or colour copied: see <see cref="SelectionMachine.Outcome"/>.</summary>
    Done,
}

public enum PointerButton { Left, Right, Middle }

/// <summary>The keys the overlay reacts to, independent of any UI framework.</summary>
public enum OverlayKey { Escape, Enter, Space, Tab, Left, Up, Right, Down, C, E, T, R, S, H }

/// <summary>Part of a selection under the pointer in adjust mode.</summary>
public enum HandleKind { None, Move, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left }

public enum SelectionOutcome { None, Commit, Cancel, CopyColor }
