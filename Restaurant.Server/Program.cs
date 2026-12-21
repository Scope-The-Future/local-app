using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Npgsql;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Infrastructure.Persistence.Seed;
using Restaurant.Server.Sync;
using Restaurant.Server.Hubs;
using Restaurant.Server.Services;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("PostgresConnection")!));

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .AddControllersAsServices();

builder.Services.AddSignalR();

builder.Services.AddSingleton<OrderHubNotifier>();
builder.Services.AddSingleton<IOrderHubNotifier>(sp =>
    new OrderHubNotifierWithSync(
        sp.GetRequiredService<OrderHubNotifier>(),
        sp.GetRequiredService<IServiceScopeFactory>(),
        sp.GetRequiredService<GatewayConnection>(),
        sp.GetRequiredService<SyncState>(),
        sp.GetRequiredService<ILogger<OrderHubNotifierWithSync>>()));

builder.Services.AddSingleton<BookingHubNotifier>();
builder.Services.AddSingleton<IBookingHubNotifier>(sp =>
    new BookingHubNotifierWithSync(
        sp.GetRequiredService<BookingHubNotifier>(),
        sp.GetRequiredService<IServiceScopeFactory>(),
        sp.GetRequiredService<GatewayConnection>(),
        sp.GetRequiredService<ILogger<BookingHubNotifierWithSync>>()));

builder.Services.AddSingleton<IDishImageStore>(sp => new DishImageStoreWithCloudUpload(
    new LocalDishImageStore(
        sp.GetRequiredService<IConfiguration>(),
        sp.GetRequiredService<ILogger<LocalDishImageStore>>()),
    sp.GetRequiredService<DishImageUploadSender>(),
    sp.GetRequiredService<ILogger<DishImageStoreWithCloudUpload>>()));


builder.Services.AddSingleton<DishImageUploadSender>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DishImageUploadSender>());


builder.Services.AddCors(o => o.AddPolicy("HubClient", b =>
    b.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Restaurant API",
        Version = "v1",
        Description = "API локальной точки"
    });
});

builder.Services.Configure<SyncOptions>(builder.Configuration.GetSection(SyncOptions.SectionName));
builder.Services.AddHttpClient("fleet", c =>
{
    c.Timeout = TimeSpan.FromSeconds(
        builder.Configuration.GetValue<int>($"{SyncOptions.SectionName}:HttpTimeoutSec", 30));
});



builder.Services.AddSingleton<SyncState>();
builder.Services.AddSingleton<LocalApi>();
builder.Services.AddSingleton<SyncRequestDispatcher>();
builder.Services.AddSingleton<GatewayConnection>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<GatewayConnection>());
builder.Services.AddSingleton<OutboxSender>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OutboxSender>());

builder.Services.AddHostedService<ServicePublisher>();

var app = builder.Build();

app.UseCors("HubClient");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Restaurant API V1");
        c.RoutePrefix = "swagger";
    });
}
app.MapGet("/dbcheck", (AppDbContext context) => context.Menus.Count());

var stoppingToken = app.Lifetime.ApplicationStopping;

for (int attempt = 0; ; attempt++)
{
    try
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.MigrateAsync(stoppingToken);

        if (!await db.Menus.AnyAsync(stoppingToken))
            await db.SeedAsync(stoppingToken);

        await db.SeedPointAsync(stoppingToken);

        app.Logger.LogInformation("DB migrated and seeded (attempt {Attempt}).", attempt);
        break;
    }
    catch (NpgsqlException ex) when (attempt < 5 && ex.IsTransient)
    {
        var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt));
        app.Logger.LogWarning(ex,
            "Transient DB error on attempt {Attempt}; retry in {Delay}s.",
            attempt, delay.TotalSeconds);
        await Task.Delay(delay, stoppingToken);
    }
}

app.MapControllers();
app.MapHub<OrderHub>("/hubs/orders");
app.MapHub<BookingHub>("/hubs/tables");

app.Run();
