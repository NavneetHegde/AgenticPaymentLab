using AgenticPaymentLab.Contracts;
using Microsoft.OpenApi;
using System.Collections.Concurrent;


var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();          // tracing, health, discovery, retries
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi(o => o.OpenApiVersion = OpenApiSpecVersion.OpenApi3_2);

var app = builder.Build();
app.UseExceptionHandler();
app.MapOpenApi();

app.MapGet("/",() => "Merchant");

app.MapDefaultEndpoints();             // /health and /alive
app.Run();
