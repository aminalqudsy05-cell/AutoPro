using System.Globalization;
using AutoPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var defaultCulture = CultureInfo.GetCultureInfo("ar-YE");
CultureInfo.DefaultThreadCurrentCulture = defaultCulture;
CultureInfo.DefaultThreadCurrentUICulture = defaultCulture;

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<AutoProDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("AutoPro")));

builder.Services.AddCors(options =>
{
    options.AddPolicy("DesktopClients", policy =>
        policy.AllowAnyHeader().AllowAnyMethod().SetIsOriginAllowed(_ => true));
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseCors("DesktopClients");

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Ok(new
{
    application = "AUTO PRO",
    status = "running",
    culture = "ar-YE",
    currency = "YER"
}));

app.Run();

public partial class Program;
