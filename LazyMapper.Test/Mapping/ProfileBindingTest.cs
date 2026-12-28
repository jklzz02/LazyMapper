using LazyMapper.Exceptions;
using LazyMapper.TestFixtures.Dto;
using LazyMapper.TestFixtures.Models;

namespace LazyMapper.Test.Mapping;

public class ProfileBindingTest
{

    [Fact]
    public void Binding_collection_to_non_collection_should_throw()
    {
        var mapper = new Mapper();
        var result = Record.Exception(() =>
        {
            mapper.CreateMap<Category, CategoryDto>(profile =>
            {
                profile.Bind(c => c.Products, dto => dto.Id);
            });
        });
        
        Assert.NotNull(result);
        Assert.IsType<MappingConfigurationException>(result);
        Assert.Contains("one is a collection and the other is not.", result.Message);
    }
}