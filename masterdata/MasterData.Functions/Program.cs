using MasterData.Functions;
using MasterData.Functions.Nse;
using MasterData.Functions.Storage;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;

var builder = FunctionsApplication.CreateBuilder(args);

builder.Services.AddSingleton(_ => MasterDataSettings.FromEnvironment());
builder.Services.AddSingleton<IMongoClient>(sp => new MongoClient(sp.GetRequiredService<MasterDataSettings>().ConnectionString));
builder.Services.AddSingleton<MasterDataStore>();
builder.Services.AddSingleton<NseClient>();
builder.Services.AddSingleton<Sources>();
builder.Services.AddSingleton<MasterDataRefresher>();

builder.Build().Run();
