using System.Text.Json;
using LinkStorage.Web.Data;
using LinkStorage.Web.Endpoints;
using LinkStorage.Web.Options;
using LinkStorage.Web.Services;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile("profession-schemas.json", optional: false, reloadOnChange: true);

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<ILinkSearch, LinkSearch>();
builder.Services.AddScoped<IPersonSearch, PersonSearch>();
builder.Services.AddScoped<IPersonFilter, PersonFilter>();
builder.Services.AddScoped<IPersonValidationService, PersonValidationService>();
builder.Services.AddScoped<PhotoFileStore>();
builder.Services.AddScoped(typeof(NamedEntityService<>));
builder.Services.Configure<UploadOptions>(builder.Configuration.GetSection(UploadOptions.SectionName));
builder.Services.AddOptions<ProfessionSchemas>()
    .Bind(builder.Configuration.GetSection("Professions"));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
    if (builder.Configuration.GetValue("SeedSampleData", false))
    {
        await DbSeeder.SeedAsync(db);
    }
}

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, message) = exception switch
    {
        BadRequestException ex => (StatusCodes.Status400BadRequest, ex.Message),
        InvalidOperationException ex => (StatusCodes.Status400BadRequest, ex.Message),
        ConflictException ex => (StatusCodes.Status409Conflict, ex.Message),
        KeyNotFoundException => (StatusCodes.Status404NotFound, "Resource not found."),
        DbUpdateException => (StatusCodes.Status409Conflict, "The resource is still in use."),
        _ => (StatusCodes.Status500InternalServerError, "Unexpected error.")
    };

    context.Response.StatusCode = status;
    context.Response.ContentType = "application/json";
    await context.Response.WriteAsJsonAsync(new { error = message }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}));

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapLinkEndpoints();
app.MapPersonEndpoints();
app.MapProfessionEndpoints();
app.MapTaxonomyEndpoints();
app.MapReadingListEndpoints();
app.MapSearchEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program { }
