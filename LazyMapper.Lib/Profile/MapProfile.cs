using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using LazyMapper.Binding;
using LazyMapper.Exceptions;
using LazyMapper.Extensions;

namespace LazyMapper.Profile;

/// <summary>
/// Represents a map profile for mapping objects of type <typeparamref name="TSource"/> to <typeparamref name="TDestination"/>.
/// </summary>
/// <typeparam name="TSource">The source type. Must be a class with a parameterless constructor.</typeparam>
/// <typeparam name="TDestination">The destination type. Must be a class with a parameterless constructor.</typeparam>
public class MapProfile<TSource, TDestination> : IMapProfile
{
    private readonly ConcurrentDictionary<BindingKey, MapBinding> _sourceBindings = new();
    private readonly ConcurrentDictionary<BindingKey, MapBinding> _destinationBindings = new();
    private readonly ConcurrentDictionary<BindingKey, IResolverBinding<TSource>> _destinationResolverBindings = new();
    private readonly ConcurrentBag<PropertyInfo> _ignored = [];
    
    private static readonly Type SourceType = typeof(TSource);
    private static readonly Type DestinationType = typeof(TDestination);
    
    private Action<TSource>? _beforeMap;
    private Action<TSource, TDestination>? _afterMap;

    /// <summary>
    /// Initializes a new instance of the <see cref="MapProfile{TSource, TDestination}"/> class.
    /// </summary>
    protected internal MapProfile()
    {
    }

    /// <summary>
    /// Gets the key for this map profile.
    /// </summary>
    public ProfileKey Key
        => new ProfileKey
        {
            SourceType = SourceType,
            DestinationType = DestinationType
        };
    
    bool IMapProfile.IsIgnored(PropertyInfo propertyInfo)
        => _ignored.Contains(propertyInfo);

    MapBinding? IMapProfile.Binding(BindingKey binderKey)
        => _sourceBindings.GetValueOrDefault(binderKey) ?? _destinationBindings.GetValueOrDefault(binderKey);

    IResolverBinding? IMapProfile.Resolver(BindingKey key)
        => _destinationResolverBindings.GetValueOrDefault(key);

    /// <summary>
    /// Binds two members of the source and destination types.
    /// </summary>
    /// <param name="sourceMemberSelector">The selector for the source member.</param>
    /// <param name="destinationMemberSelector">The selector for the destination member.</param>
    /// <typeparam name="TMember">The type of the member to bind</typeparam>
    /// <returns>
    /// The same instance of <see cref="MapProfile{TSource, TDestination}"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="sourceMemberSelector"/> or <paramref name="destinationMemberSelector"/> is null.
    /// </exception>
    public MapProfile<TSource, TDestination> Bind<TMember>(
        Expression<Func<TSource, TMember>> sourceMemberSelector,
        Expression<Func<TDestination, TMember>> destinationMemberSelector)
    {
        ArgumentNullException.ThrowIfNull(sourceMemberSelector);
        ArgumentNullException.ThrowIfNull(destinationMemberSelector);

        PropertyInfo destinationProperty = ExtractProperty(destinationMemberSelector.Body);

        if (!TryExtractProperty(sourceMemberSelector.Body, out var sourceProperty))
        {
            AddResolverBinding(new ResolverBinding<TSource, TMember>
            {
                ResolverExpression = sourceMemberSelector,
                DestinationProperty = destinationProperty
            });

            return this;
        }

        MapBinding binding = new MapBinding
        {
            SourceProperty = sourceProperty,
            DestinationProperty = destinationProperty
        };

        AddBinding(binding);
        return this;
    }
    
    /// <summary>
    /// Binds two members of the source and destination types.
    /// </summary>
    /// <param name="sourceMemberSelector">The selector for the source member.</param>
    /// <param name="destinationMemberSelector">The selector for the destination member.</param>
    /// <returns>
    /// The same instance of <see cref="MapProfile{TSource, TDestination}"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"></exception>
    public MapProfile<TSource, TDestination> Bind(
        Expression<Func<TSource, object?>> sourceMemberSelector,
        Expression<Func<TDestination, object?>> destinationMemberSelector)
    {
        ArgumentNullException.ThrowIfNull(sourceMemberSelector);
        ArgumentNullException.ThrowIfNull(destinationMemberSelector);

        var unboxedSource = Unbox(sourceMemberSelector.Body);
        var unboxedDest = Unbox(destinationMemberSelector.Body);
        
        MapBinding binding = new MapBinding
        {
            SourceProperty =  ExtractProperty(unboxedSource),
            DestinationProperty = ExtractProperty(unboxedDest)
        };   
        
        AddBinding(binding);
        return this;
    }
    
    /// <summary>
    /// Specify to ignore the selected member.
    /// </summary>
    /// <param name="memberSelector">The selector for the member to ignore</param>
    /// <typeparam name="TMember">The type of the member to ignore.</typeparam>
    /// <returns>The same instance of <see cref="MapProfile{TSource,TDestination}"/></returns>
    /// <exception cref="ArgumentNullException"></exception>
    public MapProfile<TSource, TDestination> Ignore<TMember>(Expression<Func<TSource, TMember>> memberSelector)
    {
        ArgumentNullException.ThrowIfNull(memberSelector);
        PropertyInfo property = ExtractProperty(memberSelector.Body);

        _ignored.Add(property);

        var sourceKey = new BindingKey { MemberName = property.Name, MemberType = property.PropertyType };

        if (_sourceBindings.TryRemove(sourceKey, out var removedBinding))
        {
            var destKey = new BindingKey
            {
                MemberName = removedBinding.DestinationProperty.Name,
                MemberType = removedBinding.DestinationProperty.PropertyType
            };
            _destinationBindings.TryRemove(destKey, out _);
        }

        return this;
    }
    
