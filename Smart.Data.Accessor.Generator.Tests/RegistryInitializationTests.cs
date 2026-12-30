namespace Smart.Data.Accessor.Generator.Tests;

using System.Reflection;

public sealed class RegistryInitializationTests
{
    [Fact]
    public void CreateRunsModuleInitializerOfUntouchedAssembly()
    {
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            namespace Untouched;

            public sealed class Plain
            {
            }

            [DataAccessor]
            public sealed partial class Accessor
            {
                [Execute]
                public partial int Run(DbConnection con);
            }
            """;

        var (driver, compilation) = GeneratorTestHelper.CreateTrackingDriver(source, ("Accessor.Run", "delete from Data"));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        using var stream = new MemoryStream();
        var emit = output.WithAssemblyName("Untouched").Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emit.Success);
        var assembly = Assembly.Load(stream.ToArray());
        var type = assembly.GetType("Untouched.Accessor")!;
        var provider = new EmptyServiceProvider();

        Assert.DoesNotContain(type, DataAccessorRegistry.RegisteredServiceTypes);
        Assert.IsType(type, DataAccessorRegistry.Create(type, provider));
        Assert.Throws<InvalidOperationException>(() => DataAccessorRegistry.Create(assembly.GetType("Untouched.Plain")!, provider));
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
