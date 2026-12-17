using SpotMatch.Enrichment.Worker;

var builder = Host.CreateApplicationBuilder(args);
EnrichmentWorkerHost.Configure(builder);

var host = builder.Build();
await host.RunAsync();
