namespace Mandarine.App.Views;

/// <summary>Undo and redo by snapshots: call <see cref="Remember"/> with the state just before a change.</summary>
internal sealed class UndoHistory<T>
{
    private readonly Stack<T> _undo = new();
    private readonly Stack<T> _redo = new();

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public void Remember(T before)
    {
        _undo.Push(before);
        _redo.Clear();
    }

    /// <summary>The state to go back to (and keeps <paramref name="current"/> for redo), or false when there is nothing to undo.</summary>
    public bool TryUndo(T current, out T previous)
    {
        previous = default!;
        if (_undo.Count == 0)
        {
            return false;
        }

        _redo.Push(current);
        previous = _undo.Pop();
        return true;
    }

    public bool TryRedo(T current, out T next)
    {
        next = default!;
        if (_redo.Count == 0)
        {
            return false;
        }

        _undo.Push(current);
        next = _redo.Pop();
        return true;
    }
}
