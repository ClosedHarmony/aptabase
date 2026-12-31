using Aptabase.IntegrationTests.Clients;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Aptabase.IntegrationTests;

public class IntegrationTestsFixture : IAsyncLifetime, IDisposable
{
    private readonly CustomWebApplicationFactory<Program> _factory;
    public AccountClient UserA { get; private set; } = null!;
    public AccountClient UserB { get; private set; } = null!;

    public IntegrationTestsFixture()
    {
        _factory = new CustomWebApplicationFactory<Program>();
        if (Environment.GetEnvironmentVariable("RASP_LIVE_DIR") is not null)
            _factory.UseKestrel(options => options.ListenAnyIP(3000));
    }

    public HttpClient CreateClient()
    {
        var opts = new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        };
        if (Environment.GetEnvironmentVariable("RASP_LIVE_DIR") is not null)
        {
            _ = _factory.Services;
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
                { BaseAddress = new Uri("http://localhost:3000") };
        }
        return _factory.CreateClient(opts);
    }

    public T GetService<T>() where T : notnull
    {
        return _factory.Services.GetRequiredService<T>();
    }

    public T GetHostedService<T>() where T : notnull
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetServices<IHostedService>().OfType<T>().Single();
    }

    public void Dispose()
    {
        _factory.Dispose();
    }

    public async Task InitializeAsync()
    {
        UserA = new AccountClient(CreateClient());
        await UserA.CreateAccount("Jon Snow", $"jon.snow.{Guid.NewGuid()}@got.com");

        UserB = new AccountClient(CreateClient());
        await UserB.CreateAccount("Arya Stark", $"arya.stark.{Guid.NewGuid()}@got.com");
    }

    public Task DisposeAsync()
    {
        return Task.CompletedTask;
    }
}


[CollectionDefinition("Integration Tests")]
public class IntegrationTests : ICollectionFixture<IntegrationTestsFixture>
{
    
}
