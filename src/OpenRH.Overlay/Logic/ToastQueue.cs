namespace OpenRH.Overlay.Logic;

/// <summary>The few newest messages, each for a few seconds.</summary>
internal sealed class ToastQueue
{
    internal const double Seconds = 4;
    private const int Max = 3;

    private readonly List<(string Text, double Until)> _items = new();

    public int Count => _items.Count;
    public string this[int index] => _items[index].Text;

    public void Add(string text, double now)
    {
        _items.RemoveAll(i => i.Text == text);
        _items.Add((text, now + Seconds));
        if (_items.Count > Max)
        {
            _items.RemoveAt(0);
        }
    }

    public void Expire(double now)
    {
        while (_items.Count > 0 && _items[0].Until <= now)
        {
            _items.RemoveAt(0);
        }
    }
}
