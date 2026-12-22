using System.Text.Json;
using QaemExam.Domain.Models;

namespace QaemExam.Domain.Services;

/// <summary>
/// In-memory undo/redo history for the complete exam document.
/// Snapshots are deep copies, so later mutations cannot alter earlier history states.
/// </summary>
public sealed class ExamDocumentHistory
{
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private readonly int _capacity;
    private readonly TimeSpan _coalesceWindow;
    private string? _currentSnapshot;
    private DateTimeOffset? _lastCaptureUtc;

    public ExamDocumentHistory(int capacity = 100, TimeSpan? coalesceWindow = null)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        _capacity = capacity;
        _coalesceWindow = coalesceWindow ?? TimeSpan.FromMilliseconds(750);
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    public void Reset(ExamDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _undo.Clear();
        _redo.Clear();
        _currentSnapshot = Serialize(document);
        _lastCaptureUtc = null;
    }

    /// <summary>
    /// Records a newly edited document state. Changes within the coalescing window form
    /// one undo operation, which keeps typing from filling the history with one entry per key.
    /// </summary>
    public bool Capture(ExamDocument document, DateTimeOffset? capturedAt = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var nextSnapshot = Serialize(document);

        if (_currentSnapshot is null)
        {
            _currentSnapshot = nextSnapshot;
            return false;
        }

        if (string.Equals(_currentSnapshot, nextSnapshot, StringComparison.Ordinal))
            return false;

        var now = capturedAt ?? DateTimeOffset.UtcNow;
        var isCoalesced = _lastCaptureUtc.HasValue
            && now >= _lastCaptureUtc.Value
            && now - _lastCaptureUtc.Value <= _coalesceWindow;

        if (!isCoalesced)
            PushBounded(_undo, _currentSnapshot);

        _currentSnapshot = nextSnapshot;
        _lastCaptureUtc = now;
        _redo.Clear();
        return true;
    }

    public ExamDocument? Undo(ExamDocument currentDocument)
    {
        ArgumentNullException.ThrowIfNull(currentDocument);
        if (_undo.Count == 0)
            return null;

        PushBounded(_redo, Serialize(currentDocument));
        var snapshot = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _currentSnapshot = snapshot;
        _lastCaptureUtc = null;
        return Deserialize(snapshot);
    }

    public ExamDocument? Redo(ExamDocument currentDocument)
    {
        ArgumentNullException.ThrowIfNull(currentDocument);
        if (_redo.Count == 0)
            return null;

        PushBounded(_undo, Serialize(currentDocument));
        var snapshot = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _currentSnapshot = snapshot;
        _lastCaptureUtc = null;
        return Deserialize(snapshot);
    }

    private void PushBounded(List<string> stack, string snapshot)
    {
        stack.Add(snapshot);
        if (stack.Count > _capacity)
            stack.RemoveAt(0);
    }

    private static string Serialize(ExamDocument document) => JsonSerializer.Serialize(document);

    private static ExamDocument Deserialize(string snapshot) =>
        JsonSerializer.Deserialize<ExamDocument>(snapshot)
        ?? throw new InvalidDataException("Unable to restore the exam document history snapshot.");
}
