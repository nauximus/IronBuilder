namespace HOI4Builder.Core.Editing;

// Replaces the whole contents of a list as one undoable step. Lists of ids are short,
// so keeping a copy of the old contents is simpler and safer than tracking positions.
public sealed class ListContentsCommand<T> : IEditCommand
{
    private readonly List<T> _list;
    private readonly List<T> _old;
    private readonly List<T> _new;

    public ListContentsCommand(string description, List<T> list, IEnumerable<T> newContents)
    {
        Description = description;
        _list = list;
        _old = new List<T>(list);
        _new = newContents.ToList();
    }

    public string Description { get; }

    public void Do() => Set(_new);

    public void Undo() => Set(_old);

    private void Set(List<T> contents)
    {
        _list.Clear();
        _list.AddRange(contents);
    }
}

// Sets or removes one dictionary entry as one undoable step.
public sealed class DictionaryEntryCommand<TKey, TValue> : IEditCommand where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> _dictionary;
    private readonly TKey _key;
    private readonly bool _hadOld;
    private readonly TValue? _old;
    private readonly bool _hasNew;
    private readonly TValue? _new;

    private DictionaryEntryCommand(string description, Dictionary<TKey, TValue> dictionary, TKey key, bool hasNew, TValue? newValue)
    {
        Description = description;
        _dictionary = dictionary;
        _key = key;
        _hadOld = dictionary.TryGetValue(key, out _old);
        _hasNew = hasNew;
        _new = newValue;
    }

    public static DictionaryEntryCommand<TKey, TValue> Set(string description, Dictionary<TKey, TValue> dictionary, TKey key, TValue value) =>
        new(description, dictionary, key, true, value);

    public static DictionaryEntryCommand<TKey, TValue> Remove(string description, Dictionary<TKey, TValue> dictionary, TKey key) =>
        new(description, dictionary, key, false, default);

    public string Description { get; }

    public void Do() => Apply(_hasNew, _new);

    public void Undo() => Apply(_hadOld, _old);

    private void Apply(bool present, TValue? value)
    {
        if (present)
            _dictionary[_key] = value!;
        else
            _dictionary.Remove(_key);
    }
}
