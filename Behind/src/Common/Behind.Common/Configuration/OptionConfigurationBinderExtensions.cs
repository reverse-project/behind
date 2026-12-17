using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using Behind.Common;
using Microsoft.Extensions.Configuration;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Configuration;

public static class OptionConfigurationBinder
{
    extension(IConfiguration configuration)
    {
        public Option<T> GetOptionAware<T>() =>
            BindValue(typeof(T), configuration).Map(value => (T)value);
    }

    private static Option<object> BindValue(Type targetType, IConfiguration configuration)
    {
        if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Option<>))
        {
            return Some(BindOption(targetType, targetType.GetGenericArguments()[0], configuration));
        }

        var scalarValue = GetSectionValue(configuration);
        if (scalarValue.Match(() => false, _ => true))
        {
            return scalarValue.Bind(value => ConvertScalar(targetType, value));
        }

        if (targetType.IsAbstract && configuration.GetChildren().Any())
        {
            return BindPolymorphic(targetType, configuration);
        }

        if (TryConvertFromChildren(targetType, configuration, out var converted))
        {
            return converted;
        }

        return CreateInstance(targetType, configuration).Map(instance =>
        {
            foreach (PropertyInfo property in targetType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.CanWrite)
                {
                    continue;
                }

                IConfigurationSection childSection = configuration.GetSection(property.Name);

                if (!SectionExists(childSection))
                {
                    continue;
                }

                BindValue(property.PropertyType, childSection).Match(
                    () => property.SetValue(instance, null),
                    value => property.SetValue(instance, value));
            }

            return instance;
        });
    }

    private static Option<object> BindPolymorphic(Type abstractType, IConfiguration configuration)
    {
        var kind = DiscriminatorName(abstractType).Bind(
            discriminator => GetSectionValue(configuration.GetSection(discriminator)));
        return kind.Bind(value => TypeDescriptor
                .GetConverter(abstractType)
                .ConvertFrom(null, CultureInfo.InvariantCulture, value)
                .ToOption())
            .Bind(concrete => BindValue(concrete.GetType(), configuration));
    }

    private static Option<string> DiscriminatorName(Type abstractType)
    {
        var parameters = abstractType
            .GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .Select(constructor => constructor.GetParameters())
            .FirstOrDefault(values => values.Length == 1 && values[0].ParameterType == typeof(string));
        return (parameters?[0].Name).ToOption();
    }

    private static bool TryConvertFromChildren(
        Type targetType,
        IConfiguration configuration,
        out Option<object> result)
    {
        TypeConverter converter = TypeDescriptor.GetConverter(targetType);

        if (!converter.CanConvertFrom(typeof(IReadOnlyDictionary<string, string?>)))
        {
            result = None;
            return false;
        }

        Dictionary<string, string?> values = configuration
            .GetChildren()
            .Where(child => child.Value is not null)
            .ToDictionary(child => child.Key, child => child.Value);

        result = converter.ConvertFrom(null, CultureInfo.InvariantCulture, values).ToOption();
        return true;
    }

    private static object BindOption(
        Type optionType,
        Type innerType,
        IConfiguration configuration)
    {
        if (!SectionExists(configuration))
        {
            return Activator.CreateInstance(optionType)!;
        }

        return BindValue(innerType, configuration).Match(
            () => Activator.CreateInstance(optionType)!,
            innerValue => typeof(FunctionalExtensions)
                .GetMethod(nameof(Some))!
                .MakeGenericMethod(innerType)
                .Invoke(null, [innerValue])!);
    }

    private static Option<object> ConvertScalar(Type targetType, string value)
    {
        Type concreteType = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (string.IsNullOrWhiteSpace(value) && targetType != typeof(string))
        {
            return None;
        }

        if (concreteType == typeof(string))
        {
            return Some<object>(value);
        }

        TypeConverter converter = TypeDescriptor.GetConverter(concreteType);

        if (converter.CanConvertFrom(typeof(string)))
        {
            return converter.ConvertFrom(
                null,
                CultureInfo.InvariantCulture,
                value).ToOption();
        }

        return Convert.ChangeType(
            value,
            concreteType,
            CultureInfo.InvariantCulture).ToOption();
    }

    private static Option<object> CreateInstance(Type targetType, IConfiguration configuration)
    {
        ConstructorInfo? emptyConstructor = targetType.GetConstructor(Type.EmptyTypes);

        if (emptyConstructor is not null)
        {
            return Activator.CreateInstance(targetType).ToOption();
        }

        ConstructorInfo? constructor = targetType
            .GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .OrderByDescending(candidate => candidate.GetParameters().Length)
            .FirstOrDefault();

        if (constructor is null)
        {
            return None;
        }

        ParameterInfo[] parameters = constructor.GetParameters();

        object?[] arguments = parameters
            .Select(parameter =>
            {
                IConfigurationSection childSection = configuration.GetSection(parameter.Name!);

                var value = SectionExists(childSection)
                    ? BindValue(parameter.ParameterType, childSection)
                    : GetDefaultValue(parameter.ParameterType);
                return value.Match<object?>(() => null, found => found);
            })
            .ToArray();

        return constructor.Invoke(arguments).ToOption();
    }

    private static Option<object> GetDefaultValue(Type type) =>
        type.IsValueType ? Activator.CreateInstance(type).ToOption() : None;

    private static bool SectionExists(IConfiguration configuration)
    {
        return GetSectionValue(configuration).Match(() => false, _ => true) ||
               configuration.GetChildren().Any();
    }

    private static Option<string> GetSectionValue(IConfiguration configuration) =>
        configuration is IConfigurationSection section ? section.Value.ToOption() : None;
}