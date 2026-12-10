using System.Reflection;

namespace CodeDesignPlus.Net.Core.Extensions;

/// <summary>
/// Provides extension methods for the <see cref="Assembly"/> class.
/// </summary>
public static class AssemblyExtensions
{
    /// <summary>
    /// Gets the types of the assembly that can be loaded, skipping the ones whose dependencies are missing.
    /// </summary>
    /// <param name="assembly">The assembly to get the types from.</param>
    /// <returns>The types of the assembly that were loaded.</returns>
    /// <remarks>
    /// Every scan of the assemblies of the application domain must use this method instead of
    /// <see cref="Assembly.GetTypes"/>. The domain may hold an assembly whose dependencies are not deployed: a source
    /// generator brings Roslyn only at build time, yet its assembly can be loaded at runtime when a library reads one
    /// of its attributes. <see cref="Assembly.GetTypes"/> then throws <see cref="ReflectionTypeLoadException"/> and
    /// the whole scan fails, although the types being looked for live in other assemblies. Only that exception is
    /// handled: any other error is a real failure and is not hidden.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="assembly"/> is <c>null</c>.</exception>
    public static IEnumerable<Type> GetLoadableTypes(this Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null).Select(type => type!);
        }
    }

    /// <summary>
    /// Gets the types of every assembly that can be loaded, skipping the ones whose dependencies are missing.
    /// </summary>
    /// <param name="assemblies">The assemblies to get the types from.</param>
    /// <returns>The types of all the assemblies that were loaded.</returns>
    /// <remarks>See <see cref="GetLoadableTypes(Assembly)"/>.</remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="assemblies"/> is <c>null</c>.</exception>
    public static IEnumerable<Type> GetLoadableTypes(this IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        return assemblies.SelectMany(assembly => assembly.GetLoadableTypes());
    }
}
