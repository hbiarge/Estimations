using Acheve.Application.ImageDownloads.Handlers;
using Acheve.Common.Consumption;
using Acheve.Common.Health;
using Acheve.Common.Messages;
using Acheve.Common.Resilience;
using Acheve.Common.Shared;
using Rebus.Config;
using Rebus.DataBus.FileSystem;
using Rebus.Routing.TypeBased;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// /health fails while the broker can't be reached.
builder.AddRabbitMqHealthCheck();

// The image URLs come from the customer: the client can't reach our own network (OutboundAddressGuard).
builder.Services.AddHttpClient("images")
    .ConfigurePrimaryHttpMessageHandler(() => OutboundAddressGuard.CreateHandler(builder.Configuration))
    .WithPeerService(Constants.Resources.ExternalImages)
    .AddSwitchableResilienceHandler();

// Automatically register all handlers from the assembly of a given type...
builder.Services.AutoRegisterHandlersFromAssemblyOf<DownloadImageHandler>();

builder.Services.AddRebus(configure => configure
    .Options(o =>
    {
        o.LogPipeline(verbose: true);
        o.EnableDiagnosticSources();
    })
    .DataBus(d => d.StoreInFileSystem(builder.Configuration.GetStoragePath(Constants.Storage.DataBus)))
    .Transport(t => t.UseRabbitMq(
        builder.Configuration.GetMessagingConnectionString(),
        Constants.Queues.ImageDownloads)
        .Prefetch(Constants.Queues.Prefetch))
    .Routing(r => r.TypeBased()
        .Map<ImageDownloaded>(Constants.Queues.ProcessManager)
        .Map<UnableToDownloadImage>(Constants.Queues.ProcessManager)));

// Retries, hedging, circuit breaker and timeouts of the HttpClient above, switched at run time (/resilience).
builder.AddResilience();

// Pause and resume taking messages at run time (/consumption).
builder.AddConsumption();

// A web app only for the health checks and the /resilience endpoints; the work comes from the queue.
var app = builder.Build();

app.MapDefaultEndpoints();

app.UseResilience();

app.UseConsumption();

app.Run();
