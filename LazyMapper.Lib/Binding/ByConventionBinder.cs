using System.Reflection;
using LazyMapper.Profile;

namespace LazyMapper.Binding;

internal static class ByConventionBinder
{
    internal static IEnumerable<MapBinding> BuildBindings(Type sourceType, Type destinationType, IMapProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(sourceType);
        ArgumentNullException.ThrowIfNull(destinationType);
        
        PropertyInfo[] sourceProps = ExtractBindableProperties(sourceType, profile);
        PropertyInfo[] destinationProps = ExtractBindableProperties(destinationType, profile, true);

        IEnumerable<MapBinding> result = sourceProps
            .Join(destinationProps,
                src => new { src.Name, src.PropertyType },
                dest => new { dest.Name, dest.PropertyType },
                (src, dest) => new MapBinding
                {
                    SourceProperty = src,
                    DestinationProperty = dest
                }
            ).ToList();
        
        return result;
    }
    
    private static PropertyInfo[] ExtractBindableProperties(
        Type type,
        IMapProfile? profile = null,
        bool excludeExplicitDestinationBindings = false)
    {
        PropertyInfo[] bindableProperties = type.GetProperties()
            .Where(p =>
            {
                if (profile == null)
                {
                    return p is { CanRead: true, CanWrite: true };
                }

                if (profile.IsIgnored(p))
                {
                    return false;
                }

                if (!excludeExplicitDestinationBindings)
                {
                    return p is { CanRead: true, CanWrite: true };
                }

                var key = new BindingKey
                {
                    MemberName = p.Name,
                    MemberType = p.PropertyType
                };

                return profile.Resolver(key) is null && profile.Binding(key) is null;
            })
            .ToArray();
    
        return bindableProperties;
    }
}
