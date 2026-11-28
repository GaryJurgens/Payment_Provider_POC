using AcmeStub.Endpoints;
using AcmeStub.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient();
builder.Services.AddSingleton(_ => StubOptions.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton<StubTransactionStore>();
builder.Services.AddSingleton<StubCallbackSender>();

var app = builder.Build();

app.MapAcmeGatewayEndpoints();
app.MapStubControlEndpoints();

app.Run();
