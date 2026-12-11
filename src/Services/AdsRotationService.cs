namespace zBannerAds7MC.Services;

public sealed class AdsSelector<T>
{
    private readonly object _lock = new();
    private int _nextIndex;

    public bool TryPickNext(IReadOnlyList<T> items, out T selected, out int displayIndex)
    {
        if (items.Count == 0)
        {
            selected = default!;
            displayIndex = 0;
            return false;
        }

        lock (_lock)
        {
            if (_nextIndex >= items.Count)
            {
                _nextIndex = 0;
            }

            var index = _nextIndex;
            _nextIndex = (index + 1) % items.Count;

            selected = items[index];
            displayIndex = index + 1;
            return true;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _nextIndex = 0;
        }
    }
}
