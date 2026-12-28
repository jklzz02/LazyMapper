using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using LazyMapper.Binding;
using LazyMapper.Collections;
using LazyMapper.Configuration;
using LazyMapper.Exceptions;
using LazyMapper.Extensions;
using LazyMapper.Profile;
using LazyMapper.Projection;

namespace LazyMapper;

/// <summary>
/// Provides functionality for mapping objects between source and destination types.
/// Allows configuration of mappings and registration of map profiles.
/// </summary>
public class Mapper
{
    private readonly ConcurrentDictionary<ProfileKey, IMapProfile> _profiles = new();

    /// <summary>
    /// Maps an object to an object of type <typeparamref name="TDestination"/>.
    /// </summary>
    /// <param name="source">The source object to be mapped. Cannot be null.</param>
    /// <typeparam name="TDestination">The destination type. Must be a class with a parameterless constructor.</typeparam>
    /// <returns>A new instance of type <typeparamref name="TDestination"/> mapped from the source object.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the source object is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a mapping profile cannot be found to map from the source type to <typeparamref name="TDestination"/>.
    /// </exception>
    public TDestination Map<TDestination>(object source)
    {
        ArgumentNullException.ThrowIfNull(source);
        
        var mapped = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        Type sourceType = source.GetType();
        Type destinationType = typeof(TDestination);
        
        IMapProfile? profile = GetProfile(sourceType, destinationType);

        if (profile == null)
        {
            throw new InvalidOperationException(
                $"Cannot map '{sourceType.FullName}' to type '{destinationType.FullName}. Please register a map profile for this mapping.'"
            );
        }
        
        profile.InvokeBeforeMap(source);
        TDestination result = (TDestination)Map(source, sourceType, destinationType, profile, mapped);
        profile.InvokeAfterMap(source, result);
        
        return result;
    }

    /// <summary>
    /// Maps an object of type <typeparamref name="TSource"/> to an object of type <typeparamref name="TDestination"/>.
    /// </summary>
    /// <typeparam name="TSource">The source type. Must be a class with a parameterless constructor.</typeparam>
    /// <typeparam name="TDestination">The destination type. Must be a class with a parameterless constructor.</typeparam>
    /// <param name="source">The source object to be mapped. Cannot be null.</param>
    /// <returns>A new instance of type <typeparamref name="TDestination"/> mapped from the source object.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the source object is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a mapping profile cannot be found to map from type <typeparamref name="TSource"/> to type <typeparamref name="TDestination"/>.
    /// </exception>
    public TDestination Map<TSource, TDestination>(TSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        
        var mapped = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        Type sourceType = typeof(TSource);
        Type destinationType = typeof(TDestination);
        
        IMapProfile? profile = GetProfile<TSource, TDestination>();
        
        if (profile == null)
        {
            throw new InvalidOperationException(
                $"Cannot map '{sourceType.FullName}' to type '{destinationType.FullName}. Please register a map profile for this mapping.'"
            );
        }
        
        profile.InvokeBeforeMap(source);
        TDestination result = (TDestination)Map(source, sourceType, destinationType, profile, mapped);
        profile.InvokeAfterMap(source, result);
        
        return result;
    }
    
    /// <summary>
    /// Maps a collection of objects to a collection of objects of type <typeparamref name="TDestination"/>.
    /// </summary>
    /// <typeparam name="TDestination">The destination type. Must be a class with a parameterless constructor.</typeparam>
    /// <param name="source">The source collection to be mapped. Cannot be null.</param>
    /// <returns>An <see cref="IEnumerable{TDestination}"/> containing mapped objects from the source collection.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the source collection is null.</exception>
    public IEnumerable<TDestination> Map<TDestination>(IEnumerable<object> source)
        => source.Select(Map<TDestination>);
    
