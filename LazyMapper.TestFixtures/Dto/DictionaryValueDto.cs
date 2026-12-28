namespace LazyMapper.TestFixtures.Dto;

public sealed class DictionaryMappingDestination
{
    public Dictionary<string, DictionaryValueDto> Values { get; set; } = [];
}

public sealed class DictionaryValueDto
{
    public string DisplayName { get; set; } = string.Empty;
}