using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using pop3_forwarder;

var builder = Host.CreateApplicationBuilder(args);

// Configure logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddConfiguration(builder.Configuration.GetSection("Logging"));

builder.Services.AddSingleton<SpamRepository>();
builder.Services.AddHostedService<EmailForwarderService>();
builder.Services.AddHostedService<WeeklyDigestService>();
builder.Services.AddHostedService<MonthlyCleanupService>();

var host = builder.Build();

// Initialize the database before starting services
var spamRepo = host.Services.GetRequiredService<SpamRepository>();
await spamRepo.InitializeAsync();

await host.RunAsync();