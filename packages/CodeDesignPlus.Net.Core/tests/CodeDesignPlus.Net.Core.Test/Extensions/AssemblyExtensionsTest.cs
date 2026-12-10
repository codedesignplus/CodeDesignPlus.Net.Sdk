using System.Reflection;

namespace CodeDesignPlus.Net.Core.Test.Extensions;

public class AssemblyExtensionsTest
{
    [Fact]
    public void GetLoadableTypes_AssemblyLoads_ReturnsAllTypes()
    {
        // Arrange
        var assembly = new FakeAssembly(() => [typeof(string), typeof(int)]);

        // Act
        var types = assembly.GetLoadableTypes();

        // Assert
        Assert.Equal([typeof(string), typeof(int)], types);
    }

    [Fact]
    public void GetLoadableTypes_ReflectionTypeLoadException_ReturnsTheTypesThatLoaded()
    {
        // Arrange
        var assembly = new FakeAssembly(() => throw new ReflectionTypeLoadException(
            [typeof(string), null, typeof(int)],
            [new FileNotFoundException("Could not load file or assembly 'Microsoft.CodeAnalysis, Version=5.0.0.0'.")]));

        // Act
        var types = assembly.GetLoadableTypes();

        // Assert
        Assert.Equal([typeof(string), typeof(int)], types);
    }

    [Fact]
    public void GetLoadableTypes_OtherException_IsNotHidden()
    {
        // Arrange
        var assembly = new FakeAssembly(() => throw new InvalidOperationException("Unexpected failure."));

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => assembly.GetLoadableTypes());
    }

    [Fact]
    public void GetLoadableTypes_NullAssembly_ThrowsArgumentNullException()
    {
        // Arrange
        Assembly assembly = null!;

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => assembly.GetLoadableTypes());
    }

    [Fact]
    public void GetLoadableTypes_Assemblies_SkipsOnlyTheTypesThatFail()
    {
        // Arrange
        var assemblies = new Assembly[]
        {
            new FakeAssembly(() => [typeof(string)]),
            new FakeAssembly(() => throw new ReflectionTypeLoadException([null, typeof(int)], [new FileNotFoundException()])),
            new FakeAssembly(() => [typeof(Guid)])
        };

        // Act
        var types = assemblies.GetLoadableTypes().ToList();

        // Assert
        Assert.Equal([typeof(string), typeof(int), typeof(Guid)], types);
    }

    [Fact]
    public void GetLoadableTypes_NullAssemblies_ThrowsArgumentNullException()
    {
        // Arrange
        IEnumerable<Assembly> assemblies = null!;

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => assemblies.GetLoadableTypes());
    }

    private sealed class FakeAssembly(Func<Type[]> getTypes) : Assembly
    {
        public override Type[] GetTypes() => getTypes();
    }
}