    /// <summary>
    /// Maps a collection of objects of type <typeparamref name="TSource"/> to a collection of objects of type <typeparamref name="TDestination"/>.
    /// </summary>
    /// <typeparam name="TSource">The source type. Must be a class with a parameterless constructor.</typeparam>
    /// <typeparam name="TDestination">The destination type. Must be a class with a parameterless constructor.</typeparam>
    /// <param name="source">The source collection to be mapped. Cannot be null.</param>
    /// <returns>An <see cref="IEnumerable{TDestination}"/> containing mapped objects from the source collection.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the source collection is null.</exception>
    public IEnumerable<TDestination> Map<TSource, TDestination>(IEnumerable<TSource> source)
        where TSource : class, new()
        where TDestination : class, new()
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Select(Map<TSource, TDestination>);
    }
    
    private object Map(
        object source,
        Type sourceType,
        Type destType,
        IMapProfile profile,
        Dictionary<object, object> mappedInstances)
    {
        if (mappedInstances.TryGetValue(source, out var mapped))
        {
            return mapped;
        }
        
        IEnumerable<MapBinding> bindings =  ByConventionBinder
            .BuildBindings(sourceType, destType, profile)
            .ToList();

        object destination = CreateInstance(destType, source, sourceType);
        mappedInstances[source] = destination;

        foreach (MapBinding resolver in bindings)
        {
            var value = resolver.SourceProperty.GetValue(source);

            if (value is not null && resolver.SourceProperty.PropertyType.IsCollection())
            {
                var result = MapCollection(
                    value,
                    resolver.SourceProperty.PropertyType,
                    resolver.DestinationProperty.PropertyType,
                    mappedInstances);

                resolver.DestinationProperty.SetValue(destination, result);
                continue;
            }

            resolver.DestinationProperty.SetValue(destination, value);
        }
        
        PropertyInfo[] unmappedProperties = destType.GetProperties()
            .Except(bindings.Select(r => r.DestinationProperty))
            .ToArray();

        if (unmappedProperties.Length == 0)
        {
            return destination;
        }

        foreach (PropertyInfo destinationProperty in unmappedProperties)
        {
            BindingKey key = new BindingKey
            {
                MemberName = destinationProperty.Name,
                MemberType = destinationProperty.PropertyType
            };
        
            MapBinding? binding = profile.Binding(key);
            IResolverBinding? resolverBinding = profile.Resolver(key);

            if (resolverBinding is not null)
            {
                var value = resolverBinding.Resolve(source);
                resolverBinding.DestinationProperty.SetValue(destination, value);
                
                continue;
            }
            
            if (binding is null)
            {
                continue;
            }
            
            var sourceValue = binding.SourceProperty.GetValue(source);

            if (sourceValue is null)
            {
                destinationProperty.SetValue(destination, null);
                continue;
            }
            
            if (binding.SourceProperty.PropertyType.IsCollection())
            {
                var result = MapCollection(
                    sourceValue,
                    binding.SourceProperty.PropertyType,
                    binding.DestinationProperty.PropertyType,
                    mappedInstances);

                if (result is null)
                {
                    continue;
                }
                binding.DestinationProperty.SetValue(destination, result);
                continue;
            }

            if (!binding.IsNestedResolution)
            {
                destinationProperty.SetValue(destination, sourceValue);
                continue;
            }

            IMapProfile? nestedProfile = GetProfile(
                binding.SourceProperty.PropertyType,
                binding.DestinationProperty.PropertyType);

            if (nestedProfile is null)
            {
                continue;
            }
            
            var mappedValue = Map(
                sourceValue,
                binding.SourceProperty.PropertyType,
                binding.DestinationProperty.PropertyType,
                nestedProfile,
                mappedInstances
            );
            
            binding.DestinationProperty.SetValue(destination, mappedValue);
        }
    
        return destination;
    }

    /// <summary>
    /// Projects a queryable source to a queryable destination.
    /// </summary>
    /// <param name="source">The queryable source.</param>
    /// <typeparam name="TSource">The source element type.</typeparam>
    /// <typeparam name="TDestination">The destination element type.</typeparam>
    /// <returns>A projected <see cref="IQueryable{T}"/> of <typeparamref name="TDestination"/>.</returns>
    public IQueryable<TDestination> ProjectTo<TSource, TDestination>(IQueryable<TSource> source)
    {
        ProjectionBuilder builder = new ProjectionBuilder(GetProfile);
        Expression<Func<TSource, TDestination>> projection = builder.Build<TSource, TDestination>();
        return source.Select(projection);
    }

    /// <summary>
    /// Creates a new map configuration for transforming objects of type <typeparamref name="TSource"/> into objects of type <typeparamref name="TDestination"/>.
    /// </summary>
    /// <typeparam name="TSource">The source type for the mapping configuration. Must be a class with a parameterless constructor.</typeparam>
    /// <typeparam name="TDestination">The destination type for the mapping configuration. Must be a class with a parameterless constructor.</typeparam>
    /// <returns>An instance of <see cref="MapConfiguration{TSource,TDestination}"/> to define additional mapping details.</returns>
    /// <exception cref="DuplicateProfilesException">T
    /// Thrown when an attempt is made to create a mapping configuration that already exists for the specified types.
    /// </exception>
    public MapConfiguration<TSource, TDestination> CreateMap<TSource, TDestination>()
        => CreateMap<TSource, TDestination>(null);


    /// <summary>
    /// Creates a mapping configuration between a source type and a destination type.
    /// </summary>
    /// <typeparam name="TSource">The source type. Must be a class with a parameterless constructor.</typeparam>
    /// <typeparam name="TDestination">The destination type. Must be a class with a parameterless constructor.</typeparam>
    /// <param name="mapConfigurations">
    /// An optional action to configure mapping rules using a <see cref="MapProfile{TSource, TDestination}"/> instance.
    /// If null, default mapping rules are applied without additional configuration.
    /// </param>
    /// <returns>
    /// A <see cref="MapConfiguration{TSource, TDestination}"/> that allows further customization
    /// of the mapping behavior for the specified types.
    /// </returns>
    /// <exception cref="DuplicateProfilesException">
    /// Thrown when an attempt is made to create a mapping configuration that already exists for the specified types.
    /// </exception>
    public MapConfiguration<TSource, TDestination> CreateMap<TSource, TDestination>(
        Action<MapProfile<TSource, TDestination>>? mapConfigurations)
    {
        MapProfile<TSource, TDestination> profile = new MapProfile<TSource, TDestination>();
        mapConfigurations?.Invoke(profile);
        
        Type sourceType = typeof(TSource);
        Type destinationType = typeof(TDestination);

        ProfileKey profileKey = new ProfileKey
        {
            SourceType = sourceType,
            DestinationType = destinationType
        };

        if (!_profiles.TryAdd(profileKey, profile))
        {
            throw new DuplicateProfilesException(sourceType, destinationType);
        }
        
        return new MapConfiguration<TSource, TDestination>(this, profile);
    }

    /// <summary>
    /// Registers a map profile type as a map configuration source.
    /// </summary>
    /// <typeparam name="TProfile">The profile type. It must be an inheritor of <see cref="MapProfile{TSource,TDestination}"/></typeparam>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <typeparamref name="TProfile"/> is not a valid map profile type.
    /// </exception>
    /// <exception cref="DuplicateProfilesException">
    /// Thrown when an attempt is made to create a mapping configuration that already exists for the specified types.
    /// </exception>
    public void Register<TProfile>() where TProfile : new()
    {
        Type type = typeof(TProfile);
        
        if (!IsMapProfile(type))
        {
            throw new InvalidOperationException($"Cannot register type '{type.FullName}' as a profile");
        }

        IMapProfile profile = (IMapProfile)new TProfile();
        
        if (!_profiles.TryAdd(profile.Key, profile))
        {
            throw new DuplicateProfilesException(type);
        }
    }

    /// <summary>
    /// Registers a map profile instance as a map configuration source.
    /// </summary>
    /// <param name="profile">The profile to register.</param>
    /// <typeparam name="TSource">The source type of the profile to register.</typeparam>
    /// <typeparam name="TDestination">The destination type of the profile to register.</typeparam>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="profile"/> is null.
    /// </exception>
    /// <exception cref="DuplicateProfilesException">
    /// Thrown when an attempt is made to create a mapping configuration that already exists for the specified types.
    /// </exception>
    public void Register<TSource, TDestination>(MapProfile<TSource, TDestination> profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var core = (IMapProfile)profile;

        if (!_profiles.TryAdd(core.Key, core))
        {
            throw new DuplicateProfilesException(profile.GetType());
        }
    }
    
    /// <summary>
    /// Registers all map profiles from the specified assembly as map configuration sources.
    /// </summary>
    /// <param name="assembly">The <see cref="Assembly"/> of the profiles to register.</param>
    /// <exception cref="DuplicateProfilesException">
    /// Thrown when an attempt is made to create a mapping configuration that already exists for the specified types.
    /// </exception>
    public void RegisterProfilesFromAssembly(Assembly assembly)
    {
        List<Type> mapProfiles = assembly
            .GetTypes()
            .Where(IsMapProfile)
            .ToList();

        foreach (var profile in mapProfiles)
        {
            bool registered = _profiles.TryAdd(GetProfileKey(profile), InstantiateProfile(profile));
            if (!registered)
            {
                throw new DuplicateProfilesException(profile);
            }
        }
    }
    
    private object? MapCollection(
        object sourceValue,
        Type sourceCollectionType,
        Type destCollectionType,
        Dictionary<object, object> mapped)
    {
        Type? sourceElementType = sourceCollectionType.CollectionElementType();
        Type? destElementType   = destCollectionType.CollectionElementType();

        if (sourceElementType == null || destElementType == null)
            return null;

        var items = CollectionHandler.ExtractCollectionItems(sourceValue, sourceCollectionType);

        Type[]? sourceDictionaryTypes = GetDictionaryTypes(sourceCollectionType);
        Type[]? destDictionaryTypes = GetDictionaryTypes(destCollectionType);
        if (sourceDictionaryTypes is not null || destDictionaryTypes is not null)
        {
            if (sourceDictionaryTypes is null || destDictionaryTypes is null)
            {
                throw new MappingConfigurationException(
                    $"Cannot map dictionary '{sourceCollectionType.FullName}' to non-dictionary '{destCollectionType.FullName}'."
                );
            }

            Type destinationEntryType = typeof(KeyValuePair<,>).MakeGenericType(destDictionaryTypes);
            PropertyInfo keyProperty = sourceElementType.GetProperty(nameof(KeyValuePair<object, object>.Key))!;
            PropertyInfo valueProperty = sourceElementType.GetProperty(nameof(KeyValuePair<object, object>.Value))!;
            var mappedEntries = items.Select(item =>
            {
                object? key = keyProperty.GetValue(item.Value);
                object? value = valueProperty.GetValue(item.Value);
                object? mappedKey = MapDictionaryValue(
                    key,
                    sourceDictionaryTypes[0],
                    destDictionaryTypes[0],
                    mapped);
                object? mappedValue = MapDictionaryValue(
                    value,
                    sourceDictionaryTypes[1],
                    destDictionaryTypes[1],
                    mapped);

                return Activator.CreateInstance(
                    destinationEntryType,
                    new object?[] { mappedKey, mappedValue })!;
            }).ToList();

            Type dictionaryType = typeof(Dictionary<,>).MakeGenericType(destDictionaryTypes);
            return CollectionHandler.ReconstructCollection(mappedEntries, destinationEntryType, dictionaryType);
        }

        if (sourceElementType.IsCollection())
        {
            var mappedItems = items
                .Select(item => MapCollection(item.Value, sourceElementType, destElementType, mapped))
                .Where(item => item != null)
                .ToList();

            return CollectionHandler.ReconstructCollection(mappedItems!, destElementType, destCollectionType);
        }

        IMapProfile? elementProfile = GetProfile(sourceElementType, destElementType);
        if (elementProfile is not null)
        {
            var mappedItems = items
                .Select(item => Map(
                    item.Value,
                    sourceElementType,
                    destElementType,
                    elementProfile,
                    mapped))
                .ToList();

            return CollectionHandler.ReconstructCollection(mappedItems, destElementType, destCollectionType);
        }

        if (sourceElementType.IsPrimitive || sourceElementType == typeof(string) || sourceElementType == destElementType)
        {
            var mappedItems = items.Select(item => item.Value).ToList();

            return CollectionHandler.ReconstructCollection(mappedItems, destElementType, destCollectionType);
        }

        return null;
    }

    private object? MapDictionaryValue(
        object? value,
        Type sourceType,
        Type destinationType,
        Dictionary<object, object> mapped)
    {
        if (value is null)
        {
            if (!destinationType.IsValueType || Nullable.GetUnderlyingType(destinationType) is not null)
            {
                return null;
            }

            throw new MappingConfigurationException(
                $"Cannot map a null dictionary value to '{destinationType.FullName}'."
            );
        }

        IMapProfile? profile = GetProfile(sourceType, destinationType);
        if (profile is not null)
        {
            return Map(value, sourceType, destinationType, profile, mapped);
        }

        if (destinationType.IsAssignableFrom(sourceType))
        {
            return value;
        }

        throw new MappingConfigurationException(
            $"Cannot map dictionary entry type '{sourceType.FullName}' to '{destinationType.FullName}'. " +
            "Register a map profile for this mapping."
        );
    }

    private static Type[]? GetDictionaryTypes(Type collectionType)
    {
        static bool IsDictionaryType(Type type)
            => type.IsGenericType &&
               (type.GetGenericTypeDefinition() == typeof(Dictionary<,>) ||
                type.GetGenericTypeDefinition() == typeof(IDictionary<,>) ||
                type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>));

        Type? dictionaryType = IsDictionaryType(collectionType)
            ? collectionType
            : collectionType.GetInterfaces().FirstOrDefault(IsDictionaryType);

        return dictionaryType?.GetGenericArguments();
    }
    
    
    private IMapProfile? GetProfile(Type sourceType, Type destType)
        => _profiles.GetValueOrDefault(new ProfileKey
        {
            SourceType = sourceType,
            DestinationType = destType
        });

    private IMapProfile? GetProfile<TSource, TDestination>()
    {
        ProfileKey key = new ProfileKey
        {
            SourceType = typeof(TSource),
            DestinationType = typeof(TDestination)
        };
        
        return _profiles.GetValueOrDefault(key);
    }

    private IMapProfile InstantiateProfile(Type profileType)
    {
        if (profileType.GetConstructor(Type.EmptyTypes) == null)
        {
            throw new InvalidOperationException(
                $"Cannot instantiate profile '{profileType.FullName}' without parameterless constructor."
            );
        }
        
        return (IMapProfile) Activator.CreateInstance(profileType)!;
    }

    private ProfileKey GetProfileKey(Type profileType)
    {
        Type[] genericArguments = profileType.BaseType!.GetGenericArguments();
        return new ProfileKey
        {
            SourceType = genericArguments[0],
            DestinationType = genericArguments[1]
        };
    }
    
    private static bool IsMapProfile(Type type)
        => type.BaseType is { IsGenericType: true } baseType 
           && baseType.GetGenericTypeDefinition() == typeof(MapProfile<,>);

    private object CreateInstance(Type destType, object? source, Type? sourceType)
    {
        try
        {
            var parameterlessConstructor = destType.GetConstructor(Type.EmptyTypes);
            if (parameterlessConstructor != null)
            {
                return Activator.CreateInstance(destType)!;
            }

            var constructor = destType.GetConstructors()
                .OrderByDescending(c => c.GetParameters().Length)
                .FirstOrDefault();

            if (constructor == null)
            {
                throw new InvalidOperationException("No accessible constructors found.");
            }

            var parameters = constructor.GetParameters();
            var parameterValues = new object?[parameters.Length];
            var sourceProps = sourceType?
                .GetProperties()
                .ToLookup(p => p.Name, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < parameters.Length; i++)
            {
                var param = parameters[i];
                var sourceProperty = sourceProps?[param.Name!].FirstOrDefault();

                if (sourceProperty != null && source != null)
                {
                    parameterValues[i] = sourceProperty.GetValue(source);
                }
                else if (param.HasDefaultValue)
                {
                    parameterValues[i] = param.DefaultValue;
                }
                else
                {
                    parameterValues[i] = param.ParameterType.IsValueType 
                        ? Activator.CreateInstance(param.ParameterType) 
                        : null;
                }
            }

            return constructor.Invoke(parameterValues);
        }
        catch (Exception ex)
        {
            throw new ObjectInstantiationException(destType, ex);
        }
    }
}