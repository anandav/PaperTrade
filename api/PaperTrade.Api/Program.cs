using System.Net;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.DataProviders;
using PaperTrade.Api.Endpoints;
using PaperTrade.Api.Import;

var envFile = DotEnv.Load(Directory.GetCurrentDirectory());

using var bootLoggerFactory = LoggerFactory.Create(logging =>
{
    logging.ClearProviders();
    logging.AddSimpleConsole(o =>
    {
        o.SingleLine = true;
        o.TimestampFormat = "dd-MMM-yyyy HH:mm:ss.fff ";
    });
    logging.SetMinimumLevel(LogLevels.ToLogLevel(Environment.GetEnvironmentVariable("LOG_LEVEL")));
});
var bootLogger = bootLoggerFactory.CreateLogger("PaperTrade.Api");

AppConfig config;
MongoContext mongo;
try
{
    if (envFile is not null)
    {
        bootLogger.LogInformation("Loaded environment file {File}", envFile);
    }
    config = await new ConfigLoader(bootLogger).InitializeAsync();
    if (string.IsNullOrEmpty(config.DbConnectionString))
    {
        bootLogger.LogError("Empty connection string!");
        throw new InvalidOperationException("Database connection string not provided");
    }
    mongo = new MongoContext(config);
}
catch (Exception ex)
{
    bootLogger.LogError(ex, "Failed to start server");
    return 1;
}

var logLevel = LogLevels.Normalize(config.LogLevel);
bootLogger.LogInformation("port: {Port}", config.Port);
bootLogger.LogInformation("enable_dataapi: {EnableDataApi}", config.EnableDataApi);
bootLogger.LogInformation("conn_string: {State}", string.IsNullOrEmpty(config.DbConnectionString) ? "Not Provided" : "Provided");
bootLogger.LogInformation("jwt_secret: {State}", string.IsNullOrEmpty(config.JwtSecret) ? "Not Provided" : "Provided");
bootLogger.LogInformation("log_level: {Level}", logLevel);

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.TimestampFormat = "dd-MMM-yyyy HH:mm:ss.fff ";
});
builder.Logging.SetMinimumLevel(LogLevels.ToLogLevel(logLevel));
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.ListenAnyIP(config.Port);
});

builder.Services.AddSingleton(config);
builder.Services.AddSingleton(mongo);
builder.Services.AddSingleton<MasterDataContext>();
builder.Services.AddSingleton<MasterDataService>();
builder.Services.AddSingleton<TtlCache>();
builder.Services.AddSingleton<NseClient>();
builder.Services.AddSingleton<EquityQuotes>();
builder.Services.AddSingleton<NseProvider>();
builder.Services.AddHttpClient("cboe", client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
builder.Services.AddHttpClient("graph", client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
builder.Services.AddHttpClient("docintel", client => client.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
builder.Services.AddHttpClient("openai", client => client.Timeout = TimeSpan.FromSeconds(120))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
builder.Services.AddSingleton<CboeProvider>();
builder.Services.AddSingleton<IMsalAuthService, MsalAuthService>();
builder.Services.AddSingleton<IGraphProfileClient, GraphProfileClient>();
builder.Services.AddSingleton<IAuthUserStore, MongoAuthUserStore>();
builder.Services.AddSingleton<ICognitiveTokenProvider, AzureCognitiveTokenProvider>();
builder.Services.AddSingleton<IDocIntelClient, DocIntelClient>();
builder.Services.AddSingleton<IDocReader, DocReader>();
builder.Services.AddSingleton<IAiClient, AiClient>();
builder.Services.AddSingleton<CommonRepository>();
builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));
builder.Services.AddNodeJwt(config);

var app = builder.Build();

app.UseMiddleware<ErrorHandlingMiddleware>();
app.UseMiddleware<NodeCorsMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseApiDocs();
app.UseMiddleware<AuthGateMiddleware>();
app.UseDataDisabledGate(config);

app.UseRouting();
app.Use((context, next) =>
{
    if (context.GetEndpoint()?.DisplayName == "405 HTTP Method Not Supported")
    {
        context.SetEndpoint(null);
    }
    return next(context);
});

app.MapGet("/", () => Results.Redirect("/api-docs"));
app.MapHealthEndpoints();
app.MapAuthEndpoints();
app.MapStrategyEndpoints();
app.MapPortfolioEndpoints();
app.MapTradeEndpoints();
app.MapSplitPlanEndpoints();
app.MapImportEndpoints();
if (config.EnableDataApi)
{
    app.MapDataEndpoints();
}

app.UseEndpoints(_ => { });

app.Run(_ => throw new ApiException(StatusCodes.Status404NotFound, "Not Found"));

static async Task WarmMongoAsync(MongoContext mongoContext, ILogger logger, CancellationToken cancellationToken)
{
    try
    {
        await mongoContext.PingAsync(cancellationToken);
        logger.LogInformation("MongoDB connected");
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "MongoDB connection check failed");
    }
}

static async Task WarmMasterDataAsync(MasterDataService masterDataService, ILogger logger, CancellationToken cancellationToken)
{
    try
    {
        await masterDataService.StartAsync(cancellationToken);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Master data warmup failed");
    }
}

var masterData = app.Services.GetRequiredService<MasterDataService>();
app.Lifetime.ApplicationStarted.Register(() =>
{
    app.Logger.LogInformation("Service Started on port {Port}", config.Port);
    app.Logger.LogInformation("Environment: {Environment}", config.NodeEnv);
    _ = WarmMongoAsync(mongo, app.Logger, app.Lifetime.ApplicationStopping);
    _ = WarmMasterDataAsync(masterData, app.Logger, app.Lifetime.ApplicationStopping);
});

await app.RunAsync();
return 0;
