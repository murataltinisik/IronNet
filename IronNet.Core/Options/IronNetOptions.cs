using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IronNet.Core.Options;

/// <summary>
/// Options that can tell what is wrong with them. Checked once at startup
/// (ValidateOnStart), so a missing JWT secret or a zero worker count stops the
/// application with a clear message instead of failing on the first request.
/// </summary>
public interface IValidatedOptions
{
    /// <summary>Problems as "Property: what is wrong"; empty when the options are usable.</summary>
    IEnumerable<string> Validate();
}

/// <summary>Collects option problems with short, uniform messages.</summary>
public sealed class OptionErrors : List<string>
{
    public OptionErrors Required(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) Add($"{name}: is required.");
        return this;
    }

    public OptionErrors AtLeast(double value, double minimum, string name)
    {
        if (value < minimum) Add($"{name}: must be at least {minimum} (is {value}).");
        return this;
    }

    public OptionErrors Between(double value, double minimum, double maximum, string name)
    {
        if (value < minimum || value > maximum) Add($"{name}: must be between {minimum} and {maximum} (is {value}).");
        return this;
    }

    /// <summary>Adds <paramref name="message"/> when <paramref name="failed"/> is true.</summary>
    public OptionErrors When(bool failed, string message)
    {
        if (failed) Add(message);
        return this;
    }
}

/// <summary>
/// An options type and the configuration section it is bound from, recorded by
/// AddIronNetOptions. Runtime settings use it to check a new value against the
/// options it changes before saving it.
/// </summary>
public sealed record IronNetOptionSection(Type OptionsType, string Section);

public static class IronNetOptionsExtensions
{
    /// <summary>
    /// Binds <typeparamref name="T"/> from <paramref name="section"/> and, when
    /// it implements <see cref="IValidatedOptions"/>, validates it when the host
    /// starts. All problems of all IronNet options are reported together, each
    /// prefixed with its configuration path ("IronNet:Services:Jwt:Secret: is required.").
    /// </summary>
    public static OptionsBuilder<T> AddIronNetOptions<T>(this IServiceCollection services, IConfiguration? configuration, string section)
        where T : class
    {
        OptionsBuilder<T> builder = services.AddOptions<T>();
        if (configuration is not null) builder.Bind(configuration.GetSection(section));
        services.AddSingleton(new IronNetOptionSection(typeof(T), section));

        if (typeof(IValidatedOptions).IsAssignableFrom(typeof(T)))
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<T>>(new SectionValidator<T>(section)));
            builder.ValidateOnStart();
        }
        return builder;
    }

    private sealed class SectionValidator<T>(string section) : IValidateOptions<T> where T : class
    {
        public ValidateOptionsResult Validate(string? name, T options)
        {
            string[] errors = ((IValidatedOptions)options).Validate().Select(e => $"{section}:{e}").ToArray();
            return errors.Length == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }
    }
}
