using Acheve.Application.StateHolder;
using Acheve.Application.StateHolder.Handlers;
using Acheve.Application.StateHolder.Services;
using Acheve.Common.Consumption;
using Acheve.Common.Health;
using Acheve.Common.Messages;
using Acheve.Common.Shared;
using Npgsql;
using Rebus.Config;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// /health fails while the broker or the database can't be reached.
builder.AddRabbitMqHealthCheck();
builder.AddPostgresHealthCheck(Constants.Resources.StateHolderDatabase);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<State>();
builder.Services.AddSingleton<StateMetrics>();

// The states are also kept in PostgreSQL. StateMaintenance loads them at startup and forgets the cases
// that finished long ago (State:Retention).
builder.Services.AddSingleton(NpgsqlDataSource.Create(
    builder.Configuration.GetRequiredConnectionString(Constants.Resources.StateHolderDatabase)));
builder.Services.AddSingleton<ICaseStateStore, PostgresCaseStateStore>();
builder.Services.AddHostedService<StateMaintenance>();

// Answers the queries: from memory for a finished case, from the database for the rest.
builder.Services.AddSingleton<CaseLookup>();

builder.Services.AddGrpc();

// Automatically register all handlers from the assembly of a given type...
builder.Services.AutoRegisterHandlersFromAssemblyOf<EstimationStateChangedHandler>();

builder.Services.AddRebus(configure => configure
    .Options(o =>
    {
        o.LogPipeline(verbose: true);
        o.EnableDiagnosticSources();
    })
    .Transport(t => t.UseRabbitMq(
        builder.Configuration.GetMessagingConnectionString(),
        Constants.Queues.StateHolder)
        .Prefetch(Constants.Queues.Prefetch)),
    // The process manager publishes the state changes. Subscribing binds this queue to the event's topic in
    // RabbitMQ; the binding stays, but a change published before the first subscription goes nowhere.
    // The web server starts listening after this, so /health doesn't answer before the subscription is made.
    onCreated: bus => bus.Subscribe<EstimationStateChanged>());

// Pause and resume taking messages at run time (/consumption).
builder.AddConsumption();

var app = builder.Build();

// Nothing else depends on the gauges, so create them here.
app.Services.GetRequiredService<StateMetrics>();

app.MapDefaultEndpoints();

app.MapGrpcService<StateService>();

app.UseConsumption();

app.MapGet("/", () => "Communication with gRPC endpoints must be made through a gRPC client. To learn how to create a client, visit: https://go.microsoft.com/fwlink/?linkid=2086909");

app.Run();
