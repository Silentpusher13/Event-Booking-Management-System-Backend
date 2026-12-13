using System.Text.Json.Serialization;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.Repositories;
using EventBookingManagementSystem.Repository;
using EventBookingManagementSystem.RepositoryImplementation;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngular", policy =>
    {
        policy.SetIsOriginAllowed(origin =>
                  Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
                  (uri.Host == "localhost" || uri.Host == "127.0.0.1"))
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

builder.Services.AddControllers(options =>
{
    options.Filters.Add<RoleAuthorizationFilter>();
});

builder.Services.Configure<JsonOptions>(options =>
{
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

/* ---------------------------- data access ---------------------------- */
builder.Services.AddSingleton<DapperContext>();

/* ------------------------------ services ----------------------------- */
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<DatabaseInitializer>();
builder.Services.AddScoped<SeatMapService>();
builder.Services.AddScoped<RefundPolicyService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<TicketCodeService>();
builder.Services.AddScoped<SeatAllocationService>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<EventService>();
builder.Services.AddScoped<WaitlistService>();
builder.Services.AddScoped<CancellationService>();
builder.Services.AddScoped<OrganizerEventService>();
builder.Services.AddScoped<ManualBookingService>();
builder.Services.AddScoped<CheckInService>();
builder.Services.AddScoped<AnalyticsService>();
builder.Services.AddScoped<SupportService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<MaintenanceService>();
builder.Services.AddHostedService<MaintenanceWorker>();

/* ------------------------- legacy repositories ------------------------ */
builder.Services.AddScoped<IEventBooking, EventBookingRep>();
builder.Services.AddScoped<IAdministrator, AdministratorRep>();
builder.Services.AddScoped<IPayment, PaymentRep>();

var app = builder.Build();

/* --------------------------- database boot --------------------------- */
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
        await initializer.InitializeAsync();
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "Database initialisation failed. Check the EventManagement connection string and that SQL Server is reachable.");
        throw;
    }
}

app.UseMiddleware<ErrorHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowAngular");
app.UseStaticFiles();
app.UseMiddleware<AuthMiddleware>();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/api/health", async (DapperContext db) =>
{
    try
    {
        using var connection = db.CreateConnection();
        if (connection is SqlConnection sql) await sql.OpenAsync();
        var time = await Dapper.SqlMapper.ExecuteScalarAsync<DateTime>(connection, "SELECT GETDATE();");
        return Results.Ok(new { status = "ok", database = "connected", serverTime = time });
    }
    catch (Exception ex)
    {
        return Results.Json(new { status = "degraded", database = "unavailable", error = ex.Message }, statusCode: 503);
    }
});

app.Run();
