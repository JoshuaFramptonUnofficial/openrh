namespace OpenRH.API.Settings;

/// <summary>
/// One saved setting of a module. Setting <see cref="Value"/> applies at once; the file is written
/// shortly after, so dragging a slider does not write to disk every frame.
/// </summary>
public sealed class RhSetting<T>
{
    private readonly IRhSettingsStore _store;
    private readonly string _moduleId;
    private readonly string _key;
    private T _value;

    public RhSetting(IRhSettingsStore store, string moduleId, string key, T defaultValue, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _moduleId = moduleId;
        _key = key;
        DefaultValue = defaultValue;
        Description = description;
        _value = store.GetOrCreate(moduleId, key, defaultValue, description);
    }

    public T DefaultValue { get; }
    public string? Description { get; }

    /// <summary>Raised after the value changed, with the new value.</summary>
    public event Action<T>? Changed;

    public T Value
    {
        get => _value;
        set
        {
            if (EqualityComparer<T>.Default.Equals(_value, value))
            {
                return;
            }

            _value = value;
            _store.Set(_moduleId, _key, value);
            _store.SaveSoon(_moduleId);
            Changed?.Invoke(value);
        }
    }

    public void Reset() => Value = DefaultValue;
}
