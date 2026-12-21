namespace EdgeBar.Core.Notices;

public sealed class RowBatches<T>
{
    private readonly IReadOnlyList<T> _items;
    private readonly Action<int, T> _add;
    private readonly Action<Action> _post;
    private readonly int _batch;
    private readonly Action? _stepped;
    private bool _cancelled;

    public RowBatches(IReadOnlyList<T> items, Action<int, T> add, Action<Action> post, int batch, Action? stepped = null)
    {
        _items = items; _add = add; _post = post; _batch = Math.Max(1, batch); _stepped = stepped;
    }

    public IReadOnlyList<T> Items => _items;
    public int Built { get; private set; }
    public bool Pending => !_cancelled && Built < _items.Count;

    public void Start(int first)
    {
        Build(Math.Clamp(first, 0, _items.Count));
        if (Pending) Queue();
    }

    public void Cancel() => _cancelled = true;

    private void Build(int end)
    {
        for (; Built < end; Built++) _add(Built, _items[Built]);
    }

    private void Queue() => _post(() =>
    {
        if (_cancelled) return;
        Build(Math.Min(_items.Count, Built + _batch));
        _stepped?.Invoke();
        if (Pending) Queue();
    });
}
