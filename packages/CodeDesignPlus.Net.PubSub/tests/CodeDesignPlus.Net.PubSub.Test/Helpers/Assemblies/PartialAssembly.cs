using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

namespace CodeDesignPlus.Net.PubSub.Test.Helpers.Assemblies;

/// <summary>
/// Loads into the application domain an assembly whose <see cref="Assembly.GetTypes"/> throws
/// <see cref="ReflectionTypeLoadException"/>, as it happens with a source generator whose Roslyn dependency is not
/// deployed.
/// </summary>
/// <remarks>
/// Two assemblies are emitted to disk: a dependency with a base class, and the partial assembly with one class that
/// derives from it and one class that does not. The dependency is kept out of the folder of the partial assembly, so
/// the runtime cannot resolve it: the first class cannot be loaded and the second one can.
/// </remarks>
public static class PartialAssembly
{
    private static readonly Lazy<Assembly> Instance = new(Create);

    /// <summary>
    /// The full name of the class of the partial assembly that can be loaded.
    /// </summary>
    public const string LoadableTypeName = "CodeDesignPlus.Net.PubSub.Test.Partial.LoadableType";

    /// <summary>
    /// Loads the partial assembly once per process and returns it.
    /// </summary>
    /// <returns>The partial assembly, already loaded in the application domain.</returns>
    public static Assembly Load() => Instance.Value;

    private static Assembly Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "cdp-partial-assembly", Guid.NewGuid().ToString("N"));
        var dependencyFolder = Directory.CreateDirectory(Path.Combine(root, "dependency")).FullName;
        var partialFolder = Directory.CreateDirectory(Path.Combine(root, "partial")).FullName;

        var dependencyName = $"CodeDesignPlus.Net.PubSub.Test.Missing.{Guid.NewGuid():N}";
        var dependencyPath = Path.Combine(dependencyFolder, $"{dependencyName}.dll");

        var dependency = new PersistedAssemblyBuilder(new AssemblyName(dependencyName), typeof(object).Assembly);
        var dependencyModule = dependency.DefineDynamicModule(dependencyName);
        dependencyModule.DefineType($"{dependencyName}.MissingBase", TypeAttributes.Public | TypeAttributes.Class).CreateType();
        dependency.Save(dependencyPath);

        // The dependency is loaded in an isolated context only to be referenced; the default context never sees it.
        var isolated = new AssemblyLoadContext(dependencyName, isCollectible: true);
        var missingBase = isolated.LoadFromAssemblyPath(dependencyPath).GetType($"{dependencyName}.MissingBase", throwOnError: true)!;

        var partialName = $"CodeDesignPlus.Net.PubSub.Test.Partial.{Guid.NewGuid():N}";
        var partialPath = Path.Combine(partialFolder, $"{partialName}.dll");

        var partial = new PersistedAssemblyBuilder(new AssemblyName(partialName), typeof(object).Assembly);
        var partialModule = partial.DefineDynamicModule(partialName);
        partialModule.DefineType("CodeDesignPlus.Net.PubSub.Test.Partial.BrokenType", TypeAttributes.Public | TypeAttributes.Class, missingBase).CreateType();
        partialModule.DefineType(LoadableTypeName, TypeAttributes.Public | TypeAttributes.Class).CreateType();
        partial.Save(partialPath);

        isolated.Unload();

        return Assembly.LoadFrom(partialPath);
    }
}
