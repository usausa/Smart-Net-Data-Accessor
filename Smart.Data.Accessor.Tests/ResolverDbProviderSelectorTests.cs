namespace Smart.Data.Accessor.Tests;

using Smart.Data.Accessor.Resolver;
using Smart.Mock.Data;
using Smart.Resolver;

// ResolverDbProviderSelector を直接検証する。Pattern B + [Provider("name")] の選択経路では生成コードが
// providerSelector.GetProvider("name") を呼び、これが Smart.Resolver の keyed IDbProvider を解決する。
// 既存 ResolverIntegrationTests は [Provider] 無しの ProviderAccessor なのでこの経路を通らない。
public sealed class ResolverDbProviderSelectorTests
{
    [Fact]
    public void GetProviderResolvesKeyedProviderByName()
    {
        var provider = new DelegateDbProvider(static () => new MockDbConnection());

        var config = new ResolverConfig();
        config.Bind<IDbProvider>().ToConstant(provider).Keyed("main");
        using var resolver = config.ToResolver();

        var selector = new ResolverDbProviderSelector(resolver);

        Assert.Same(provider, selector.GetProvider("main"));
    }

    [Fact]
    public void GetProviderThrowsForUnknownName()
    {
        var config = new ResolverConfig();
        config.Bind<IDbProvider>().ToConstant(new DelegateDbProvider(static () => new MockDbConnection())).Keyed("main");
        using var resolver = config.ToResolver();

        var selector = new ResolverDbProviderSelector(resolver);

        var exception = Assert.Throws<KeyNotFoundException>(() => selector.GetProvider("typo"));
        Assert.Equal("Provider not found. name=[typo]", exception.Message);
    }
}
