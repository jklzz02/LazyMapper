namespace LazyMapper.TestFixtures.Models;

public sealed class DictionaryMappingSource
{
    public Dictionary<string, DictionaryValue> Values { get; init; } = [];
}

public sealed class DictionaryValue
{
    public string Name { get; set; } = string.Empty;
}