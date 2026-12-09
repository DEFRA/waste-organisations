using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Defra.WasteOrganisations.Api.Tests;

public class StartupTests(ApiWebApplicationFactory factory) : IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public void WhenFaultOnStartup_ShouldThrow()
    {
        var builder = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services => services.AddHostedService<FaultyStartupService>());
        });

        var act = () => builder.CreateClient();

        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void WhenStarted_ShouldGiveALondonClock()
    {
        factory.Services.GetRequiredService<ILondonClock>().Should().BeOfType<LondonClock>();
    }

    [Fact]
    public void WhenStarted_ShouldResolveTheLondonClockOnce()
    {
        var resolutions = 0;
        var builder = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
                services.AddSingleton<ILondonClock>(serviceProvider =>
                {
                    resolutions++;
                    return new LondonClock(serviceProvider.GetRequiredService<TimeProvider>());
                })
            );
        });

        builder.CreateClient();

        resolutions.Should().Be(1);
    }

    public class FaultyStartupService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Simulated startup crash");

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
