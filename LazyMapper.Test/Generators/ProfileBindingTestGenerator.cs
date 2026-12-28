using LazyMapper.TestFixtures.Dto;
using LazyMapper.TestFixtures.Models;

namespace LazyMapper.Test.Generators;

public class ProfileBindingTestGenerator
{
    public static TheoryData<Category, CategoryDto> ExplicitBinding() => new()
    {
        {
            new Category(),
            new CategoryDto
            {
                Id = 0,
                Name = string.Empty
            }
        },
        {
            new Category
            {
                Products = [ new Product() ]
            },
            new CategoryDto
            {
                Id = 1,
                Name = string.Empty
            }
        },

        {
            new Category
            {
                Products = [ new Product { Name = "1"}, new Product { Name = "2"} ]
            },
            new CategoryDto
            {
                Id = 2,
                Name = "1, 2"
            }
        }
    };
}