var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();          // tracing, health, discovery, retries
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();
app.UseExceptionHandler();
app.MapOpenApi();

app.MapGet("/", () => "Shopping Agent (Aspire).");

app.MapDefaultEndpoints();             // /health and /alive
app.Run();

