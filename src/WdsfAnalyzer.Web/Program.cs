using System.Net;
using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.DataProtection;
using WdsfAnalyzer.Core;
using WdsfAnalyzer.Web;

var builder = WebApplication.CreateBuilder(args);
var ingressTerminatesHttps = builder.Configuration.GetValue<bool>("Ingress:TerminatesHttps");

builder.Services.AddRazorPages();
if (ingressTerminatesHttps)
{
    builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
}

builder.Services.AddHealthChecks();
builder.Services.AddSingleton<WdsfProfileParser>();
builder.Services.AddSingleton<WdsfResultsParser>();
builder.Services.AddSingleton<WdsfMarksParser>();
builder.Services.AddSingleton<WdsfFinalParser>();
builder.Services.AddSingleton<WdsfScoresParser>();
builder.Services.AddSingleton<WdsfCoupleParser>();
var storageServiceUri = builder.Configuration["Storage:ServiceUri"];
if (!string.IsNullOrEmpty(storageServiceUri))
{
    var serviceUri = new Uri(storageServiceUri, UriKind.Absolute);
    var clientId = builder.Configuration["Storage:ManagedIdentityClientId"];
    TokenCredential credential = string.IsNullOrWhiteSpace(clientId)
        ? new DefaultAzureCredential()
        : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId));
    var blobService = new BlobServiceClient(serviceUri, credential);
    var cacheContainer = blobService.GetBlobContainerClient(builder.Configuration["Storage:ContainerName"] ?? "cache");
    builder.Services.AddSingleton<IWdsfPageCache>(new BlobWdsfPageCache(cacheContainer));
    builder.Services.AddSingleton<IWdsfAnalysisCache>(new BlobWdsfAnalysisCache(cacheContainer));

    if (builder.Configuration["Storage:DataProtectionContainerName"] is { Length: > 0 } keyContainerName)
    {
        var keyContainer = blobService.GetBlobContainerClient(keyContainerName);
        builder.Services.AddDataProtection()
            .SetApplicationName("WdsfAnalyzer")
            .PersistKeysToAzureBlobStorage(keyContainer.GetBlobClient("keys.xml"));
    }
}
else
{
    var cachePath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "cache");
    builder.Services.AddSingleton<IWdsfPageCache>(new FileWdsfPageCache(cachePath));
    builder.Services.AddSingleton<IWdsfAnalysisCache>(new FileWdsfAnalysisCache(cachePath));
}
builder.Services.AddSingleton<WdsfAnalysisSource>(services =>
{
    var handler = new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        CookieContainer = new CookieContainer()
    };
    var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("WdsfJudgeDeviationAnalyzer/0.1 (+local analytical tool)");
    return new WdsfAnalysisSource(
        client,
        services.GetRequiredService<WdsfProfileParser>(),
        services.GetRequiredService<WdsfResultsParser>(),
        services.GetRequiredService<WdsfMarksParser>(),
        services.GetRequiredService<WdsfFinalParser>(),
        services.GetRequiredService<WdsfScoresParser>(),
        services.GetRequiredService<WdsfCoupleParser>(),
        services.GetRequiredService<IWdsfPageCache>());
});
builder.Services.AddSingleton<IWdsfAnalysisSource>(services =>
    new CachedWdsfAnalysisSource(
        services.GetRequiredService<WdsfAnalysisSource>(),
        services.GetRequiredService<IWdsfAnalysisCache>()));
builder.Services.AddSingleton<IWdsfAthleteLookup>(services => services.GetRequiredService<WdsfAnalysisSource>());
builder.Services.AddSingleton(services => services.GetRequiredService<WdsfAnalysisSource>().CompetitionStandings);

var app = builder.Build();

if (ingressTerminatesHttps)
{
    // Container Apps enforces HTTPS externally. Do not trust client-supplied forwarding headers.
    app.Use((context, next) =>
    {
        context.Request.Scheme = "https";
        return next(context);
    });
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

if (!ingressTerminatesHttps)
{
    app.UseHttpsRedirection();
}

app.UseRouting();

app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
