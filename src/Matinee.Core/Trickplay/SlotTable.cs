namespace Matinee.Core.Trickplay;

/// <summary>
/// Which preview slot to make next. In order: the slot under the pointer, then its neighbours (only the newest hover
/// counts); the background fill in halving order; then one retry of each slot that failed. A slot is made once:
/// ready, in flight and failed-for-good slots are never handed out again. Thread-safe.
/// </summary>
public sealed class SlotTable
{
    private enum State : byte { Missing, InFlight, Ready, FailedOnce, FailedForGood }

    private readonly Lock _gate = new();
    private readonly State[] _states;
    private readonly IReadOnlyList<int> _fillOrder;
    private readonly List<int> _hover = [];
    private readonly Func<int, int, bool>? _neighbour;
    private int _fillCursor;
    private int _ready, _failedForGood;

    /// <param name="neighbour">Whether a hover on the first slot also queues the second, one of its neighbours (the
    /// server's tiles: only one on the same sheet, so a hover at a sheet's edge doesn't fetch and decode the next
    /// sheet); null queues both neighbours.</param>
    public SlotTable(PreviewSlots slots, Func<int, int, bool>? neighbour = null)
    {
        _states = new State[slots.Count];
        _fillOrder = slots.FillOrder();
        _neighbour = neighbour;
    }

    /// <summary>Slots without a thumbnail yet.</summary>
    public int MissingCount
    {
        get { lock (_gate) return _states.Length - _ready; }
    }

    /// <summary>Nothing is left to make: every slot is ready or has failed for good.</summary>
    public bool IsFinished
    {
        get { lock (_gate) return _ready + _failedForGood == _states.Length; }
    }

    /// <summary>A thumbnail that already exists (loaded from disk).</summary>
    public void MarkReady(int index)
    {
        lock (_gate) SetReady(index);
    }

    public bool IsReady(int index)
    {
        lock (_gate) return InRange(index) && _states[index] == State.Ready;
    }

    public bool IsFailedForGood(int index)
    {
        lock (_gate) return InRange(index) && _states[index] == State.FailedForGood;
    }

    /// <summary>The pointer is over <paramref name="index"/> (null: it left the bar). Replaces the previous hover's
    /// queue; a grab already in flight is unaffected.</summary>
    public void SetHover(int? index)
    {
        lock (_gate)
        {
            _hover.Clear();
            if (index is not { } at) return;
            foreach (var slot in new[] { at, at - 1, at + 1 })
                if (InRange(slot) && _states[slot] is State.Missing or State.FailedOnce
                    && (slot == at || _neighbour?.Invoke(at, slot) != false))
                    _hover.Add(slot);
        }
    }

    /// <summary>The next slot to make (now in flight), or null when there's nothing the gates allow.</summary>
    public int? Next(bool canFill, bool canHover)
    {
        lock (_gate)
        {
            if (canHover)
                while (_hover.Count > 0)
                {
                    var slot = _hover[0];
                    _hover.RemoveAt(0);
                    if (_states[slot] is State.Missing or State.FailedOnce) return Take(slot);
                }
            if (!canFill) return null;
            while (_fillCursor < _fillOrder.Count)
            {
                var slot = _fillOrder[_fillCursor++];
                if (_states[slot] == State.Missing) return Take(slot);
            }
            foreach (var slot in _fillOrder)
                if (_states[slot] == State.FailedOnce) return Take(slot);
            return null;
        }
    }

    /// <summary>A grab handed out by <see cref="Next"/> ended. A slot that fails twice stays empty.</summary>
    public void Completed(int index, bool succeeded)
    {
        lock (_gate)
        {
            if (!InRange(index)) return;
            if (succeeded) SetReady(index);
            else if (_failedBefore.Add(index)) _states[index] = State.FailedOnce;
            else
            {
                _states[index] = State.FailedForGood;
                _failedForGood++;
            }
        }
    }

    private readonly HashSet<int> _failedBefore = [];

    private int Take(int slot)
    {
        _states[slot] = State.InFlight;
        return slot;
    }

    private void SetReady(int index)
    {
        if (!InRange(index) || _states[index] == State.Ready) return;
        _states[index] = State.Ready;
        _ready++;
    }

    private bool InRange(int index) => index >= 0 && index < _states.Length;
}
