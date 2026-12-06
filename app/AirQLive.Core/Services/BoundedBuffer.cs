namespace AirQLive.Core.Services;

public sealed class BoundedBuffer<T>
{
    private readonly object _gate = new();
    private readonly Queue<T> _items;
    private int _capacity;

    public BoundedBuffer(int capacity)
    {
        _capacity = Math.Max(10, capacity);
        _items = new Queue<T>(_capacity);
    }

    public int Capacity
    {
        get { lock (_gate) return _capacity; }
        set
        {
            lock (_gate)
            {
                _capacity = Math.Max(10, value);
                while (_items.Count > _capacity) _items.Dequeue();
            }
        }
    }

    public int Count { get { lock (_gate) return _items.Count; } }

    public void Add(T item)
    {
        lock (_gate)
        {
            while (_items.Count >= _capacity) _items.Dequeue();
            _items.Enqueue(item);
        }
    }

    public IReadOnlyList<T> Snapshot()
    {
        lock (_gate) return _items.ToArray();
    }

    public void Clear()
    {
        lock (_gate) _items.Clear();
    }
}
