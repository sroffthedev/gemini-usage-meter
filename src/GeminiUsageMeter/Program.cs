using GeminiUsageMeter;
using GeminiUsageMeter.Services;
using MacroDeck.Plugin.Hosting;
using MacroDeck.Plugin.Serilog;
using Microsoft.Extensions.DependencyInjection;

var builder = MacroDeckPlugin.CreatePlugin(args)
	.UseMacroDeckLogging()
	.UseLocalization(Strings.LocalizationCatalog);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IAgyCliReader, AgyCliReader>();
builder.Services.AddSingleton<QuotaMonitorService>();

var plugin = builder
	.RegisterIntegration<PluginIntegration>()
	.Build();

await plugin.RunAsync();
