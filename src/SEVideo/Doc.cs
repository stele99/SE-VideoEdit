using SEVideo.Core;

namespace SEVideo;

/// <summary>Geöffnetes Projekt mit Auswahl, Rückgängig-Verlauf und laufenden (ziehenden) Änderungen.</summary>
public sealed class Doc
{
    readonly List<(Project P, string Label)> _undo = new(), _redo = new();
    Project? _live;
    string _lastKey = ""; DateTime _lastTime;

    public Project P { get; private set; } = Project.CreateDefault();
    public string? Path { get; set; }
    public bool Dirty { get; private set; }
    public HashSet<int> Selection { get; } = new();
    /// <summary>true, sobald Format von Hand gewählt wurde oder Material auf der Timeline liegt.</summary>
    public bool SettingsFixed { get; set; }
    public event Action? Changed;
    public event Action? SelectionChanged;

    public string? UndoLabel => _undo.Count > 0 ? _undo[^1].Label : null;
    public string? RedoLabel => _redo.Count > 0 ? _redo[^1].Label : null;
    public IEnumerable<Clip> Selected => P.AllClips.Where(c => Selection.Contains(c.Id));

    void Push(Project before, string label)
    {
        _undo.Add((before, label));
        if (_undo.Count > 200) _undo.RemoveAt(0);
        _redo.Clear();
        Dirty = true;
    }

    /// <summary>Führt eine Änderung aus. Gleicher key innerhalb kurzer Zeit wird zu einem Rückgängig-Schritt zusammengefasst.</summary>
    public void Edit(string label, Action<Project> act, string key = "")
    {
        if (_live != null) { act(P); Raise(); return; }
        bool merge = key != "" && key == _lastKey && (DateTime.UtcNow - _lastTime).TotalSeconds < 1.2 && _undo.Count > 0;
        var before = merge ? null : P.Clone();
        act(P);
        if (before != null) Push(before, label); else Dirty = true;
        _lastKey = key; _lastTime = DateTime.UtcNow;
        Raise();
    }

    // Ziehen: jede Bewegung rechnet vom Ausgangszustand neu
    public void BeginLive() => _live = P.Clone();
    public Project? LiveBase => _live;
    public void Live(Action<Project> act) { if (_live == null) return; P = _live.Clone(); act(P); Raise(); }
    public void CommitLive(string label) { if (_live == null) return; var b = _live; _live = null; _lastKey = ""; Push(b, label); Raise(); }
    public void CancelLive() { if (_live == null) return; P = _live; _live = null; Raise(); }
    public bool IsLive => _live != null;

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);
    void Step(List<(Project P, string Label)> from, List<(Project P, string Label)> to)
    {
        if (_live != null || from.Count == 0) return;
        var (p, l) = from[^1]; from.RemoveAt(from.Count - 1);
        to.Add((P, l)); P = p; Dirty = true; _lastKey = "";
        Raise();
    }

    public void Replace(Project p, string? path)
    {
        P = p; Path = path; _undo.Clear(); _redo.Clear(); _live = null; Dirty = false; Selection.Clear(); _lastKey = "";
        SettingsFixed = p.AllClips.Any();
        Raise(); SelectionChanged?.Invoke();
    }
    public void Saved(string path) { Path = path; Dirty = false; Changed?.Invoke(); }
    public void MarkDirty() { Dirty = true; Changed?.Invoke(); }

    public void Select(IEnumerable<int> ids, bool add = false)
    {
        if (!add) Selection.Clear();
        Selection.UnionWith(ids);
        SelectionChanged?.Invoke();
    }

    void Raise()
    {
        if (Selection.RemoveWhere(id => P.Find(id) == null) > 0) SelectionChanged?.Invoke();
        Changed?.Invoke();
    }
}
