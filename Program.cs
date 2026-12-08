using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.Repositories;
using EventBookingManagementSystem.Repository;
using EventBookingManagementSystem.RepositoryImplementation;


var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngular",
        policy =>
        {
            policy
                .WithOrigins("http://localhost:4200") // Angular URL
                .AllowAnyHeader()
                .AllowAnyMethod();
        });
});


// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<DapperContext>();
builder.Services.AddScoped<IUsers, UsersRep>();
builder.Services.AddScoped<IEvents, EventsRep>();
builder.Services.AddScoped<IEventDetail, EventDetailsRep>();
builder.Services.AddScoped<IEventBooking, EventBookingRep>();
builder.Services.AddScoped<IHome, HomeRep>();
builder.Services.AddScoped<IAdministrator, AdministratorRep>();
builder.Services.AddScoped<IPayment, PaymentRep>();
// but controller uses another IAdministrator from a different namespace









var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowAngular");

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseAuthorization();

app.MapControllers();

app.Run();