    /// <summary>
    /// Creates a new map profile that maps the destination members to the source members.
    /// </summary>
    /// <returns>
    /// A new instance of <see cref="MapProfile{TDestination, TSource}"/> that maps the destination members to the source members.
    /// </returns>
    public MapProfile<TDestination, TSource> Reverse()
    {
        MapProfile<TDestination, TSource> profile = new MapProfile<TDestination, TSource>();
        foreach (var resolver in _sourceBindings.Values)
        {
            profile.AddBinding(new MapBinding
            {
                SourceProperty = resolver.DestinationProperty,
                DestinationProperty = resolver.SourceProperty
            });
        }
        
        return profile;
    }
    
    void IMapProfile.InvokeBeforeMap(object source)
        => _beforeMap?.Invoke((TSource)source);

    void IMapProfile.InvokeAfterMap(object source, object destination)
        => _afterMap?.Invoke((TSource)source, (TDestination)destination);

    internal MapProfile<TSource, TDestination> RegisterBeforeMapHook(Action<TSource> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _beforeMap = action;
        return this;
    }

    internal MapProfile<TSource, TDestination> RegisterAfterMapHook(Action<TSource, TDestination> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _afterMap = action;
        return this;
    }

    private static bool TryExtractProperty(Expression expression, out PropertyInfo property)
    {
        try
        {
            property = ExtractProperty(expression);
            return true;
        }
        catch(MappingConfigurationException)
        {
            property = null!;
            return false;
        }
    }
    
    private static PropertyInfo ExtractProperty(Expression expression)
    {
        if (expression is not MemberExpression memberExpression)
            throw new MappingConfigurationException(
                $"'{nameof(expression)}' must be a member expression, got: '{expression.NodeType}'."
            );

        if (memberExpression.Expression is not ParameterExpression)
            throw new MappingConfigurationException(
                $"'{nameof(expression)}' must be a direct member access on the lambda parameter, got a nested expression: '{expression}'."
            );

        if (memberExpression.Member is not PropertyInfo property)
            throw new MappingConfigurationException(
                $"'{nameof(expression)}' must be a property expression, got: '{memberExpression.Member.MemberType}'."
            );
    
        return property;
    }
    
    private void AddBinding(MapBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        
        var sourceIsCollection = binding.SourceProperty.PropertyType.IsCollection();
        var destinationIsCollection = binding.DestinationProperty.PropertyType.IsCollection();

        if (sourceIsCollection != destinationIsCollection)
        {
            throw new MappingConfigurationException(
                $"Cannot bind '{binding.SourceProperty.DeclaringType?.Name}.{binding.SourceProperty.Name}' " +
                $"to '{binding.DestinationProperty.DeclaringType?.Name}.{binding.DestinationProperty.Name}': " +
                $"one is a collection and the other is not.");
        }
        
        BindingKey sourceBinderKey = new BindingKey
        { 
            MemberName = binding.SourceProperty.Name,
            MemberType = binding.SourceProperty.PropertyType
        };

        BindingKey destinationBinderKey = new BindingKey
        {
            MemberName = binding.DestinationProperty.Name,
            MemberType = binding.DestinationProperty.PropertyType
        };

        if (_destinationResolverBindings.ContainsKey(destinationBinderKey))
        {
            throw new MappingConfigurationException(
                $"The destination  property '{binding.DestinationProperty.Name}' is already mapped to a resolver."
            );
        }

        if (!_sourceBindings.TryAdd(sourceBinderKey, binding))
        {
            throw new MappingConfigurationException(
                $"A mapping for member '{sourceBinderKey.MemberName}' already exists."
            );
        }

        if (!_destinationBindings.TryAdd(destinationBinderKey, binding))
        {
            throw new MappingConfigurationException(
                $"A mapping for member '{destinationBinderKey.MemberName}' already exists."
            );
        }
    }
    
    private void AddResolverBinding<TMember>(ResolverBinding<TSource, TMember> binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        BindingKey destinationBinderKey = new BindingKey
        {
            MemberName = binding.DestinationProperty.Name,
            MemberType = binding.DestinationProperty.PropertyType
        };

        if (_destinationBindings.ContainsKey(destinationBinderKey))
        {
            throw new MappingConfigurationException(
                $"The destination property '{binding.DestinationProperty.Name}' is already mapped to a source member."
            );
        }

        if (!_destinationResolverBindings.TryAdd(destinationBinderKey, binding))
        {
            throw new MappingConfigurationException(
                $"The destination property '{binding.DestinationProperty.Name}' is already mapped to a resolver."
            );
        }
    }
    
    private static Expression Unbox(Expression expression)
        => expression is UnaryExpression { NodeType: ExpressionType.Convert } unary
           && unary.Type == typeof(object)
            ? unary.Operand
            : expression;
}
