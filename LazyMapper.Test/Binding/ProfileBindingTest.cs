using LazyMapper.Exceptions;
using LazyMapper.TestFixtures.Dto;
using LazyMapper.TestFixtures.Models;

namespace LazyMapper.Test.Binding;

public class ProfileBindingTest
{

    [Fact]
    public void Explicit_binding_resolver_should_not_be_overwritten_by_convention_binder()
    {
        var mapper = new Mapper();
        mapper.CreateMap<Category, CategoryDto>(profile =>
        {
            profile.Bind(c => c.Products.Count, dto => dto.Id);
            profile.Bind(c => string.Join(", ", c.Products.Select(p => p.Name)), dto => dto.Name);
        });
        
        var source = new Category
        {
            Products = [ new Product() ]
        };
        
        var dest = mapper.Map<CategoryDto>(source);

        Assert.Equal(source.Products.Count, dest.Id);
        Assert.Equal(string.Join(", ", source.Products.Select(p => p.Name)), dest.Name);
    }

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